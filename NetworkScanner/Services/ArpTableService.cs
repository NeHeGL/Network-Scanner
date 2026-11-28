using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Text.RegularExpressions;

namespace NetworkScanner.Services;

public static class ArpTableService
{
    private static readonly Regex ArpLineRegex = new(
        @"^\s*(\d{1,3}(?:\.\d{1,3}){3})\s+([0-9a-fA-F\-]{17})\s+(\w+)\s*$",
        RegexOptions.Compiled);

    public static async Task<Dictionary<string, string>> GetMacByIpAsync(CancellationToken cancellationToken = default)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "arp",
                Arguments = "-a",
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using var process = Process.Start(psi);
            if (process is null)
                return map;

            var output = await process.StandardOutput.ReadToEndAsync(cancellationToken);
            await process.WaitForExitAsync(cancellationToken);

            foreach (var line in output.Split('\n', '\r'))
            {
                var match = ArpLineRegex.Match(line.Trim());
                if (!match.Success)
                    continue;

                var ip = match.Groups[1].Value;
                var mac = NormalizeMac(match.Groups[2].Value);
                if (!IsResolvedMac(mac))
                    continue;

                map[ip] = mac;
            }
        }
        catch
        {
            // ARP table may be unavailable.
        }

        return map;
    }

    public static void MergeMacMaps(IDictionary<string, string> into, IReadOnlyDictionary<string, string> from)
    {
        foreach (var (ip, mac) in from)
        {
            if (IsResolvedMac(mac))
                into[ip] = mac;
        }
    }

    public static async Task RefreshArpIntoAsync(
        IDictionary<string, string> macs,
        CancellationToken cancellationToken)
    {
        var latest = await GetMacByIpAsync(cancellationToken);
        MergeMacMaps(macs, latest);
    }

    public static bool IsResolvedMac(string? mac)
    {
        if (string.IsNullOrWhiteSpace(mac))
            return false;

        mac = NormalizeMac(mac);
        return mac is not ("00:00:00:00:00:00" or "FF:FF:FF:FF:FF:FF");
    }

    public static async Task PrimeArpAsync(
        IEnumerable<IPAddress> addresses,
        int timeoutMs,
        int maxParallelism,
        CancellationToken cancellationToken)
    {
        var options = new ParallelOptions
        {
            MaxDegreeOfParallelism = maxParallelism,
            CancellationToken = cancellationToken
        };

        await Parallel.ForEachAsync(addresses, options, async (ip, ct) =>
        {
            try
            {
                using var ping = new Ping();
                await ping.SendPingAsync(ip, timeoutMs);
            }
            catch
            {
                // ARP may still populate even when ICMP is blocked.
            }
        });
    }

    private static string NormalizeMac(string mac)
    {
        mac = mac.Replace('-', ':').ToUpperInvariant();
        return mac;
    }
}