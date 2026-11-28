using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace NetworkScanner.Services;

/// <summary>
/// The system ARP cache usually has no entry for this PC's own IPv4 address.
/// Match the IP to a local unicast address and return that adapter's physical MAC.
/// </summary>
public static class LocalInterfaceMacResolver
{
    public static bool IsLocalUnicastIp(string ipAddress)
    {
        if (!IPAddress.TryParse(ipAddress, out var target))
            return false;

        foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (ni.OperationalStatus != OperationalStatus.Up)
                continue;
            if (ni.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
                continue;

            foreach (var uni in ni.GetIPProperties().UnicastAddresses)
            {
                if (uni.Address.AddressFamily != AddressFamily.InterNetwork)
                    continue;
                if (uni.Address.Equals(target))
                    return true;
            }
        }

        return false;
    }

    public static string? TryGetMacForLocalIp(string ipAddress)
    {
        if (!IPAddress.TryParse(ipAddress, out var target))
            return null;

        foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (ni.OperationalStatus != OperationalStatus.Up)
                continue;
            if (ni.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
                continue;

            IPAddress? matched = null;
            foreach (var uni in ni.GetIPProperties().UnicastAddresses)
            {
                if (uni.Address.AddressFamily != AddressFamily.InterNetwork)
                    continue;
                if (!uni.Address.Equals(target))
                    continue;
                matched = uni.Address;
                break;
            }

            if (matched is null)
                continue;

            var mac = FormatMac(ni.GetPhysicalAddress());
            if (ArpTableService.IsResolvedMac(mac))
                return mac;
        }

        return null;
    }

    public static void FillMissingLocalMacs(IDictionary<string, string> macByIp, IEnumerable<IPAddress> targets)
    {
        foreach (var ip in targets)
        {
            var ipText = ip.ToString();
            macByIp.TryGetValue(ipText, out var existing);
            if (ArpTableService.IsResolvedMac(existing))
                continue;

            var localMac = TryGetMacForLocalIp(ipText);
            if (localMac is not null)
                macByIp[ipText] = localMac;
        }
    }

    private static string FormatMac(PhysicalAddress address)
    {
        var bytes = address.GetAddressBytes();
        if (bytes.Length == 0)
            return "";

        return string.Join(":", bytes.Select(b => b.ToString("X2")));
    }
}