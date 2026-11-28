using System.IO;
using System.Text.Json;
using NetworkScanner.Models;

namespace NetworkScanner.Services;

public sealed class DeviceProfileStore
{
    private readonly string _dir;
    private readonly string _filePath;
    private readonly Dictionary<string, DeviceProfile> _byMac = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _lock = new();

    public DeviceProfileStore()
    {
        _dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "NetworkScanner");
        Directory.CreateDirectory(_dir);
        _filePath = Path.Combine(_dir, "device-custom.json");
        Load();
        ImportLegacyFilesIfNeeded();
        EnsureCustomInformationFileMaterialized();
        PurgeObsoleteCustomFiles();
        WriteDataFolderReadme();
    }

    private static string LegacyImportMarkerPath =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "NetworkScanner",
            ".legacy-profiles-imported");

    public string DataDirectory => _dir;

    public bool CanPersist(string mac) => ArpTableService.IsResolvedMac(mac);

    public void CopyProfilesTo(string destinationPath)
    {
        lock (_lock)
        {
            File.Copy(_filePath, destinationPath, overwrite: true);
        }
    }

    public int MergeImportFromFile(string sourcePath)
    {
        if (!File.Exists(sourcePath))
            throw new FileNotFoundException("The selected file no longer exists.", sourcePath);

        CustomInformationFile? data;
        try
        {
            var json = File.ReadAllText(sourcePath);
            data = JsonSerializer.Deserialize<CustomInformationFile>(json);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException(
                "This file is not a Network Scanner custom labels backup (it is not valid JSON in the expected format).", ex);
        }

        if (data?.ByMac is null)
            throw new InvalidDataException(
                "This file does not contain any custom labels. Choose a file made with File → Back up custom labels….");

        if (data.ByMac.Count == 0)
            return 0;

        var merged = 0;
        lock (_lock)
        {
            foreach (var pair in data.ByMac)
            {
                var key = NormalizeMac(pair.Key);
                if (!_byMac.TryGetValue(key, out var profile))
                    profile = new DeviceProfile();

                if (!string.IsNullOrWhiteSpace(pair.Value.Owner))
                    profile.Owner = pair.Value.Owner.Trim();
                if (!string.IsNullOrWhiteSpace(pair.Value.Location))
                    profile.Location = pair.Value.Location.Trim();
                pair.Value.NormalizeLegacy();
                if (!string.IsNullOrWhiteSpace(pair.Value.CustomName))
                    profile.CustomName = pair.Value.CustomName.Trim();

                if (!HasContent(profile))
                    continue;

                _byMac[key] = profile;
                merged++;
            }

            Persist();
        }

        return merged;
    }

    public DeviceProfile GetProfile(string mac)
    {
        lock (_lock)
        {
            if (string.IsNullOrWhiteSpace(mac))
                return new DeviceProfile();

            return _byMac.TryGetValue(NormalizeMac(mac), out var profile)
                ? Clone(profile)
                : new DeviceProfile();
        }
    }

    public bool HasSavedProfile(string mac)
    {
        lock (_lock)
        {
            if (!_byMac.TryGetValue(NormalizeMac(mac), out var profile))
                return false;

            return HasContent(profile);
        }
    }

    public bool HasCustomDisplayName(string mac)
    {
        lock (_lock)
            return TryGetCustomDisplayName(mac, out _);
    }

    public bool TryGetCustomDisplayName(string mac, out string displayName)
    {
        displayName = "";
        lock (_lock)
        {
            if (!_byMac.TryGetValue(NormalizeMac(mac), out var profile))
                return false;

            if (string.IsNullOrWhiteSpace(profile.CustomName))
                return false;

            displayName = profile.CustomName;
            return true;
        }
    }

    public void ApplyToHost(HostEntry entry)
    {
        if (!CanPersist(entry.MacAddress))
            return;

        var profile = GetProfile(entry.MacAddress);
        if (!string.IsNullOrWhiteSpace(profile.Owner))
            entry.Owner = profile.Owner;
        if (!string.IsNullOrWhiteSpace(profile.Location))
            entry.Location = profile.Location;

        if (HasCustomDisplayName(entry.MacAddress))
        {
            entry.CustomName = profile.CustomName;
            return;
        }

        if (string.IsNullOrWhiteSpace(entry.CustomName))
            entry.CustomName = DefaultCustomNameFromNetwork(entry.HostName, entry.NetBiosName);
    }

    private static string DefaultCustomNameFromNetwork(string hostName, string netBiosName)
    {
        if (!string.IsNullOrWhiteSpace(hostName))
            return hostName;
        if (!string.IsNullOrWhiteSpace(netBiosName))
            return netBiosName;
        return "";
    }

    public void SaveFromHost(HostEntry entry, bool allowClear)
    {
        if (!CanPersist(entry.MacAddress))
            return;

        lock (_lock)
        {
            var key = NormalizeMac(entry.MacAddress);
            _byMac.TryGetValue(key, out var existing);
            existing ??= new DeviceProfile();

            var owner = entry.Owner.Trim();
            var location = entry.Location.Trim();
            var display = entry.CustomName.Trim();

            if (allowClear)
            {
                existing.Owner = owner;
                existing.Location = location;
                existing.CustomName = display;
            }
            else
            {
                if (!string.IsNullOrWhiteSpace(owner))
                    existing.Owner = owner;
                if (!string.IsNullOrWhiteSpace(location))
                    existing.Location = location;
                if (!string.IsNullOrWhiteSpace(display))
                    existing.CustomName = display;
            }

            if (!HasContent(existing))
                _byMac.Remove(key);
            else
                _byMac[key] = existing;

            Persist();
        }
    }

    public void CopyProfile(string fromMac, string toMac)
    {
        if (!CanPersist(fromMac) || !CanPersist(toMac) || MacAddressHelper.AreEqual(fromMac, toMac))
            return;

        lock (_lock)
        {
            if (!_byMac.TryGetValue(NormalizeMac(fromMac), out var profile))
                return;

            _byMac[NormalizeMac(toMac)] = Clone(profile);
            Persist();
        }
    }

    private static bool HasContent(DeviceProfile profile)
        => !string.IsNullOrWhiteSpace(profile.Owner) ||
           !string.IsNullOrWhiteSpace(profile.Location) ||
           !string.IsNullOrWhiteSpace(profile.CustomName);

    private static DeviceProfile Clone(DeviceProfile profile) => new()
    {
        Owner = profile.Owner,
        Location = profile.Location,
        CustomName = profile.CustomName
    };

    private static string NormalizeMac(string mac)
        => mac.Replace('-', ':').ToUpperInvariant();

    private void Load()
    {
        var legacyProfiles = Path.Combine(_dir, "device-profiles.json");
        var path = File.Exists(_filePath) ? _filePath
            : File.Exists(legacyProfiles) ? legacyProfiles
            : null;

        if (path is null)
            return;

        try
        {
            var json = File.ReadAllText(path);
            var data = JsonSerializer.Deserialize<CustomInformationFile>(json);
            if (data?.ByMac is null)
                return;

            foreach (var pair in data.ByMac)
            {
                pair.Value.NormalizeLegacy();
                _byMac[pair.Key] = pair.Value;
            }

            if (!path.Equals(_filePath, StringComparison.OrdinalIgnoreCase))
                Persist();
        }
        catch (Exception ex)
        {
            _byMac.Clear();
            SafeFile.Quarantine(path, ex, "Your custom device labels file");
        }
    }

    private void EnsureCustomInformationFileMaterialized()
    {
        if (_byMac.Count == 0 && !File.Exists(_filePath))
            return;

        if (!File.Exists(_filePath) || new FileInfo(_filePath).Length == 0)
            Persist();
    }

    private void PurgeObsoleteCustomFiles()
    {
        if (_byMac.Count == 0 && !File.Exists(_filePath))
            return;

        try
        {
            var legacyDir = Path.Combine(_dir, "legacy-backup");
            if (Directory.Exists(legacyDir))
                Directory.Delete(legacyDir, recursive: true);

            foreach (var name in new[]
                     {
                         "device-owners.json",
                         "device-locations.json",
                         "device-names.json",
                         "device-profiles.json"
                     })
            {
                var path = Path.Combine(_dir, name);
                if (File.Exists(path))
                    File.Delete(path);
            }

            foreach (var marker in new[] { ".split-custom-files-archived", ".legacy-profiles-imported" })
            {
                var path = Path.Combine(_dir, marker);
                if (File.Exists(path))
                    File.Delete(path);
            }
        }
        catch
        {
            // Custom information in device-custom.json is already saved.
        }
    }

    private void WriteDataFolderReadme()
    {
        try
        {
            var readme = Path.Combine(_dir, "README-data-files.txt");
            File.WriteAllText(readme,
                """
                Network Scanner — data folder
                =============================

                Your custom labels (Owner, Location, Custom name) live in device-custom.json,
                keyed by each device's hardware MAC address when the scanner can read it.

                To keep a copy somewhere safe, use File → Back up custom labels… in the app.

                Other JSON files here are app state (alerts, last-seen, settings).
                app.log records error details if anything goes wrong.

                Full help: Help → View help (F1) in the app.
                """);
        }
        catch
        {
            // Optional readme.
        }
    }

    private void ImportLegacyFilesIfNeeded()
    {
        if (File.Exists(LegacyImportMarkerPath))
            return;

        lock (_lock)
        {
            var owners = ReadLegacyMap(Path.Combine(_dir, "device-owners.json"), "ByMac");
            var locations = ReadLegacyMap(Path.Combine(_dir, "device-locations.json"), "ByMac");
            var names = ReadLegacyMap(Path.Combine(_dir, "device-names.json"), "ByMac");

            if (owners.Count == 0 && locations.Count == 0 && names.Count == 0)
                return;

            foreach (var mac in owners.Keys.Concat(locations.Keys).Concat(names.Keys).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var normalized = NormalizeMac(mac);
                if (!_byMac.TryGetValue(normalized, out var profile))
                    profile = new DeviceProfile();

                if (owners.TryGetValue(mac, out var owner) && !string.IsNullOrWhiteSpace(owner))
                    profile.Owner = owner;
                if (locations.TryGetValue(mac, out var location) && !string.IsNullOrWhiteSpace(location))
                    profile.Location = location;
                if (names.TryGetValue(mac, out var name) && !string.IsNullOrWhiteSpace(name))
                    profile.CustomName = name;

                if (HasContent(profile))
                    _byMac[normalized] = profile;
            }

            Persist();
            File.WriteAllText(LegacyImportMarkerPath, DateTime.UtcNow.ToString("O"));
        }
    }

    private static Dictionary<string, string> ReadLegacyMap(string path, string propertyName)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!File.Exists(path))
            return map;

        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            if (!doc.RootElement.TryGetProperty(propertyName, out var byMac))
                return map;

            foreach (var property in byMac.EnumerateObject())
                map[property.Name] = property.Value.GetString() ?? "";
        }
        catch
        {
            // Ignore legacy parse errors.
        }

        return map;
    }

    private void Persist()
    {
        var data = new CustomInformationFile
        {
            ByMac = new Dictionary<string, DeviceProfile>(_byMac, StringComparer.OrdinalIgnoreCase)
        };

        var json = JsonSerializer.Serialize(data, new JsonSerializerOptions
        {
            WriteIndented = true,
            DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
        });
        SafeFile.WriteAllTextAtomic(_filePath, json);
    }

    private sealed class CustomInformationFile
    {
        public string Schema { get; set; } =
            "Your custom labels (Owner, Location, Custom name), keyed by MAC address.";
        public Dictionary<string, DeviceProfile> ByMac { get; set; } =
            new(StringComparer.OrdinalIgnoreCase);
    }
}