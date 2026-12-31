using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;

namespace NetworkScanner.Services;

/// <summary>
/// One short mDNS/SSDP listen per scan — raw advertisement text per source IP, no product rules.
/// </summary>
public static class MulticastDiscoveryService
{
    private const string ServiceListName = "_services._dns-sd._udp.local";

    public static async Task<IReadOnlyDictionary<string, string>> CollectAsync(
        TimeSpan listenDuration,
        CancellationToken cancellationToken)
    {
        var hintsByIp = new ConcurrentDictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);

        using var listenCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        listenCts.CancelAfter(listenDuration + TimeSpan.FromMilliseconds(300));

        // One pair of sockets per network adapter. Left to itself the system sends multicast out of just
        // one adapter, often not the one the devices are on, and then nothing answers.
        var listeners = LocalAddresses().Select(local => ListenAsync(local, hintsByIp, listenCts.Token));
        try
        {
            await Task.WhenAll(listeners);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            // Best-effort.
        }

        cancellationToken.ThrowIfCancellationRequested();
        return hintsByIp.ToDictionary(
            static pair => pair.Key,
            static pair => FormatHints(pair.Value),
            StringComparer.OrdinalIgnoreCase);
    }

    private static IEnumerable<IPAddress> LocalAddresses()
        => NetworkInterface.GetAllNetworkInterfaces()
            .Where(static n => n.OperationalStatus == OperationalStatus.Up
                && n.NetworkInterfaceType != NetworkInterfaceType.Loopback
                && n.SupportsMulticast)
            .SelectMany(static n => n.GetIPProperties().UnicastAddresses)
            .Select(static u => u.Address)
            .Where(static a => a.AddressFamily == AddressFamily.InterNetwork)
            .ToList();

    private static async Task ListenAsync(
        IPAddress local,
        ConcurrentDictionary<string, HashSet<string>> hintsByIp,
        CancellationToken cancellationToken)
    {
        try
        {
            using var ssdp = CreateUdpSocket(local);
            using var mdns = CreateUdpSocket(local);
            var mdnsGroup = new IPEndPoint(IPAddress.Parse("224.0.0.251"), 5353);

            await ssdp.SendAsync(BuildSsdpSearch(), new IPEndPoint(IPAddress.Parse("239.255.255.250"), 1900), cancellationToken);
            await mdns.SendAsync(BuildMdnsPtrQuery(ServiceListName), mdnsGroup, cancellationToken);

            var asked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            await Task.WhenAll(
                ReceiveUntilAsync(ssdp, cancellationToken, (ip, data) => ParseSsdp(ip, data, hintsByIp)),
                ReceiveUntilAsync(mdns, cancellationToken, (ip, data) =>
                {
                    // The first answers list the kinds of service; asking for each gives the devices' names.
                    foreach (var service in ParseMdns(ip, data, hintsByIp))
                    {
                        if (asked.Count < 40 && asked.Add(service))
                            _ = mdns.SendAsync(BuildMdnsPtrQuery(service), mdnsGroup, cancellationToken).AsTask();
                    }
                }));
        }
        catch
        {
            // An adapter without multicast is skipped.
        }
    }

    private static UdpClient CreateUdpSocket(IPAddress local)
    {
        var client = new UdpClient(AddressFamily.InterNetwork);
        client.Client.Bind(new IPEndPoint(local, 0));
        client.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface, local.GetAddressBytes());
        return client;
    }

    // Built line by line: every line ends CR LF and an empty line ends the request.
    private static byte[] BuildSsdpSearch()
        => Encoding.ASCII.GetBytes(string.Join("\r\n",
            "M-SEARCH * HTTP/1.1",
            "HOST: 239.255.255.250:1900",
            "MAN: \"ssdp:discover\"",
            "MX: 2",
            "ST: ssdp:all",
            "",
            ""));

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

    /// <summary>Reads a DNS reply; returns any kinds of service it lists.</summary>
    private static List<string> ParseMdns(string ip, byte[] data, ConcurrentDictionary<string, HashSet<string>> map)
    {
        var services = new List<string>();
        if (data.Length < 12)
            return services;

        var questions = ReadUInt16(data, 4);
        var records = ReadUInt16(data, 6) + ReadUInt16(data, 8) + ReadUInt16(data, 10);
        var pos = 12;
        for (var i = 0; i < questions; i++)
        {
            if (ReadDnsName(data, ref pos) is null)
                return services;
            pos += 4;
        }

        for (var i = 0; i < records; i++)
        {
            var owner = ReadDnsName(data, ref pos);
            if (owner is null || pos + 10 > data.Length)
                break;
            var type = ReadUInt16(data, pos);
            var length = ReadUInt16(data, pos + 8);
            var rdata = pos + 10;
            pos = rdata + length;
            if (pos > data.Length)
                break;

            if (type == 12) // PTR
            {
                var at = rdata;
                var target = ReadDnsName(data, ref at);
                if (target is null)
                    continue;
                if (owner.Equals(ServiceListName, StringComparison.OrdinalIgnoreCase))
                {
                    services.Add(target);
                    AddHint(map, ip, ShortName(target));
                }
                else if (owner.EndsWith(".local", StringComparison.OrdinalIgnoreCase) &&
                         target.EndsWith("." + owner, StringComparison.OrdinalIgnoreCase))
                {
                    AddHint(map, ip, $"{ShortName(owner)} {target[..^(owner.Length + 1)]}");
                }
            }
            else if (type == 33 && length > 6) // SRV: the device's host name
            {
                var at = rdata + 6;
                var host = ReadDnsName(data, ref at);
                if (!string.IsNullOrEmpty(host))
                    AddHint(map, ip, host);
            }
            else if (type == 1) // A
            {
                AddHint(map, ip, owner);
            }
        }

        return services;
    }

    private static string ShortName(string service)
        => service.EndsWith(".local", StringComparison.OrdinalIgnoreCase) ? service[..^6] : service;

    private static int ReadUInt16(byte[] data, int at) => (data[at] << 8) | data[at + 1];

    /// <summary>A DNS name: length-prefixed labels, possibly pointing back into the message.</summary>
    private static string? ReadDnsName(byte[] data, ref int pos)
    {
        var labels = new List<string>();
        var at = pos;
        var jumps = 0;
        while (at < data.Length)
        {
            int length = data[at];
            if (length == 0)
            {
                if (jumps == 0)
                    pos = at + 1;
                return string.Join('.', labels);
            }

            if ((length & 0xC0) == 0xC0)
            {
                if (at + 1 >= data.Length || ++jumps > 16)
                    return null;
                if (jumps == 1)
                    pos = at + 2;
                at = ((length & 0x3F) << 8) | data[at + 1];
                continue;
            }

            if (length > 63 || at + 1 + length > data.Length)
                return null;
            var label = Encoding.UTF8.GetString(data, at + 1, length);
            labels.Add(new string(label.Where(static c => !char.IsControl(c)).ToArray()));
            at += 1 + length;
        }

        return null;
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
            // Named services first ("_ipp._tcp Laser"), then the rest; the long UPnP lines last.
            ordered = hints
                .Where(h => !hints.Any(other => other.StartsWith(h + " ", StringComparison.OrdinalIgnoreCase)))
                .OrderBy(static h => h.StartsWith("SSDP ", StringComparison.Ordinal) ? 2 : h.Contains(' ') ? 0 : 1)
                .ThenBy(static h => h, StringComparer.OrdinalIgnoreCase)
                .ToList();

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