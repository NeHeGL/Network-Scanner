using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Text.RegularExpressions;

namespace NetworkScanner.Services;

public static class ArpTableService
{
    // Windows "arp -a":  192.168.1.1   aa-bb-cc-dd-ee-ff   dynamic
    private static readonly Regex WindowsArpLine = new(
        @"^\s*(\d{1,3}(?:\.\d{1,3}){3})\s+([0-9a-fA-F\-]{17})\s+(\w+)\s*$",
        RegexOptions.Compiled);

    // macOS "arp -an":  ? (192.168.1.1) at a:b:c:d:e:f on en0 ifscope [ethernet]
    private static readonly Regex MacArpLine = new(
        @"\((\d{1,3}(?:\.\d{1,3}){3})\) at ([0-9a-fA-F]{1,2}(?::[0-9a-fA-F]{1,2}){5})",
        RegexOptions.Compiled);

    private const string LinuxArpFile = "/proc/net/arp";

    public static async Task<Dictionary<string, string>> GetMacByIpAsync(CancellationToken cancellationToken = default)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        try
        {
            if (OperatingSystem.IsLinux())
                ParseLinux(await File.ReadAllTextAsync(LinuxArpFile, cancellationToken), map);
            else if (OperatingSystem.IsWindows())
                ParseWindows(await RunArpAsync("-a", cancellationToken), map);
            else
                ParseMac(await RunArpAsync("-an", cancellationToken), map);
        }
        catch
        {
            // ARP table may be unavailable.
        }

        return map;
    }

    private static async Task<string> RunArpAsync(string arguments, CancellationToken cancellationToken)
    {
        var psi = new ProcessStartInfo
        {
            FileName = "arp",
            Arguments = arguments,
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        using var process = Process.Start(psi);
        if (process is null)
            return "";

        var output = await process.StandardOutput.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken);
        return output;
    }

    private static void ParseWindows(string output, Dictionary<string, string> map)
    {
        foreach (var line in output.Split('\n', '\r'))
        {
            var match = WindowsArpLine.Match(line.Trim());
            if (match.Success)
                Add(map, match.Groups[1].Value, match.Groups[2].Value);
        }
    }

    // Columns: IP address, HW type, Flags, HW address, Mask, Device. Flags 0x0 = no answer yet.
    private static void ParseLinux(string table, Dictionary<string, string> map)
    {
        foreach (var line in table.Split('\n').Skip(1))
        {
            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 4 && parts[2] != "0x0" && parts[3].Length == 17)
                Add(map, parts[0], parts[3]);
        }
    }

    // macOS drops leading zeros (a:b:c), so pad every byte back to two digits.
    private static void ParseMac(string output, Dictionary<string, string> map)
    {
        foreach (Match match in MacArpLine.Matches(output))
        {
            var mac = string.Join(':', match.Groups[2].Value.Split(':').Select(b => b.PadLeft(2, '0')));
            Add(map, match.Groups[1].Value, mac);
        }
    }

    private static void Add(Dictionary<string, string> map, string ip, string rawMac)
    {
        var mac = NormalizeMac(rawMac);
        if (IsResolvedMac(mac))
            map[ip] = mac;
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