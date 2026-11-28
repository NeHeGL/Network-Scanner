namespace NetworkScanner.Services;

public static class MacAddressHelper
{
    /// <summary>
    /// Locally administered (U/L bit set) — often used for iOS/Android private Wi‑Fi addresses.
    /// Not definitive, but a useful hint.
    /// </summary>
    public static bool IsLikelyPrivateOrRandomized(string? mac)
    {
        if (!ArpTableService.IsResolvedMac(mac))
            return false;

        var hex = new string(mac!.Where(c => char.IsAsciiHexDigit(c)).ToArray());
        if (hex.Length < 2 || !int.TryParse(hex[..2], System.Globalization.NumberStyles.HexNumber, null, out var firstByte))
            return false;

        return (firstByte & 0x02) == 0x02;
    }

    public static bool AreEqual(string? a, string? b)
    {
        if (!ArpTableService.IsResolvedMac(a) || !ArpTableService.IsResolvedMac(b))
            return false;

        var na = Normalize(a!);
        var nb = Normalize(b!);
        return na.Equals(nb, StringComparison.OrdinalIgnoreCase);
    }

    private static string Normalize(string mac)
        => mac.Replace('-', ':').ToUpperInvariant();
}