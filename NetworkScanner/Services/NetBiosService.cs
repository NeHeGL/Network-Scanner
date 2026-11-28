using System.Diagnostics;
using System.Text.RegularExpressions;

namespace NetworkScanner.Services;

public static class NetBiosService
{
    private static readonly Regex UniqueNameRegex = new(
        @"^\s*([^\s<]+)\s+<00>\s+UNIQUE",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public static async Task<string> GetNameAsync(string ipAddress, CancellationToken cancellationToken = default)
    {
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