using System.Globalization;
using System.IO;
using System.Text;
using Avalonia.Input;
using Avalonia.Input.Platform;
using NetworkScanner.Models;

namespace NetworkScanner.Services;

public static class ScanExportService
{
    private const string ColumnSeparator = " | ";

    private static readonly int[] MaxClipboardColumnWidths =
    [
        15, 12, 12, 40, 32, 20, 17, 28, 10, 5, 48, 64, 72
    ];

    /// <summary>Puts the rows on the clipboard as plain text, plus an HTML and an RTF table.</summary>
    public static async Task CopyHostsToClipboardAsync(
        IClipboard clipboard, IEnumerable<HostEntry> hosts, bool includeAlerts)
    {
        var list = OrderByIp(hosts);
        var headers = GetHeaders(includeAlerts);
        var rows = BuildRows(list, includeAlerts).ToList();
        var aligned = BuildFixedWidthText(headers, rows);
        var table = BuildHtmlTable(headers, rows);

        var item = new DataTransferItem();
        item.Set(DataFormat.Text, aligned);

        // Each system has its own names for the rich formats.
        if (OperatingSystem.IsWindows())
        {
            SetBytes(item, "HTML Format", WrapHtmlFragment(table));
            SetBytes(item, "Rich Text Format", BuildRtfTable(headers, rows));
        }
        else if (OperatingSystem.IsMacOS())
        {
            SetBytes(item, "public.html", table);
            SetBytes(item, "public.rtf", BuildRtfTable(headers, rows));
        }
        else
        {
            SetBytes(item, "text/html", table);
        }

        var data = new DataTransfer();
        data.Add(item);
        await clipboard.SetDataAsync(data);

        // Keep the data available after the program closes.
        if (OperatingSystem.IsWindows())
            await clipboard.FlushAsync();
    }

    private static void SetBytes(DataTransferItem item, string format, string value) =>
        item.Set(DataFormat.CreateBytesPlatformFormat(format), Encoding.UTF8.GetBytes(value));

    /// <summary>Same order as the grid's default IP sort (not raw scan discovery order).</summary>
    public static List<HostEntry> OrderByIp(IEnumerable<HostEntry> hosts) =>
        hosts.OrderBy(h => h.IpSortKey, StringComparer.Ordinal).ToList();

    public static string BuildFixedWidthText(IEnumerable<HostEntry> hosts, bool includeAlerts)
    {
        var headers = GetHeaders(includeAlerts);
        var rows = BuildRows(OrderByIp(hosts), includeAlerts).ToList();
        return BuildFixedWidthText(headers, rows);
    }

    private static string BuildFixedWidthText(string[] headers, IReadOnlyList<string[]> rows)
    {
        var widths = MeasureColumnWidths(headers, rows);
        var sb = new StringBuilder();
        sb.AppendLine(FormatRow(headers, widths));
        foreach (var row in rows)
            sb.AppendLine(FormatRow(row, widths));

        return sb.ToString();
    }

    public static void WriteCsvFile(string path, IEnumerable<HostEntry> hosts, bool includeAlerts)
    {
        var sb = new StringBuilder();
        var headers = GetHeaders(includeAlerts);
        sb.AppendLine(string.Join(',', headers.Select(CsvEscape)));

        foreach (var row in BuildRows(OrderByIp(hosts), includeAlerts))
            sb.AppendLine(string.Join(',', row.Select(CsvEscape)));

        File.WriteAllText(path, sb.ToString(), Encoding.UTF8);
    }

    private static string[] GetHeaders(bool includeAlerts)
    {
        var headers = new List<string>
        {
            "IP",
            "Owner",
            "Location",
            "Custom Name",
            "Host name",
            "NetBIOS",
            "MAC",
            "Vendor",
            "Ping (ms)",
            "TTL",
            "Open ports",
            "Advertised"
        };

        if (includeAlerts)
            headers.Add("Alerts");

        return headers.ToArray();
    }

    private static IEnumerable<string[]> BuildRows(IEnumerable<HostEntry> hosts, bool includeAlerts)
    {
        foreach (var h in hosts)
            yield return RowValues(h, includeAlerts);
    }

    private static string[] RowValues(HostEntry h, bool includeAlerts)
    {
        var row = new List<string>
        {
            SanitizeCell(h.IpAddress),
            SanitizeCell(h.Owner),
            SanitizeCell(h.Location),
            SanitizeCell(h.CustomName),
            SanitizeCell(h.HostName),
            SanitizeCell(h.NetBiosName),
            SanitizeCell(h.MacAddress),
            SanitizeCell(h.Vendor),
            SanitizeCell(h.ResponseTimeMs >= 0 ? h.ResponseTimeMs.ToString(CultureInfo.InvariantCulture) : ""),
            SanitizeCell(h.Ttl >= 0 ? h.Ttl.ToString(CultureInfo.InvariantCulture) : ""),
            SanitizeCell(h.OpenPorts),
            SanitizeCell(h.Advertised)
        };

        if (includeAlerts)
            row.Add(SanitizeCell(h.Alert));

        return row.ToArray();
    }

    /// <summary>Tabs/newlines in values break space-padded columns in plain-text editors.</summary>
    private static string SanitizeCell(string? value)
    {
        if (string.IsNullOrEmpty(value))
            return "";

        return value
            .Replace('\t', ' ')
            .Replace('\r', ' ')
            .Replace('\n', ' ');
    }

    private static int[] MeasureColumnWidths(string[] headers, IReadOnlyList<string[]> rows)
    {
        var widths = headers.Select(h => h.Length).ToArray();

        foreach (var row in rows)
        {
            for (var i = 0; i < widths.Length && i < row.Length; i++)
                widths[i] = Math.Max(widths[i], row[i].Length);
        }

        for (var i = 0; i < widths.Length; i++)
        {
            if (i < MaxClipboardColumnWidths.Length)
                widths[i] = Math.Min(widths[i], MaxClipboardColumnWidths[i]);
        }

        return widths;
    }

    private static string FormatRow(IReadOnlyList<string> cells, int[] widths)
    {
        var sb = new StringBuilder();
        for (var i = 0; i < cells.Count; i++)
        {
            if (i > 0)
                sb.Append(ColumnSeparator);

            var width = i < widths.Length ? widths[i] : cells[i].Length;
            sb.Append(FitToWidth(cells[i], width).PadRight(width));
        }

        return sb.ToString();
    }

    private static string FitToWidth(string value, int width)
    {
        if (width <= 0)
            return "";

        if (value.Length <= width)
            return value;

        if (width == 1)
            return "…";

        return value[..(width - 1)] + "…";
    }

    private static string BuildHtmlTable(string[] headers, IReadOnlyList<string[]> rows)
    {
        var sb = new StringBuilder();
        sb.Append("<table border=\"1\" cellpadding=\"4\" cellspacing=\"0\" style=\"border-collapse:collapse;font-family:Segoe UI;font-size:9pt;\">");
        sb.Append("<thead><tr>");
        foreach (var header in headers)
            sb.Append("<th>").Append(HtmlEncode(header)).Append("</th>");
        sb.Append("</tr></thead><tbody>");

        foreach (var row in rows)
        {
            sb.Append("<tr>");
            foreach (var cell in row)
                sb.Append("<td>").Append(HtmlEncode(cell)).Append("</td>");
            sb.Append("</tr>");
        }

        sb.Append("</tbody></table>");
        return sb.ToString();
    }

    private static string BuildRtfTable(string[] headers, IReadOnlyList<string[]> rows)
    {
        const int cellWidthTwips = 2000;
        var sb = new StringBuilder();
        sb.Append(@"{\rtf1\ansi\deff0{\fonttbl{\f0\fmodern\fcharset0 Courier New;}}\f0\fs18");

        void AppendRow(IReadOnlyList<string> cells)
        {
            sb.Append(@"\trowd\trleft0\trrh300");
            for (var i = 0; i < cells.Count; i++)
                sb.Append(CultureInfo.InvariantCulture, $@"\cellx{(i + 1) * cellWidthTwips}");

            foreach (var cell in cells)
            {
                sb.Append(' ');
                sb.Append(RtfEscape(cell));
                sb.Append(@"\cell");
            }

            sb.Append(@"\row");
        }

        AppendRow(headers);
        foreach (var row in rows)
            AppendRow(row);

        sb.Append('}');
        return sb.ToString();
    }

    private static string RtfEscape(string value)
    {
        if (string.IsNullOrEmpty(value))
            return "";

        var sb = new StringBuilder(value.Length);
        foreach (var ch in value)
        {
            if (ch is '\\' or '{' or '}')
                sb.Append('\\').Append(ch);
            else if (ch <= 0x7f)
                sb.Append(ch);
            else
                sb.Append(CultureInfo.InvariantCulture, $"\\u{(int)ch}?");
        }

        return sb.ToString();
    }

    private static string WrapHtmlFragment(string tableHtml)
    {
        const string start = "<html><head><meta charset=\"utf-8\"></head><body><!--StartFragment-->";
        const string end = "<!--EndFragment--></body></html>";

        // Offsets count UTF-8 bytes from the start of the whole text, this header included.
        static string Header(int startHtml, int endHtml, int startFragment, int endFragment) =>
            $"Version:0.9\r\nStartHTML:{startHtml:D8}\r\nEndHTML:{endHtml:D8}\r\n" +
            $"StartFragment:{startFragment:D8}\r\nEndFragment:{endFragment:D8}\r\n";

        var startHtml = Header(0, 0, 0, 0).Length;
        var startFragment = startHtml + start.Length;
        var endFragment = startFragment + Encoding.UTF8.GetByteCount(tableHtml);
        return Header(startHtml, endFragment + end.Length, startFragment, endFragment) + start + tableHtml + end;
    }

    private static string HtmlEncode(string value)
    {
        if (string.IsNullOrEmpty(value))
            return "";

        return value
            .Replace("&", "&amp;", StringComparison.Ordinal)
            .Replace("<", "&lt;", StringComparison.Ordinal)
            .Replace(">", "&gt;", StringComparison.Ordinal)
            .Replace("\"", "&quot;", StringComparison.Ordinal);
    }

    private static string CsvEscape(string value)
    {
        if (value.Contains('"') || value.Contains(',') || value.Contains('\n') || value.Contains('\r'))
            return "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";

        return value;
    }
}