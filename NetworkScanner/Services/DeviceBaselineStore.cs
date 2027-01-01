using System.IO;
using System.Text.Json;
using NetworkScanner.Models;

namespace NetworkScanner.Services;

public sealed class DeviceBaselineStore
{
    private readonly string _filePath;
    private readonly Dictionary<string, IdentityRecord> _identities = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _lock = new();

    public DeviceBaselineStore()
    {
        var dir = AppPaths.DataDirectory;
        Directory.CreateDirectory(dir);
        _filePath = Path.Combine(dir, "device-baseline.json");
        Load();
    }

    /// <summary>Record this host's MAC as the expected identity so its alert can be dismissed.</summary>
    public void AcceptCurrentIdentity(
        HostEntry host,
        DeviceProfileStore profiles,
        IReadOnlyList<HostEntry> aliveOnSubnet)
    {
        if (!ArpTableService.IsResolvedMac(host.MacAddress))
            return;

        lock (_lock)
        {
            foreach (var identityKey in DeviceIdentityHelper.GetIdentityKeys(host, profiles, aliveOnSubnet))
            {
                _identities[identityKey] = new IdentityRecord
                {
                    Mac = host.MacAddress.Replace('-', ':').ToUpperInvariant(),
                    LastSeenUtc = DateTime.UtcNow
                };
            }

            PruneLegacyWeakIdentityKeys();
            Persist();
        }
    }

    public int AnalyzeAndUpdate(IEnumerable<HostEntry> hosts, DeviceProfileStore profiles)
    {
        var alertCount = 0;
        var alive = hosts.Where(h => ArpTableService.IsResolvedMac(h.MacAddress)).ToList();

        lock (_lock)
        {
            foreach (var host in hosts)
            {
                if (!ArpTableService.IsResolvedMac(host.MacAddress))
                {
                    host.Alert = "";
                    continue;
                }

                var messages = new List<string>();
                if (MacAddressHelper.IsLikelyPrivateOrRandomized(host.MacAddress))
                    messages.Add("Possible private/randomized MAC (locally administered)");

                foreach (var identityKey in DeviceIdentityHelper.GetIdentityKeys(host, profiles, alive))
                {
                    if (_identities.TryGetValue(identityKey, out var prior) &&
                        !MacAddressHelper.AreEqual(prior.Mac, host.MacAddress))
                    {
                        messages.Add(
                            $"MAC changed for {DeviceIdentityHelper.FormatIdentityKey(identityKey)}: was {prior.Mac}");
                    }
                }

                if (messages.Count > 0)
                {
                    host.Alert = string.Join(" · ", messages);
                    alertCount++;
                }
                else
                {
                    host.Alert = "";
                }

                foreach (var identityKey in DeviceIdentityHelper.GetIdentityKeys(host, profiles, alive))
                {
                    _identities[identityKey] = new IdentityRecord
                    {
                        Mac = host.MacAddress.Replace('-', ':').ToUpperInvariant(),
                        LastSeenUtc = DateTime.UtcNow
                    };
                }
            }

            PruneLegacyWeakIdentityKeys();
            Persist();
        }

        return alertCount;
    }

    /// <summary>Drops the expected identities recorded for a device the user removed.</summary>
    public void Forget(string mac)
    {
        lock (_lock)
        {
            var keys = _identities.Where(p => MacAddressHelper.AreEqual(p.Value.Mac, mac))
                .Select(p => p.Key).ToList();
            if (keys.Count == 0)
                return;

            foreach (var key in keys)
                _identities.Remove(key);
            Persist();
        }
    }

    private void PruneLegacyWeakIdentityKeys()
    {
        foreach (var key in _identities.Keys.ToList())
        {
            if (key.StartsWith("label:", StringComparison.OrdinalIgnoreCase) ||
                key.StartsWith("custom:", StringComparison.OrdinalIgnoreCase))
                _identities.Remove(key);
        }
    }

    private void Load()
    {
        if (!File.Exists(_filePath))
            return;

        try
        {
            var json = File.ReadAllText(_filePath);
            var data = JsonSerializer.Deserialize<BaselineFile>(json);
            if (data?.Identities is null)
                return;

            foreach (var pair in data.Identities)
                _identities[pair.Key] = pair.Value;
        }
        catch (Exception ex)
        {
            _identities.Clear();
            SafeFile.Quarantine(_filePath, ex, "The MAC alert history file");
        }
    }

    private void Persist()
    {
        var data = new BaselineFile
        {
            Identities = new Dictionary<string, IdentityRecord>(_identities, StringComparer.OrdinalIgnoreCase)
        };

        var json = JsonSerializer.Serialize(data, new JsonSerializerOptions { WriteIndented = true });
        SafeFile.WriteAllTextAtomic(_filePath, json);
    }

    private sealed class BaselineFile
    {
        public Dictionary<string, IdentityRecord> Identities { get; set; } =
            new(StringComparer.OrdinalIgnoreCase);
    }

    private sealed class IdentityRecord
    {
        public string Mac { get; set; } = "";
        public DateTime LastSeenUtc { get; set; }
    }
}