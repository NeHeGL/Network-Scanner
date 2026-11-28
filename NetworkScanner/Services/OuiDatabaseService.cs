using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace NetworkScanner.Services;

public static class OuiDatabaseService
{
    private const string OuiCsvUri = "https://standards-oui.ieee.org/oui/oui.csv";

    public static string UserVendorDatabasePath =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "NetworkScanner",
            "oui-vendors.json");

    public static async Task<int> UpdateUserDatabaseAsync(CancellationToken cancellationToken = default)
    {
        using var client = new HttpClient { Timeout = TimeSpan.FromMinutes(2) };
        await using var stream = await client.GetStreamAsync(OuiCsvUri, cancellationToken);
        using var reader = new StreamReader(stream);

        _ = await reader.ReadLineAsync(cancellationToken);
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        while (!reader.EndOfStream)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var line = await reader.ReadLineAsync(cancellationToken);
            if (string.IsNullOrWhiteSpace(line))
                continue;

            var parts = ParseCsvLine(line);
            if (parts.Count < 3)
                continue;

            var assignment = parts[1].Replace("-", "").Replace(":", "").Trim().ToUpperInvariant();
            if (assignment.Length != 6)
                continue;

            var org = parts[2].Trim();
            if (string.IsNullOrWhiteSpace(org) || org.Equals("Private", StringComparison.OrdinalIgnoreCase))
                continue;

            map[assignment] = org;
        }

        var dir = Path.GetDirectoryName(UserVendorDatabasePath)!;
        Directory.CreateDirectory(dir);
        var json = JsonSerializer.Serialize(new { ByPrefix = map });
        await File.WriteAllTextAsync(UserVendorDatabasePath, json, cancellationToken);
        MacVendorLookup.Reload();
        return map.Count;
    }

    private static List<string> ParseCsvLine(string line)
    {
        var result = new List<string>();
        var current = new StringBuilder();
        var inQuotes = false;

        foreach (var ch in line)
        {
            if (ch == '"')
            {
                inQuotes = !inQuotes;
                continue;
            }

            if (ch == ',' && !inQuotes)
            {
                result.Add(current.ToString());
                current.Clear();
                continue;
            }

            current.Append(ch);
        }

        result.Add(current.ToString());
        return result;
    }
}