using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Net;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NetworkScanner.Models;
using NetworkScanner.Services;

namespace NetworkScanner.ViewModels;

public partial class MainViewModel : ObservableObject
{
    private static readonly Regex PriorMacInAlertRegex = new(
        @"was ([0-9A-F]{2}(?:[:-][0-9A-F]{2}){5})",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private readonly AppSettingsStore _settings = new();
    private readonly NetworkScanService _scanService = new();
    private readonly DeviceProfileStore _profiles = new();
    private readonly DeviceBaselineStore _baselineStore = new();
    private CancellationTokenSource? _scanCts;
    private readonly Dictionary<string, HostEntry> _hostIndex = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, PendingDeviceProfile> _pendingByIp = new(StringComparer.OrdinalIgnoreCase);
    private bool _suppressFieldSave;
    private IReadOnlyList<IPAddress> _targets = [];
    private string _gatewayIp = "";
    private string _localPcIp = "";
    private int _quietListenInitial;

    [ObservableProperty]
    private string _networkRangeMain = "Detecting network…";

    [ObservableProperty]
    private string _networkSummarySuffix = "";

    [ObservableProperty]
    private string _networkGatewayCaption = "";

    [ObservableProperty]
    private string _networkLocalPcCaption = "";

    [ObservableProperty]
    private string _statusText = "Ready";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartScanCommand))]
    [NotifyCanExecuteChangedFor(nameof(StopScanCommand))]
    private bool _isScanning;

    [ObservableProperty]
    private double _scanProgress;

    [ObservableProperty]
    private bool _isProgressIndeterminate = true;

    [ObservableProperty]
    private bool _showScanProgressBar;

    [ObservableProperty]
    private int _aliveCount;

    [ObservableProperty]
    private int _totalTargets;

    [ObservableProperty]
    private int _alertCount;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartScanCommand))]
    [NotifyCanExecuteChangedFor(nameof(StopScanCommand))]
    private bool _isListening;

    public ObservableCollection<HostEntry> Hosts { get; } = [];

    public ICollectionView HostsView { get; }

    public MainViewModel()
    {
        HostsView = CollectionViewSource.GetDefaultView(Hosts);
        HostsView.SortDescriptions.Add(
            new SortDescription(nameof(HostEntry.IpSortKey), ListSortDirection.Ascending));
        InitializeSearch();

        _scanService.HostUpdated += OnHostUpdated;
        _scanService.ProgressChanged += OnProgressChanged;
        _scanService.ResidualProgress += OnResidualProgress;
        _scanService.QuietHostAbandoned += OnQuietHostAbandoned;
        _scanService.BackgroundWorkCompleted += OnBackgroundWorkCompleted;
        _scanService.ResidualListenSeconds = _settings.ResidualListenSeconds;
        _scanService.DeepQuietScanEnabled = _settings.DeepQuietScanEnabled;
        RefreshNetwork();
    }

    public bool DeepQuietScanEnabled
    {
        get => _settings.DeepQuietScanEnabled;
        set
        {
            if (_settings.DeepQuietScanEnabled == value)
                return;
            _settings.DeepQuietScanEnabled = value;
            _scanService.DeepQuietScanEnabled = value;
            _settings.Save();
            OnPropertyChanged();
        }
    }

    public bool ScanOnStartup
    {
        get => _settings.ScanOnStartup;
        set
        {
            if (_settings.ScanOnStartup == value)
                return;
            _settings.ScanOnStartup = value;
            _settings.Save();
            OnPropertyChanged();
        }
    }

    public bool DarkMode
    {
        get => _settings.DarkMode;
        set
        {
            if (_settings.DarkMode == value)
                return;
            _settings.DarkMode = value;
            ThemeManager.ApplyTheme(value);
            _settings.Save();
            OnPropertyChanged();
        }
    }

    public bool MacChangeAlertsEnabled
    {
        get => _settings.MacChangeAlertsEnabled;
        set
        {
            if (_settings.MacChangeAlertsEnabled == value)
                return;
            _settings.MacChangeAlertsEnabled = value;
            _settings.Save();
            OnPropertyChanged();
            if (!value)
            {
                foreach (var host in Hosts)
                    host.Alert = "";
                AlertCount = 0;
            }
        }
    }

    public int ResidualListenSeconds
    {
        get => _settings.ResidualListenSeconds;
        set
        {
            value = Math.Clamp(value, 5, 30);
            if (_settings.ResidualListenSeconds == value)
                return;
            _settings.ResidualListenSeconds = value;
            _scanService.ResidualListenSeconds = value;
            _settings.Save();
            OnPropertyChanged();
            NotifyQuietRetryMenuChecks();
        }
    }

    public bool IsQuietRetry5Seconds => ResidualListenSeconds == 5;
    public bool IsQuietRetry10Seconds => ResidualListenSeconds == 10;
    public bool IsQuietRetry15Seconds => ResidualListenSeconds == 15;
    public bool IsQuietRetry30Seconds => ResidualListenSeconds == 30;

    private void NotifyQuietRetryMenuChecks()
    {
        OnPropertyChanged(nameof(IsQuietRetry5Seconds));
        OnPropertyChanged(nameof(IsQuietRetry10Seconds));
        OnPropertyChanged(nameof(IsQuietRetry15Seconds));
        OnPropertyChanged(nameof(IsQuietRetry30Seconds));
    }

    public void RefreshNetwork()
    {
        if (DemoData.IsEnabled)
        {
            LoadDemoNetwork();
            return;
        }

        var detected = SubnetHelper.DetectLocalNetwork();
        _gatewayIp = detected?.GatewayAddress?.ToString() ?? "";
        _localPcIp = detected?.LocalAddress.ToString() ?? "";
        UpdateGatewayCaption();
        UpdateLocalPcCaption();
        var custom = _settings.ScanRange.Trim();

        if (custom.Length > 0)
        {
            var targets = SubnetHelper.ParseRange(custom);
            if (targets.Count == 0)
            {
                SetNetworkRangeLink(custom);
                NetworkSummarySuffix = " · invalid scan range (click to fix)";
                _targets = [];
                TotalTargets = 0;
                StatusText = "Enter a valid IPv4 range — CIDR, start–end, or single address.";
                return;
            }

            _targets = EnsureGatewayInTargets(targets);
            TotalTargets = _targets.Count;
            SetNetworkRangeLink(custom);
            var adapter = detected is null ? "" : $" · {detected.AdapterName}";
            NetworkSummarySuffix = $"{adapter} · custom · {_targets.Count} addresses";
            StatusText = "Ready to scan the chosen range.";
            return;
        }

        if (detected is null)
        {
            NetworkRangeMain = "Choose scan range…";
            NetworkSummarySuffix = "";
            _targets = [];
            TotalTargets = 0;
            StatusText = "Click the network line to set a range, or connect to a network.";
            return;
        }

        _targets = EnsureGatewayInTargets(detected.Targets);
        TotalTargets = _targets.Count;
        SetNetworkRangeLink(SubnetHelper.FormatDetectedCidr(detected));
        NetworkSummarySuffix = $" · {detected.AdapterName} · {_targets.Count} addresses";
        StatusText = "Ready to scan your local network.";
    }

    private void UpdateGatewayCaption()
    {
        NetworkGatewayCaption = string.IsNullOrWhiteSpace(_gatewayIp)
            ? ""
            : $" · Gateway {_gatewayIp}";
    }

    private IReadOnlyList<IPAddress> EnsureGatewayInTargets(IReadOnlyList<IPAddress> targets)
    {
        if (string.IsNullOrWhiteSpace(_gatewayIp) || !IPAddress.TryParse(_gatewayIp, out var gateway))
            return targets;

        foreach (var ip in targets)
        {
            if (ip.Equals(gateway))
                return targets;
        }

        var list = new List<IPAddress>(targets.Count + 1);
        list.AddRange(targets);
        list.Add(gateway);
        return list;
    }

    private void SetNetworkRangeLink(string rangeMain)
    {
        NetworkRangeMain = rangeMain;
    }

    private void UpdateLocalPcCaption()
    {
        NetworkLocalPcCaption = string.IsNullOrWhiteSpace(_localPcIp)
            ? ""
            : $" · This PC {_localPcIp}";
    }

    private bool IsGatewayIp(string ip)
        => !string.IsNullOrWhiteSpace(_gatewayIp) &&
           ip.Equals(_gatewayIp, StringComparison.OrdinalIgnoreCase);

    private void MarkGatewayRow(HostEntry entry)
    {
        if (!IsGatewayIp(entry.IpAddress))
            return;
        entry.IsGateway = true;
    }

    private bool IsLocalPcIp(string ip)
        => !string.IsNullOrWhiteSpace(_localPcIp) &&
           ip.Equals(_localPcIp, StringComparison.OrdinalIgnoreCase);

    private void MarkLocalPcRow(HostEntry entry)
    {
        if (!IsLocalPcIp(entry.IpAddress))
            return;
        entry.IsLocalPc = true;
    }

    private void MarkSpecialRows(HostEntry entry)
    {
        MarkGatewayRow(entry);
        MarkLocalPcRow(entry);
    }

    private void EnsureGatewayRowVisible()
    {
        if (string.IsNullOrWhiteSpace(_gatewayIp) || _hostIndex.ContainsKey(_gatewayIp))
            return;

        var entry = new HostEntry
        {
            IpAddress = _gatewayIp,
            Status = "Unknown"
        };
        MarkSpecialRows(entry);
        ApplyProfile(entry);
        WireEntry(entry);
        _hostIndex[_gatewayIp] = entry;
        Hosts.Add(entry);
    }

    [RelayCommand(CanExecute = nameof(CanStartScan))]
    private async Task StartScanAsync()
    {
        if (DemoData.IsEnabled)
        {
            LoadDemoHosts();
            return;
        }

        if (_targets.Count == 0)
        {
            RefreshNetwork();
            if (_targets.Count == 0)
                return;
        }

        _scanCts = new CancellationTokenSource();
        IsScanning = true;
        ShowScanProgressBar = true;
        IsProgressIndeterminate = false;
        ScanProgress = 0;
        AliveCount = 0;
        AlertCount = 0;
        _quietListenInitial = 0;
        UnwireAllEntries();
        _hostIndex.Clear();
        _pendingByIp.Clear();
        _offlineRowKeys.Clear();
        Hosts.Clear();
        if (ShowAllSubnetAddresses)
            SeedSubnetAddressRows();
        StatusText = $"Scanning {_targets.Count} addresses on your subnet…";

        try
        {
            _scanService.ResidualListenSeconds = ResidualListenSeconds;
            _scanService.DeepQuietScanEnabled = DeepQuietScanEnabled;
            await _scanService.ScanAsync(_targets, maxParallelism: 80, _scanCts.Token);
            ApplyDisplayModes();
            FinishScanAlerts();
            IsListening = true;
            IsProgressIndeterminate = !DeepQuietScanEnabled;
            StatusText = DeepQuietScanEnabled
                ? "Deep scan…"
                : "Resolving names and ports…";
        }
        catch (OperationCanceledException)
        {
            StatusText = "Scan stopped.";
            IsListening = false;
            ShowScanProgressBar = false;
            ScanProgress = 0;
        }
        finally
        {
            IsScanning = false;
            if (!IsListening)
            {
                ShowScanProgressBar = false;
                IsProgressIndeterminate = false;
                ScanProgress = 0;
            }
        }
    }

    private bool CanStartScan() => !IsScanning && !IsListening;

    [RelayCommand(CanExecute = nameof(CanStopScan))]
    private void StopScan()
    {
        _scanCts?.Cancel();
        StatusText = "Stopping…";
    }

    private bool CanStopScan() => IsScanning || IsListening;

    private void OnResidualProgress(int found, int stillWatching)
    {
        Application.Current.Dispatcher.Invoke(() =>
        {
            if (!IsListening)
                return;

            if (stillWatching > 0 && _quietListenInitial == 0)
                _quietListenInitial = stillWatching;

            if (_quietListenInitial > 0 && stillWatching > 0)
            {
                IsProgressIndeterminate = false;
                var finished = _quietListenInitial - stillWatching;
                ScanProgress = finished * 100.0 / _quietListenInitial;
            }

            StatusText = stillWatching > 0
                ? $"Deep scan: {stillWatching} address(es) remaining…"
                : "Finishing details…";
        });
    }

    private void OnQuietHostAbandoned(string ipAddress)
    {
        Application.Current.Dispatcher.Invoke(() =>
        {
            if (!_hostIndex.TryGetValue(ipAddress, out var row))
                return;

            if (row.Status is "Pending")
                row.Status = "No response";
        });
    }

    private void OnBackgroundWorkCompleted()
    {
        Application.Current.Dispatcher.Invoke(() =>
        {
            EnsureGatewayRowVisible();
            ApplyDisplayModes();
            FinishScanAlerts();
            IsListening = false;
            IsProgressIndeterminate = false;
            ShowScanProgressBar = false;
            ScanProgress = 0;
            _quietListenInitial = 0;
            _scanCts?.Dispose();
            _scanCts = null;
            StatusText = FormatDoneStatus();
        });
    }

    private string FormatDoneStatus()
    {
        var deviceWord = AliveCount == 1 ? "device" : "devices";
        if (AlertCount > 0)
            return $"Done — {AliveCount} {deviceWord} found. {AlertCount} alert(s).";

        return $"Done — {AliveCount} {deviceWord} found.";
    }

    private void OnProgressChanged(int completed, int total)
    {
        Application.Current.Dispatcher.Invoke(() =>
        {
            if (total > 0)
                ScanProgress = completed * 100.0 / total;
            StatusText = $"Scanning… {completed} / {total}";
        });
    }

    private void OnHostUpdated(HostEntry incoming)
    {
        Application.Current.Dispatcher.Invoke(() =>
        {
            if (_hostIndex.TryGetValue(incoming.IpAddress, out var existing))
            {
                Merge(existing, incoming);
                RecordPresenceIfAlive(existing);
            }
            else if (incoming.Status == "Alive")
            {
                var entry = Clone(incoming);
                MarkSpecialRows(entry);
                WireEntry(entry);
                _hostIndex[incoming.IpAddress] = entry;
                Hosts.Add(entry);
            }

            if (_hostIndex.TryGetValue(incoming.IpAddress, out var updated))
                RecordPresenceIfAlive(updated);

            RecountAlive();
        });
    }

    private void Merge(HostEntry target, HostEntry source)
    {
        MarkSpecialRows(target);

        if (!string.IsNullOrWhiteSpace(source.HostName))
            target.HostName = source.HostName;
        if (!string.IsNullOrWhiteSpace(source.NetBiosName))
            target.NetBiosName = source.NetBiosName;
        if (!string.IsNullOrWhiteSpace(source.MacAddress))
            target.MacAddress = source.MacAddress;
        if (!string.IsNullOrWhiteSpace(source.Vendor))
            target.Vendor = source.Vendor;
        else if (string.IsNullOrWhiteSpace(target.Vendor) && ArpTableService.IsResolvedMac(target.MacAddress))
            target.Vendor = MacVendorLookup.Lookup(target.MacAddress);
        if (!string.IsNullOrWhiteSpace(source.OpenPorts))
            target.OpenPorts = source.OpenPorts;
        if (!string.IsNullOrWhiteSpace(source.Advertised))
            target.Advertised = source.Advertised;
        if (source.Ttl >= 0)
            target.Ttl = source.Ttl;
        if (source.ResponseTimeMs >= 0)
            target.ResponseTimeMs = source.ResponseTimeMs;
        if (!string.IsNullOrWhiteSpace(source.Status))
            target.Status = source.Status;

        ApplyProfile(target);
    }

    private static HostEntry Clone(HostEntry source) => new()
    {
        IpAddress = source.IpAddress,
        HostName = source.HostName,
        NetBiosName = source.NetBiosName,
        MacAddress = source.MacAddress,
        Vendor = source.Vendor,
        Status = source.Status,
        Ttl = source.Ttl,
        ResponseTimeMs = source.ResponseTimeMs,
        OpenPorts = source.OpenPorts,
        Advertised = source.Advertised,
        IsGateway = source.IsGateway,
        IsLocalPc = source.IsLocalPc
    };

    private void ApplyProfile(HostEntry entry)
    {
        if (_pendingByIp.TryGetValue(entry.IpAddress, out var pending))
        {
            _suppressFieldSave = true;
            if (pending.Owner is not null)
                entry.Owner = pending.Owner;
            if (pending.Location is not null)
                entry.Location = pending.Location;
            if (pending.CustomName is not null)
                entry.CustomName = pending.CustomName;
            _suppressFieldSave = false;
            FlushPendingProfile(entry);
            return;
        }

        if (!_profiles.CanPersist(entry.MacAddress))
        {
            if (string.IsNullOrWhiteSpace(entry.CustomName))
            {
                _suppressFieldSave = true;
                if (_profiles.TryGetCustomDisplayName(entry.MacAddress, out var savedName))
                    entry.CustomName = savedName;
                else if (!string.IsNullOrWhiteSpace(entry.HostName))
                    entry.CustomName = entry.HostName;
                else if (!string.IsNullOrWhiteSpace(entry.NetBiosName))
                    entry.CustomName = entry.NetBiosName;
                _suppressFieldSave = false;
            }

            return;
        }

        _suppressFieldSave = true;
        _profiles.ApplyToHost(entry);
        _suppressFieldSave = false;
        FlushPendingProfile(entry);
    }

    private void FlushPendingProfile(HostEntry entry)
    {
        if (!_pendingByIp.ContainsKey(entry.IpAddress))
            return;
        if (!_profiles.CanPersist(entry.MacAddress))
            return;

        _profiles.SaveFromHost(entry, allowClear: true);
        _pendingByIp.Remove(entry.IpAddress);
    }

    private void WireEntry(HostEntry entry)
    {
        entry.PropertyChanged += OnEntryPropertyChanged;
        ApplyProfile(entry);
    }

    private void UnwireAllEntries()
    {
        foreach (var entry in Hosts)
            entry.PropertyChanged -= OnEntryPropertyChanged;
    }

    public void PersistEditableFields(HostEntry entry)
    {
        if (DemoData.IsEnabled)
            return; // Demo edits stay on screen only.

        if (_profiles.CanPersist(entry.MacAddress))
        {
            _profiles.SaveFromHost(entry, allowClear: true);
            _pendingByIp.Remove(entry.IpAddress);
            return;
        }

        var pending = GetOrCreatePending(entry.IpAddress);
        pending.Owner = entry.Owner.Trim();
        pending.Location = entry.Location.Trim();
        pending.CustomName = entry.CustomName.Trim();
    }

    private void FinishScanAlerts()
    {
        if (DemoData.IsEnabled)
            return;

        if (!MacChangeAlertsEnabled)
        {
            foreach (var host in Hosts)
                host.Alert = "";
            AlertCount = 0;
            return;
        }

        var alive = Hosts.Where(h => h.Status == "Alive").ToList();
        AlertCount = _baselineStore.AnalyzeAndUpdate(alive, _profiles);
        MigrateLabelsAfterMacChanges();
        OnPropertyChanged(nameof(AlertCount));
    }

    /// <summary>Accept this device's MAC in the alert baseline and clear its alert text.</summary>
    public void AcknowledgeAlert(HostEntry host)
    {
        if (string.IsNullOrWhiteSpace(host.Alert))
            return;

        var alive = Hosts.Where(h => h.Status == "Alive").ToList();
        if (!DemoData.IsEnabled)
            _baselineStore.AcceptCurrentIdentity(host, _profiles, alive);
        host.Alert = "";
        AlertCount = Hosts.Count(h => !string.IsNullOrWhiteSpace(h.Alert));
        OnPropertyChanged(nameof(AlertCount));
        StatusText =
            $"Alert cleared for {host.IpAddress} — current MAC saved to identity baseline (custom labels unchanged).";
    }

    [RelayCommand]
    private void ExitApplication() => Application.Current.Shutdown();

    private void MigrateLabelsAfterMacChanges()
    {
        foreach (var host in Hosts)
        {
            var match = PriorMacInAlertRegex.Match(host.Alert ?? "");
            if (!match.Success)
                continue;

            DeviceLabelMigration.MigrateFromMac(match.Groups[1].Value, host, _profiles);
            ApplyProfile(host);
        }
    }

    private void OnEntryPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_suppressFieldSave || sender is not HostEntry entry)
            return;

        if (e.PropertyName is nameof(HostEntry.MacAddress))
        {
            ApplyProfile(entry);
            if (_profiles.CanPersist(entry.MacAddress))
                _profiles.SaveFromHost(entry, allowClear: true);
            return;
        }

        if (e.PropertyName is nameof(HostEntry.Owner) or nameof(HostEntry.Location) or nameof(HostEntry.CustomName))
        {
            if (_profiles.CanPersist(entry.MacAddress))
            {
                _profiles.SaveFromHost(entry, allowClear: true);
                _pendingByIp.Remove(entry.IpAddress);
                return;
            }

            var pending = GetOrCreatePending(entry.IpAddress);
            if (e.PropertyName == nameof(HostEntry.Owner))
                pending.Owner = entry.Owner.Trim();
            else if (e.PropertyName == nameof(HostEntry.Location))
                pending.Location = entry.Location.Trim();
            else
                pending.CustomName = entry.CustomName.Trim();
        }
    }

    private PendingDeviceProfile GetOrCreatePending(string ip)
    {
        if (!_pendingByIp.TryGetValue(ip, out var pending))
        {
            pending = new PendingDeviceProfile();
            _pendingByIp[ip] = pending;
        }

        return pending;
    }

    /// <summary>Custom information held by IP until scan resolves a MAC.</summary>
    private sealed class PendingDeviceProfile
    {
        public string? Owner { get; set; }
        public string? Location { get; set; }
        public string? CustomName { get; set; }
    }
}