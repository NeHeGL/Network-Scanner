using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;

namespace NetworkScanner.Services;

public static class NetBiosService
{
    private static readonly Regex UniqueNameRegex = new(
        @"^\s*([^\s<]+)\s+<00>\s+UNIQUE",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public static async Task<string> GetNameAsync(string ipAddress, CancellationToken cancellationToken = default)
    {
        // nbtstat is Windows only; elsewhere the same question is sent to the device directly.
        if (!OperatingSystem.IsWindows())
            return await QueryNameAsync(ipAddress, cancellationToken);

        var local = LocalInterfaceMacResolver.IsLocalUnicastIp(ipAddress);
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "nbtstat",
                Arguments = local ? "-n" : $"-A {ipAddress}",
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using var process = Process.Start(psi);
            if (process is null)
                return "";

            var output = await process.StandardOutput.ReadToEndAsync(cancellationToken);
            await process.WaitForExitAsync(cancellationToken);

            if (local)
            {
                var fromAdapter = ParseLocalNameTable(output, ipAddress);
                if (!string.IsNullOrEmpty(fromAdapter))
                    return fromAdapter;

                return ParseFirstUniqueName(output);
            }

            return ParseFirstUniqueName(output);
        }
        catch
        {
            // nbtstat unavailable or host has no NetBIOS name.
        }

        return "";
    }

    /// <summary>NetBIOS node status request (UDP 137). Devices without NetBIOS stay silent.</summary>
    public static async Task<string> QueryNameAsync(string ipAddress, CancellationToken cancellationToken = default)
    {
        try
        {
            using var client = new UdpClient(AddressFamily.InterNetwork);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(1500);

            var request = new byte[50];
            request[1] = 0x42;              // transaction id
            request[5] = 1;                 // one question
            request[12] = 32;               // encoded name length
            request[13] = (byte)'C';        // "*" then fifteen zero bytes, two letters per byte
            request[14] = (byte)'K';
            Array.Fill(request, (byte)'A', 15, 30);
            request[47] = 0x21;             // NBSTAT
            request[49] = 1;                // class IN

            await client.SendAsync(request, new IPEndPoint(IPAddress.Parse(ipAddress), 137), timeout.Token);
            var reply = await client.ReceiveAsync(timeout.Token);
            return ParseNodeStatus(reply.Buffer);
        }
        catch
        {
            // No answer, or not a NetBIOS device.
            return "";
        }
    }

    // Header (12), name (34), type, class, TTL, data length (10), name count, then 18 bytes per name.
    private static string ParseNodeStatus(byte[] data)
    {
        const int countAt = 56;
        if (data.Length <= countAt)
            return "";

        for (var i = 0; i < data[countAt]; i++)
        {
            var at = countAt + 1 + i * 18;
            if (at + 18 > data.Length)
                break;

            var isGroup = (data[at + 16] & 0x80) != 0;
            if (data[at + 15] == 0x00 && !isGroup)
                return Encoding.ASCII.GetString(data, at, 15).Trim('\0', ' ');
        }

        return "";
    }

    private static string ParseLocalNameTable(string output, string ipAddress)
    {
        var marker = $"[{ipAddress}]";
        var inSection = false;
        foreach (var line in output.Split('\n', '\r'))
        {
            if (line.Contains("Node IpAddress:", StringComparison.OrdinalIgnoreCase))
            {
                inSection = line.Contains(marker, StringComparison.OrdinalIgnoreCase);
                continue;
            }

            if (!inSection)
                continue;

            var match = UniqueNameRegex.Match(line);
            if (match.Success)
                return match.Groups[1].Value.Trim();
        }

        return "";
    }

    private static string ParseFirstUniqueName(string output)
    {
        foreach (var line in output.Split('\n', '\r'))
        {
            var match = UniqueNameRegex.Match(line);
            if (match.Success)
                return match.Groups[1].Value.Trim();
        }

        return "";
    }
}