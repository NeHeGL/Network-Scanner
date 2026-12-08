using System.IO;
using System.Text.Json;

namespace NetworkScanner.Services;

public static class MacVendorLookup
{
    private static readonly object LoadLock = new();
    private static Dictionary<string, string>? _byPrefix;
    private static bool _loadAttempted;

    public static string Lookup(string? mac)
    {
        if (string.IsNullOrWhiteSpace(mac))
            return "";

        var hex = new string(mac.Where(c => char.IsAsciiHexDigit(c)).ToArray()).ToUpperInvariant();
        if (hex.Length < 6)
            return "";

        var prefix = hex[..6];
        EnsureLoaded();

        return _byPrefix is not null && _byPrefix.TryGetValue(prefix, out var vendor) ? vendor : "";
    }

    private static void EnsureLoaded()
    {
        if (_loadAttempted)
            return;

        lock (LoadLock)
        {
            if (_loadAttempted)
                return;

            _loadAttempted = true;
            _byPrefix = LoadDatabase();
        }
    }

    private static Dictionary<string, string>? LoadDatabase()
    {
        foreach (var path in CandidatePaths())
        {
            try
            {
                if (!File.Exists(path))
                    continue;

                var json = File.ReadAllText(path);
                var data = JsonSerializer.Deserialize<OuiFile>(json);
                if (data?.ByPrefix is { Count: > 0 })
                    return new Dictionary<string, string>(data.ByPrefix, StringComparer.OrdinalIgnoreCase);
            }
            catch
            {
                // Try next path.
            }
        }

        // Fall back to the copy built into the program.
        try
        {
            using var stream = typeof(MacVendorLookup).Assembly.GetManifestResourceStream("oui-vendors.json");
            if (stream is not null)
            {
                var data = JsonSerializer.Deserialize<OuiFile>(stream);
                if (data?.ByPrefix is { Count: > 0 })
                    return new Dictionary<string, string>(data.ByPrefix, StringComparer.OrdinalIgnoreCase);
            }
        }
        catch
        {
            // No vendor names then.
        }

        return null;
    }

    public static void Reload()
    {
        lock (LoadLock)
        {
            _byPrefix = null;
            _loadAttempted = false;
        }
    }

    private static IEnumerable<string> CandidatePaths()
    {
        yield return OuiDatabaseService.UserVendorDatabasePath;
        yield return Path.Combine(AppContext.BaseDirectory, "Data", "oui-vendors.json");
        yield return Path.Combine(AppContext.BaseDirectory, "oui-vendors.json");
    }

    private sealed class OuiFile
    {
        public Dictionary<string, string> ByPrefix { get; set; } =
            new(StringComparer.OrdinalIgnoreCase);
    }
}