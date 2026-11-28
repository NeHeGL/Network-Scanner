using System.Net;

namespace NetworkScanner.Models;

public sealed class LocalNetworkInfo
{
    public required string AdapterName { get; init; }
    public required IPAddress LocalAddress { get; init; }
    public required IPAddress SubnetMask { get; init; }
    public required string RangeDisplay { get; init; }
    public IPAddress? GatewayAddress { get; init; }
    public required IReadOnlyList<IPAddress> Targets { get; init; }
}