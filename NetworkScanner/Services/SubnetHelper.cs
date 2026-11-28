using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using NetworkScanner.Models;

namespace NetworkScanner.Services;

public static class SubnetHelper
{
    public static LocalNetworkInfo? DetectLocalNetwork()
    {
        foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (ni.OperationalStatus != OperationalStatus.Up)
                continue;
            if (ni.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
                continue;

            var props = ni.GetIPProperties();
            if (props.GatewayAddresses.Count == 0)
                continue;

            if (ni.Description.Contains("Virtual", StringComparison.OrdinalIgnoreCase) &&
                ni.Description.Contains("Box", StringComparison.OrdinalIgnoreCase))
                continue;

            foreach (var uni in props.UnicastAddresses)
            {
                if (uni.Address.AddressFamily != AddressFamily.InterNetwork || uni.IPv4Mask is null)
                    continue;

                var network = NetworkAddress(uni.Address, uni.IPv4Mask);
                var broadcast = BroadcastAddress(uni.Address, uni.IPv4Mask);
                var first = Increment(network);
                var last = Decrement(broadcast);
                if (Compare(first, last) > 0)
                    continue;

                var prefix = MaskToPrefix(uni.IPv4Mask);
                var targets = EnumerateInclusive(first, last);
                var gateway = FirstIpv4Gateway(props);

                return new LocalNetworkInfo
                {
                    AdapterName = ni.Name,
                    LocalAddress = uni.Address,
                    SubnetMask = uni.IPv4Mask,
                    RangeDisplay = $"{network}/{prefix} ({uni.Address})",
                    GatewayAddress = gateway,
                    Targets = targets
                };
            }
        }

        return null;
    }

    public static IPAddress? FirstIpv4Gateway(IPInterfaceProperties props)
    {
        foreach (var gw in props.GatewayAddresses)
        {
            var address = gw.Address;
            if (address.AddressFamily != AddressFamily.InterNetwork)
                continue;
            if (address.Equals(IPAddress.Any) || address.Equals(IPAddress.None))
                continue;
            return address;
        }

        return null;
    }

    public static string FormatDetectedCidr(LocalNetworkInfo info)
    {
        var network = NetworkAddress(info.LocalAddress, info.SubnetMask);
        var prefix = MaskToPrefix(info.SubnetMask);
        return $"{network}/{prefix}";
    }

    public static IReadOnlyList<IPAddress> ParseRange(string range)
    {
        range = range.Trim();
        if (string.IsNullOrWhiteSpace(range))
            return [];

        if (range.Contains('/'))
            return ParseCidr(range);

        if (range.Contains('-'))
        {
            var parts = range.Split('-', 2, StringSplitOptions.TrimEntries);
            if (parts.Length == 2 && IPAddress.TryParse(parts[0], out var start) && IPAddress.TryParse(parts[1], out var end))
                return EnumerateInclusive(start, end);
        }

        if (IPAddress.TryParse(range, out var single))
            return [single];

        return [];
    }

    private static IReadOnlyList<IPAddress> ParseCidr(string cidr)
    {
        var slash = cidr.IndexOf('/');
        if (slash <= 0)
            return [];

        if (!IPAddress.TryParse(cidr[..slash].Trim(), out var baseAddress))
            return [];

        var maskPart = cidr[(slash + 1)..].Trim();
        IPAddress mask;
        if (maskPart.Contains('.'))
        {
            if (!IPAddress.TryParse(maskPart, out mask!))
                return [];
        }
        else if (int.TryParse(maskPart, out var prefix) && prefix is >= 0 and <= 32)
        {
            mask = PrefixToMask(prefix);
        }
        else
        {
            return [];
        }

        var network = NetworkAddress(baseAddress, mask);
        var broadcast = BroadcastAddress(baseAddress, mask);
        var first = Increment(network);
        var last = Decrement(broadcast);
        return EnumerateInclusive(first, last);
    }

    private static IReadOnlyList<IPAddress> EnumerateInclusive(IPAddress start, IPAddress end)
    {
        var list = new List<IPAddress>();
        var current = start;
        while (Compare(current, end) <= 0)
        {
            list.Add(current);
            if (current.Equals(end))
                break;
            current = Increment(current);
            if (list.Count > 65536)
                break;
        }

        return list;
    }

    private static IPAddress NetworkAddress(IPAddress address, IPAddress mask)
    {
        var ip = address.GetAddressBytes();
        var m = mask.GetAddressBytes();
        var result = new byte[4];
        for (var i = 0; i < 4; i++)
            result[i] = (byte)(ip[i] & m[i]);
        return new IPAddress(result);
    }

    private static IPAddress BroadcastAddress(IPAddress address, IPAddress mask)
    {
        var ip = address.GetAddressBytes();
        var m = mask.GetAddressBytes();
        var result = new byte[4];
        for (var i = 0; i < 4; i++)
            result[i] = (byte)(ip[i] | (byte)~m[i]);
        return new IPAddress(result);
    }

    private static int MaskToPrefix(IPAddress mask)
    {
        var bits = mask.GetAddressBytes();
        var count = 0;
        foreach (var b in bits)
        {
            for (var i = 7; i >= 0; i--)
            {
                if ((b & (1 << i)) != 0)
                    count++;
                else
                    return count;
            }
        }

        return count;
    }

    private static IPAddress PrefixToMask(int prefix)
    {
        if (prefix == 0)
            return new IPAddress([0, 0, 0, 0]);

        var mask = uint.MaxValue << (32 - prefix);
        return new IPAddress([
            (byte)((mask >> 24) & 0xFF),
            (byte)((mask >> 16) & 0xFF),
            (byte)((mask >> 8) & 0xFF),
            (byte)(mask & 0xFF)
        ]);
    }

    private static IPAddress Increment(IPAddress address)
    {
        var b = address.GetAddressBytes();
        for (var i = 3; i >= 0; i--)
        {
            if (b[i] < 255)
            {
                b[i]++;
                break;
            }

            b[i] = 0;
        }

        return new IPAddress(b);
    }

    private static IPAddress Decrement(IPAddress address)
    {
        var b = address.GetAddressBytes();
        for (var i = 3; i >= 0; i--)
        {
            if (b[i] > 0)
            {
                b[i]--;
                break;
            }

            b[i] = 255;
        }

        return new IPAddress(b);
    }

    private static int Compare(IPAddress a, IPAddress b)
    {
        var ba = a.GetAddressBytes();
        var bb = b.GetAddressBytes();
        for (var i = 0; i < 4; i++)
        {
            var d = ba[i] - bb[i];
            if (d != 0)
                return d;
        }

        return 0;
    }
}