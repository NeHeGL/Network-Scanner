using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;

namespace NetworkScanner.Services;

/// <summary>
/// One short mDNS/SSDP listen per scan — raw advertisement text per source IP, no product rules.
/// </summary>
public static class MulticastDiscoveryService
{
    private static readonly Regex MdnsServiceNameRegex = new(
        @"[\w\-\.]+\._(?:tcp|udp)\.local",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex MdnsHostRegex = new(
        @"[\w\-\.]+\.local",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    public static async Task<IReadOnlyDictionary<string, string>> CollectAsync(
        TimeSpan listenDuration,
        CancellationToken cancellationToken)
    {
        var hintsByIp = new ConcurrentDictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);

        using var ssdp = CreateUdpSocket();
        using var mdns = CreateUdpSocket();
        try
        {
            mdns.JoinMulticastGroup(IPAddress.Parse("224.0.0.251"));
        }
        catch
        {
            // Multicast may be unavailable on some interfaces.
        }

        var ssdpSearch = Encoding.UTF8.GetBytes(
            """
            M-SEARCH * HTTP/1.1
            HOST: 239.255.255.250:1900
            MAN: "ssdp:discover"
            MX: 2
            ST: ssdp:all

            """.Replace("\n", "\r\n"));

        var mdnsQuery = BuildMdnsPtrQuery("_services._dns-sd._udp.local");

        try
        {
            await ssdp.SendAsync(ssdpSearch, new IPEndPoint(IPAddress.Parse("239.255.255.250"), 1900), cancellationToken);
        }
        catch
        {
            // Best-effort.
        }

        try
        {
            await mdns.SendAsync(mdnsQuery, new IPEndPoint(IPAddress.Parse("224.0.0.251"), 5353), cancellationToken);
        }
        catch
        {
            // Best-effort.
        }

        using var listenCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        listenCts.CancelAfter(listenDuration + TimeSpan.FromMilliseconds(300));

        try
        {
            await Task.WhenAll(
                ReceiveUntilAsync(ssdp, listenCts.Token, (ip, data) => ParseSsdp(ip, data, hintsByIp)),
                ReceiveUntilAsync(mdns, listenCts.Token, (ip, data) => ParseMdns(ip, data, hintsByIp)));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            // Listen window elapsed.
        }
        catch
        {
            // Best-effort.
        }

        return hintsByIp.ToDictionary(
            static pair => pair.Key,
            static pair => FormatHints(pair.Value),
            StringComparer.OrdinalIgnoreCase);
    }

    private static UdpClient CreateUdpSocket()
    {
        var client = new UdpClient(AddressFamily.InterNetwork);
        client.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        client.Client.Bind(new IPEndPoint(IPAddress.Any, 0));
        client.Client.ReceiveTimeout = 200;
        return client;
    }

    private static async Task ReceiveUntilAsync(
        UdpClient client,
        CancellationToken cancellationToken,
        Action<string, byte[]> handler)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                var result = await client.ReceiveAsync(cancellationToken);
                var ip = result.RemoteEndPoint.Address.ToString();
                if (result.Buffer.Length > 0)
                    handler(ip, result.Buffer);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (SocketException)
            {
                try
                {
                    await Task.Delay(25, cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }
    }

    private static void AddHint(ConcurrentDictionary<string, HashSet<string>> map, string ip, string hint)
    {
        if (string.IsNullOrWhiteSpace(hint))
            return;

        var set = map.GetOrAdd(ip, static _ => new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        lock (set)
        {
            if (set.Count >= 12)
                return;
            set.Add(hint);
        }
    }

    private static void ParseSsdp(string ip, byte[] data, ConcurrentDictionary<string, HashSet<string>> map)
    {
        var text = Encoding.UTF8.GetString(data);
        if (!text.StartsWith("HTTP/", StringComparison.OrdinalIgnoreCase) &&
            !text.StartsWith("NOTIFY", StringComparison.OrdinalIgnoreCase))
            return;

        foreach (var header in new[] { "ST", "NT", "SERVER", "USN" })
        {
            var value = ReadHttpHeader(text, header);
            if (value is null)
                continue;

            value = Truncate(value, 80);
            AddHint(map, ip, $"SSDP {header}: {value}");
        }
    }

    private static void ParseMdns(string ip, byte[] data, ConcurrentDictionary<string, HashSet<string>> map)
    {
        if (data.Length < 12)
            return;

        var ascii = Encoding.UTF8.GetString(data);
        foreach (Match match in MdnsServiceNameRegex.Matches(ascii))
            AddHint(map, ip, $"mDNS {match.Value}");

        foreach (Match match in MdnsHostRegex.Matches(ascii))
        {
            var name = match.Value;
            if (name.Contains("._tcp.", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("._udp.", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith("_", StringComparison.Ordinal))
                continue;
            if (name.Equals("local", StringComparison.OrdinalIgnoreCase))
                continue;

            AddHint(map, ip, $"mDNS {name}");
        }
    }

    private static string? ReadHttpHeader(string block, string name)
    {
        var needle = name + ":";
        foreach (var line in block.Split("\r\n"))
        {
            if (!line.StartsWith(needle, StringComparison.OrdinalIgnoreCase))
                continue;
            return line[(needle.Length)..].Trim();
        }

        return null;
    }

    private static string FormatHints(HashSet<string> hints)
    {
        List<string> ordered;
        lock (hints)
            ordered = hints.OrderBy(static h => h, StringComparer.OrdinalIgnoreCase).ToList();

        var joined = string.Join(" | ", ordered.Take(8));
        return Truncate(joined, 220);
    }

    private static string Truncate(string value, int max)
        => value.Length <= max ? value : value[..(max - 1)] + "…";

    private static byte[] BuildMdnsPtrQuery(string name)
    {
        using var ms = new MemoryStream();
        WriteUInt16(ms, (ushort)Random.Shared.Next(1, 65535));
        WriteUInt16(ms, 0);
        WriteUInt16(ms, 1);
        WriteUInt16(ms, 0);
        WriteUInt16(ms, 0);
        WriteUInt16(ms, 0);
        WriteDnsName(ms, name);
        WriteUInt16(ms, 12);
        WriteUInt16(ms, 1);
        return ms.ToArray();
    }

    private static void WriteDnsName(Stream stream, string name)
    {
        foreach (var label in name.Split('.', StringSplitOptions.RemoveEmptyEntries))
        {
            var bytes = Encoding.UTF8.GetBytes(label);
            if (bytes.Length > 63)
                continue;
            stream.WriteByte((byte)bytes.Length);
            stream.Write(bytes);
        }

        stream.WriteByte(0);
    }

    private static void WriteUInt16(Stream stream, ushort value)
    {
        stream.WriteByte((byte)(value >> 8));
        stream.WriteByte((byte)value);
    }
}