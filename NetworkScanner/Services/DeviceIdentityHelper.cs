using System.Net;
using NetworkScanner.Models;

namespace NetworkScanner.Services;

public static class DeviceIdentityHelper
{
    public static IReadOnlyList<string> GetIdentityKeys(
        HostEntry host,
        DeviceProfileStore profiles,
        IReadOnlyList<HostEntry> aliveOnSubnet)
    {
        _ = profiles;
        _ = aliveOnSubnet;

        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (!string.IsNullOrWhiteSpace(host.NetBiosName))
            keys.Add(Key("netbios", host.NetBiosName));

        var dns = ExtractDnsLabel(host.HostName);
        if (dns is not null)
            keys.Add(Key("dns", dns));

        if (keys.Count > 0)
            return keys.ToList();

        if (!string.IsNullOrWhiteSpace(host.IpAddress))
            keys.Add(Key("ip", host.IpAddress));

        return keys.ToList();
    }

    public static string FormatIdentityKey(string identityKey)
    {
        var idx = identityKey.IndexOf(':');
        if (idx <= 0)
            return identityKey;

        return $"{identityKey[..idx]}={identityKey[(idx + 1)..]}";
    }

    private static string? ExtractDnsLabel(string? hostName)
    {
        if (string.IsNullOrWhiteSpace(hostName))
            return null;

        var primary = hostName.Split(' ', '(')[0].Trim();
        var shortName = primary.Split('.')[0].Trim();
        if (shortName.Length == 0 || IPAddress.TryParse(shortName, out _))
            return null;

        return shortName;
    }

    private static string Key(string kind, string value)
    {
        value = value.Trim().ToUpperInvariant();
        return $"{kind}:{value}";
    }
}