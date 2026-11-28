namespace NetworkScanner.Services;

public static class IpAddressSort
{
    /// <summary>
    /// Builds a lexicographic sort key (e.g. 192.168.001.010) without changing display text.
    /// </summary>
    public static string ToSortKey(string? ip)
    {
        if (string.IsNullOrWhiteSpace(ip))
            return "";

        var parts = ip.Split('.');
        if (parts.Length != 4)
            return ip;

        var padded = new string[4];
        for (var i = 0; i < 4; i++)
        {
            if (!int.TryParse(parts[i], out var octet) || octet is < 0 or > 255)
                return ip;

            padded[i] = octet.ToString("000");
        }

        return string.Join('.', padded);
    }
}