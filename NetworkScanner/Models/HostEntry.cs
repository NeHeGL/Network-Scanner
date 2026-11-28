using CommunityToolkit.Mvvm.ComponentModel;
using NetworkScanner.Services;

namespace NetworkScanner.Models;

public partial class HostEntry : ObservableObject
{
    [ObservableProperty]
    private string _ipAddress = "";

    public string IpSortKey => IpAddressSort.ToSortKey(IpAddress);

    partial void OnIpAddressChanged(string value) => OnPropertyChanged(nameof(IpSortKey));

    partial void OnStatusChanged(string value) => OnPropertyChanged(nameof(IsInactiveRow));

    public bool IsInactiveRow => Status != "Alive";

    [ObservableProperty]
    private bool _isGateway;

    [ObservableProperty]
    private bool _isLocalPc;

    [ObservableProperty]
    private string _owner = "";

    [ObservableProperty]
    private string _location = "";

    [ObservableProperty]
    private string _customName = "";

    [ObservableProperty]
    private string _hostName = "";

    [ObservableProperty]
    private string _netBiosName = "";

    [ObservableProperty]
    private string _macAddress = "";

    [ObservableProperty]
    private string _vendor = "";

    [ObservableProperty]
    private string _status = "Unknown";

    [ObservableProperty]
    private int _ttl = -1;

    [ObservableProperty]
    private long _responseTimeMs = -1;

    [ObservableProperty]
    private string _openPorts = "";

    [ObservableProperty]
    private string _advertised = "";

    [ObservableProperty]
    private string _alert = "";
}