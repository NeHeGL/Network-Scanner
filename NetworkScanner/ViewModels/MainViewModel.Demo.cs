using NetworkScanner.Services;

namespace NetworkScanner.ViewModels;

/// <summary>Demo mode (--demo): made-up network and devices for screenshots. Never scans or saves.</summary>
public partial class MainViewModel
{
    private void LoadDemoNetwork()
    {
        _gatewayIp = DemoData.GatewayIp;
        _localPcIp = DemoData.LocalPcIp;
        UpdateGatewayCaption();
        UpdateLocalPcCaption();
        SetNetworkRangeLink(DemoData.RangeText);
        NetworkSummarySuffix = $" · {DemoData.AdapterName} · {DemoData.AddressCount} addresses";
        TotalTargets = DemoData.AddressCount;
        StatusText = "Ready to scan your local network.";
    }

    private void LoadDemoHosts()
    {
        UnwireAllEntries();
        _hostIndex.Clear();
        _pendingByIp.Clear();
        _offlineRowKeys.Clear();
        Hosts.Clear();

        foreach (var host in DemoData.CreateHosts())
        {
            _hostIndex[host.IpAddress] = host;
            Hosts.Add(host);
        }

        AliveCount = Hosts.Count;
        AlertCount = Hosts.Count(h => !string.IsNullOrWhiteSpace(h.Alert));
        IsScanning = false;
        ShowScanProgressBar = false;
        StatusText = $"Done — {AliveCount} devices found.";
    }
}
