using NetworkScanner.Models;
using NetworkScanner.Services;

namespace NetworkScanner.ViewModels;

public partial class MainViewModel
{
    private readonly DevicePresenceStore _presence = new();
    private readonly HashSet<string> _offlineRowKeys = new(StringComparer.OrdinalIgnoreCase);

    public bool ShowAllSubnetAddresses
    {
        get => _settings.ShowAllSubnetAddresses;
        set
        {
            if (_settings.ShowAllSubnetAddresses == value)
                return;
            _settings.ShowAllSubnetAddresses = value;
            _settings.Save();
            OnPropertyChanged();
            ApplyDisplayModes();
        }
    }

    public bool ShowOfflineKnownDevices
    {
        get => _settings.ShowOfflineKnownDevices;
        set
        {
            if (_settings.ShowOfflineKnownDevices == value)
                return;
            _settings.ShowOfflineKnownDevices = value;
            _settings.Save();
            OnPropertyChanged();
            ApplyDisplayModes();
        }
    }

    public static bool CanForget(HostEntry host)
        => ArpTableService.IsResolvedMac(host.MacAddress) && !host.IsGateway && !host.IsLocalPc;

    /// <summary>Deletes everything saved about a device and removes its row.</summary>
    public void ForgetDevice(HostEntry host)
    {
        if (DemoData.IsEnabled || !CanForget(host))
            return;

        var mac = NormalizeMac(host.MacAddress);
        try
        {
            _presence.Remove(mac);
            _profiles.Remove(mac);
            _baselineStore.Forget(mac);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Write("Could not forget a device", ex);
            StatusText = $"Could not forget the device: {ex.Message}";
            return;
        }

        _pendingByIp.Remove(host.IpAddress);
        RemoveRowsMatching(row => MacAddressHelper.AreEqual(row.MacAddress, mac));
        ApplyDisplayModes();
        RecountAlive();
        StatusText = "Device forgotten.";
    }

    private void SeedSubnetAddressRows()
    {
        if (!ShowAllSubnetAddresses || _targets.Count == 0)
            return;

        foreach (var ip in _targets)
        {
            var ipText = ip.ToString();
            if (_hostIndex.ContainsKey(ipText))
                continue;

            var entry = new HostEntry
            {
                IpAddress = ipText,
                Status = IsScanning || IsListening ? "Pending" : "No response"
            };
            if (ipText.Equals(_gatewayIp, StringComparison.OrdinalIgnoreCase))
                entry.IsGateway = true;
            if (ipText.Equals(_localPcIp, StringComparison.OrdinalIgnoreCase))
                entry.IsLocalPc = true;
            WireEntry(entry);
            _hostIndex[ipText] = entry;
            Hosts.Add(entry);
        }
    }

    private void ApplyDisplayModes()
    {
        if (DemoData.IsEnabled)
            return; // Offline/all-address rows would come from real saved data.

        if (_targets.Count == 0 && Hosts.Count == 0)
            return;

        if (ShowAllSubnetAddresses)
        {
            SeedSubnetAddressRows();
            foreach (var ip in _targets)
            {
                var ipText = ip.ToString();
                if (!_hostIndex.TryGetValue(ipText, out var row))
                    continue;

                if (row.Status is "Pending")
                    row.Status = IsScanning || IsListening ? "Pending" : "No response";
                else if (!IsAliveOrOfflineRow(row) && !ArpTableService.IsResolvedMac(row.MacAddress))
                    row.Status = "No response";
            }
        }
        else
        {
            RemoveRowsMatching(IsEmptySubnetRow);
        }

        if (ShowOfflineKnownDevices)
            ApplyOfflineKnownDevices();
        else
            ClearOfflineKnownDeviceDisplay();

        DedupeHostsByMac();
        DedupeMisplacedSavedDeviceRows();
        RemoveDuplicateIpRows();
        RecountAlive();
        RefreshView();
    }

    private void ApplyOfflineKnownDevices()
    {
        var liveMacs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var host in Hosts)
        {
            if (host.Status == "Alive" && ArpTableService.IsResolvedMac(host.MacAddress))
                liveMacs.Add(NormalizeMac(host.MacAddress));
        }

        var addedMacs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in _presence.ByMac)
        {
            var mac = pair.Key;
            var record = pair.Value;
            if (liveMacs.Contains(mac) || addedMacs.Contains(mac))
                continue;

            if (_hostIndex.TryGetValue(record.LastIp, out var atLastIp))
            {
                if (atLastIp.Status == "Alive")
                {
                    if (MacAddressHelper.AreEqual(atLastIp.MacAddress, mac))
                        addedMacs.Add(mac);
                    continue;
                }

                if (atLastIp.Status.StartsWith("Offline", StringComparison.Ordinal) &&
                    MacAddressHelper.AreEqual(atLastIp.MacAddress, mac))
                {
                    addedMacs.Add(mac);
                    continue;
                }

                FillOfflineRow(atLastIp, mac, record);
                ApplyProfile(atLastIp);
                _offlineRowKeys.Add(OfflineRowKey(atLastIp));
                addedMacs.Add(mac);
                continue;
            }

            if (Hosts.Any(h =>
                    h.Status.StartsWith("Offline", StringComparison.Ordinal) &&
                    MacAddressHelper.AreEqual(h.MacAddress, mac)))
            {
                addedMacs.Add(mac);
                continue;
            }

            var row = new HostEntry { IpAddress = record.LastIp };
            FillOfflineRow(row, mac, record);
            WireEntry(row);
            _hostIndex[record.LastIp] = row;
            _offlineRowKeys.Add(OfflineRowKey(row));
            Hosts.Add(row);
            addedMacs.Add(mac);
        }
    }

    /// <summary>Repair duplicate HostEntry rows sharing the same IP (legacy offline path).</summary>
    private void RemoveDuplicateIpRows()
    {
        var byIp = new Dictionary<string, List<HostEntry>>(StringComparer.OrdinalIgnoreCase);
        foreach (var host in Hosts)
        {
            if (!byIp.TryGetValue(host.IpAddress, out var list))
            {
                list = [];
                byIp[host.IpAddress] = list;
            }

            list.Add(host);
        }

        foreach (var (ip, rows) in byIp)
        {
            if (rows.Count <= 1)
                continue;

            var keep = _hostIndex.TryGetValue(ip, out var indexed) && rows.Contains(indexed)
                ? indexed
                : rows.First();

            foreach (var row in rows)
            {
                if (ReferenceEquals(row, keep))
                    continue;

                row.PropertyChanged -= OnEntryPropertyChanged;
                _offlineRowKeys.Remove(OfflineRowKey(row));
                Hosts.Remove(row);
            }

            _hostIndex[ip] = keep;
        }
    }

    private static void FillOfflineRow(HostEntry row, string mac, PresenceRecord record)
    {
        row.MacAddress = mac;
        row.HostName = record.LastHostName;
        row.NetBiosName = record.LastNetBiosName;
        row.Vendor = string.IsNullOrWhiteSpace(record.LastVendor)
            ? MacVendorLookup.Lookup(mac)
            : record.LastVendor;
        row.Status = FormatOfflineStatus(record.LastSeenUtc);
        row.ResponseTimeMs = -1;
        row.Ttl = -1;
        row.OpenPorts = "";
    }

    private static string FormatOfflineStatus(DateTime lastSeenUtc)
    {
        var ago = DateTime.UtcNow - lastSeenUtc;
        if (ago < TimeSpan.FromMinutes(2))
            return "Offline · just seen";
        if (ago < TimeSpan.FromHours(1))
            return $"Offline · {(int)ago.TotalMinutes}m ago";
        if (ago < TimeSpan.FromDays(1))
            return $"Offline · {(int)ago.TotalHours}h ago";
        return $"Offline · {(int)ago.TotalDays}d ago";
    }

    private void RemoveRowsMatching(Func<HostEntry, bool> predicate)
    {
        foreach (var row in Hosts.Where(predicate).ToList())
        {
            row.PropertyChanged -= OnEntryPropertyChanged;
            _hostIndex.Remove(row.IpAddress);
            _offlineRowKeys.Remove(OfflineRowKey(row));
            Hosts.Remove(row);
        }
    }

    private void ClearOfflineKnownDeviceDisplay()
    {
        foreach (var row in Hosts.ToList())
        {
            var tracked = _offlineRowKeys.Contains(OfflineRowKey(row));
            var offlineStatus = row.Status.StartsWith("Offline", StringComparison.Ordinal);
            if (!tracked && !offlineStatus)
                continue;

            _offlineRowKeys.Remove(OfflineRowKey(row));

            if (ShowAllSubnetAddresses)
            {
                DemoteDuplicateMacRow(row);
                continue;
            }

            if (row.Status == "Alive")
                continue;

            row.PropertyChanged -= OnEntryPropertyChanged;
            _hostIndex.Remove(row.IpAddress);
            Hosts.Remove(row);
        }

        _offlineRowKeys.Clear();
    }

    private static bool IsAliveOrOfflineRow(HostEntry row)
        => row.Status == "Alive" || row.Status.StartsWith("Offline", StringComparison.Ordinal);

    private static bool IsEmptySubnetRow(HostEntry row)
        => row.Status is "No response" or "Pending" && !ArpTableService.IsResolvedMac(row.MacAddress);

    private static string OfflineRowKey(HostEntry row)
        => $"{row.IpAddress}|{NormalizeMac(row.MacAddress)}";

    private static string NormalizeMac(string mac)
        => mac.Replace('-', ':').ToUpperInvariant();

    private void RecountAlive()
        => AliveCount = Hosts.Count(h => h.Status == "Alive");

    private void RecordPresenceIfAlive(HostEntry host)
    {
        if (host.Status != "Alive")
            return;

        if (!ArpTableService.IsResolvedMac(host.MacAddress))
            return;

        _presence.RecordSeen(host);
    }

    /// <summary>One MAC → one row. Prefer alive, then presence LastIp, else lowest IP.</summary>
    private void DedupeHostsByMac()
    {
        var byMac = new Dictionary<string, List<HostEntry>>(StringComparer.OrdinalIgnoreCase);
        foreach (var host in Hosts)
        {
            if (!ArpTableService.IsResolvedMac(host.MacAddress))
                continue;

            var mac = NormalizeMac(host.MacAddress);
            if (!byMac.TryGetValue(mac, out var list))
            {
                list = [];
                byMac[mac] = list;
            }

            list.Add(host);
        }

        foreach (var (mac, rows) in byMac)
        {
            if (rows.Count <= 1)
                continue;

            var keep = PickCanonicalHostRow(mac, rows);
            foreach (var row in rows)
            {
                if (ReferenceEquals(row, keep))
                    continue;

                DemoteDuplicateMacRow(row);
            }
        }
    }

    private HostEntry PickCanonicalHostRow(string mac, IReadOnlyList<HostEntry> rows)
    {
        var alive = rows.Where(r => r.Status == "Alive").ToList();
        if (alive.Count > 0)
            return alive.OrderBy(r => r.IpSortKey, StringComparer.Ordinal).First();

        if (_presence.ByMac.TryGetValue(mac, out var presence))
        {
            var atLastIp = rows.FirstOrDefault(r =>
                r.IpAddress.Equals(presence.LastIp, StringComparison.OrdinalIgnoreCase));
            if (atLastIp is not null)
                return atLastIp;
        }

        return rows
            .OrderByDescending(r => r.Status.StartsWith("Offline", StringComparison.Ordinal))
            .ThenBy(r => r.IpSortKey, StringComparer.Ordinal)
            .First();
    }

    /// <summary>
    /// A saved device (e.g. August lock) may briefly appear on a neighbor IP with the same labels
    /// but a different or unknown MAC — keep only the row at presence LastIp.
    /// </summary>
    private void DedupeMisplacedSavedDeviceRows()
    {
        foreach (var pair in _presence.ByMac)
        {
            var mac = pair.Key;
            var presence = pair.Value;
            if (!_profiles.HasSavedProfile(mac))
                continue;

            var profile = _profiles.GetProfile(mac);
            if (string.IsNullOrWhiteSpace(profile.CustomName))
                continue;

            foreach (var row in Hosts.ToList())
            {
                if (row.IpAddress.Equals(presence.LastIp, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (row.Status == "Alive")
                    continue;
                if (!string.Equals(row.CustomName, profile.CustomName, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (!string.IsNullOrWhiteSpace(profile.Owner) &&
                    !string.Equals(row.Owner, profile.Owner, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (ArpTableService.IsResolvedMac(row.MacAddress) && _profiles.HasSavedProfile(row.MacAddress))
                    continue;

                DemoteDuplicateMacRow(row);
            }
        }
    }

    private void DemoteDuplicateMacRow(HostEntry row)
    {
        row.PropertyChanged -= OnEntryPropertyChanged;
        _offlineRowKeys.Remove(OfflineRowKey(row));

        row.MacAddress = "";
        row.Vendor = "";
        row.HostName = "";
        row.NetBiosName = "";
        row.Alert = "";
        row.OpenPorts = "";
        row.ResponseTimeMs = -1;
        row.Ttl = -1;
        row.Status = IsScanning || IsListening ? "Pending" : "No response";

        _suppressFieldSave = true;
        row.Owner = "";
        row.Location = "";
        row.CustomName = "";
        _suppressFieldSave = false;

        row.PropertyChanged += OnEntryPropertyChanged;
    }
}