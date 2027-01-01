using System.IO;
using System.Text.Json;
using NetworkScanner.Models;

namespace NetworkScanner.Services;

public sealed class DevicePresenceStore
{
    private readonly string _filePath;
    private readonly Dictionary<string, PresenceRecord> _byMac = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _lock = new();

    public DevicePresenceStore()
    {
        var dir = AppPaths.DataDirectory;
        Directory.CreateDirectory(dir);
        _filePath = Path.Combine(dir, "device-presence.json");
        Load();
    }

    public IReadOnlyDictionary<string, PresenceRecord> ByMac
    {
        get
        {
            lock (_lock)
                return new Dictionary<string, PresenceRecord>(_byMac, StringComparer.OrdinalIgnoreCase);
        }
    }

    public void RecordSeen(HostEntry host)
    {
        if (!ArpTableService.IsResolvedMac(host.MacAddress))
            return;

        lock (_lock)
        {
            var key = NormalizeMac(host.MacAddress);
            _byMac[key] = new PresenceRecord
            {
                LastIp = host.IpAddress,
                LastSeenUtc = DateTime.UtcNow,
                LastHostName = host.HostName,
                LastNetBiosName = host.NetBiosName,
                LastVendor = host.Vendor
            };
            Persist();
        }
    }

    public void Remove(string mac)
    {
        lock (_lock)
        {
            if (_byMac.Remove(NormalizeMac(mac)))
                Persist();
        }
    }

    private static string NormalizeMac(string mac)
        => mac.Replace('-', ':').ToUpperInvariant();

    private void Load()
    {
        if (!File.Exists(_filePath))
            return;

        try
        {
            var json = File.ReadAllText(_filePath);
            var data = JsonSerializer.Deserialize<PresenceFile>(json);
            if (data?.ByMac is null)
                return;

            foreach (var pair in data.ByMac)
                _byMac[pair.Key] = pair.Value;
        }
        catch (Exception ex)
        {
            _byMac.Clear();
            SafeFile.Quarantine(_filePath, ex, "The last-seen devices file");
        }
    }

    private void Persist()
    {
        var data = new PresenceFile
        {
            ByMac = new Dictionary<string, PresenceRecord>(_byMac, StringComparer.OrdinalIgnoreCase)
        };
        var json = JsonSerializer.Serialize(data, new JsonSerializerOptions { WriteIndented = true });
        try
        {
            SafeFile.WriteAllTextAtomic(_filePath, json);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Last-seen times are saved again on the next sighting; never stop a scan over them.
            AppLog.Write("Could not save the last-seen devices file", ex);
        }
    }

    private sealed class PresenceFile
    {
        public Dictionary<string, PresenceRecord> ByMac { get; set; } =
            new(StringComparer.OrdinalIgnoreCase);
    }
}

public sealed class PresenceRecord
{
    public string LastIp { get; set; } = "";
    public DateTime LastSeenUtc { get; set; }
    public string LastHostName { get; set; } = "";
    public string LastNetBiosName { get; set; } = "";
    public string LastVendor { get; set; } = "";
}