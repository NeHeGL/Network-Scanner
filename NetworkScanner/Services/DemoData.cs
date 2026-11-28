using NetworkScanner.Models;

namespace NetworkScanner.Services;

/// <summary>
/// Demo mode (start with --demo): shows made-up devices instead of scanning, for screenshots
/// that reveal nothing about the real network. Nothing is scanned or saved in this mode.
/// </summary>
public static class DemoData
{
    public static bool IsEnabled { get; } =
        Environment.GetCommandLineArgs().Any(a => a.Equals("--demo", StringComparison.OrdinalIgnoreCase));

    public const string RangeText = "192.168.1.0/24";
    public const string AdapterName = "Wi-Fi";
    public const int AddressCount = 254;
    public const string GatewayIp = "192.168.1.1";
    public const string LocalPcIp = "192.168.1.42";

    public static IReadOnlyList<HostEntry> CreateHosts()
    {
        // ip, owner, location, custom name, host name, netbios, mac, vendor, ping, ttl, ports, advertised, alert
        var rows = new (string, string, string, string, string, string, string, string, long, int, string, string, string)[]
        {
            ("192.168.1.1",   "home",  "office",      "main router",         "router.lan",            "",          "04:D9:F5:1A:2B:01", "ASUSTek COMPUTER INC.",                1,   64,  "53, 80, 443", "", ""),
            ("192.168.1.10",  "home",  "office",      "nas",                 "storage.lan",           "STORAGE",   "00:11:32:5C:7E:10", "Synology Incorporated",                1,   64,  "80, 139, 445, 5000", "_smb._tcp storage", ""),
            ("192.168.1.12",  "home",  "office",      "laser printer",       "printer.lan",           "",          "3C:2A:F4:61:0D:12", "Brother Industries, LTD.",             4,   255, "80, 443, 631", "_ipp._tcp Brother Laser", ""),
            ("192.168.1.15",  "home",  "living room", "smart tv",            "living-room-tv.lan",    "",          "A8:23:FE:44:91:15", "LG Electronics",                       6,   64,  "", "urn:dial-multiscreen-org:service:dial:1", ""),
            ("192.168.1.18",  "home",  "living room", "streaming box",       "streamer.lan",          "",          "F0:18:98:3B:72:18", "Apple, Inc.",                          2,   64,  "5000, 7000", "_airplay._tcp Living Room", ""),
            ("192.168.1.21",  "home",  "kitchen",     "smart speaker",       "kitchen-speaker.lan",   "",          "44:65:0D:9E:20:21", "Amazon Technologies Inc.",             9,   64,  "", "", ""),
            ("192.168.1.24",  "home",  "hallway",     "thermostat",          "thermostat.lan",        "",          "18:B4:30:C2:55:24", "Nest Labs Inc.",                       14,  64,  "", "", ""),
            ("192.168.1.27",  "home",  "front door",  "doorbell camera",     "",                      "",          "B0:09:DA:71:3E:27", "Ring LLC",                             38,  64,  "", "", ""),
            ("192.168.1.30",  "home",  "garage",      "garage door opener",  "",                      "",          "24:0A:C4:8F:16:30", "Espressif Inc.",                       22,  255, "80", "", ""),
            ("192.168.1.33",  "home",  "basement",    "hue bridge",          "hue-bridge.lan",        "",          "00:17:88:6A:B4:33", "Philips Lighting BV",                  3,   64,  "80, 443", "_hue._tcp Hue Bridge", ""),
            ("192.168.1.36",  "home",  "basement",    "home server",         "pi-server.lan",         "",          "DC:A6:32:0B:5D:36", "Raspberry Pi Trading Ltd",             1,   64,  "22, 80, 443", "", ""),
            ("192.168.1.42",  "alex",  "office",      "desktop pc",          "alex-desktop.lan",      "ALEX-DESKTOP", "B4:2E:99:E7:08:42", "GIGA-BYTE TECHNOLOGY CO.,LTD.",     0,   128, "135, 445", "", ""),
            ("192.168.1.45",  "alex",  "office",      "work laptop",         "alex-laptop.lan",       "ALEX-LAPTOP", "8C:16:45:2D:C9:45", "LCFC(HeFei) Electronics Technology",  5,   128, "", "", ""),
            ("192.168.1.51",  "alex",  "",            "phone",               "alexs-phone.lan",       "",          "3C:22:FB:90:6E:51", "Apple, Inc.",                          -1,  -1,  "", "", ""),
            ("192.168.1.52",  "sam",   "",            "phone",               "sams-phone.lan",        "",          "5A:1F:C3:28:A7:52", "",                                     -1,  -1,  "", "", "Possible private/randomized MAC (locally administered)"),
            ("192.168.1.55",  "sam",   "bedroom",     "tablet",              "sams-tablet.lan",       "",          "AC:BC:32:4F:19:55", "Apple, Inc.",                          48,  64,  "", "", ""),
            ("192.168.1.60",  "jordan", "bedroom",    "game console",        "console.lan",           "",          "7C:BB:8A:13:E2:60", "Nintendo Co.,Ltd",                     -1,  -1,  "", "", ""),
            ("192.168.1.61",  "jordan", "bedroom",    "laptop",              "jordan-laptop.lan",     "JORDAN-LT", "70:CD:0D:A5:3C:61", "Intel Corporate",                      7,   128, "", "", ""),
            ("192.168.1.70",  "home",  "laundry",     "washing machine",     "",                      "",          "60:01:94:D4:8B:70", "Espressif Inc.",                       65,  255, "", "", ""),
            ("192.168.1.74",  "home",  "backyard",    "outdoor camera",      "",                      "",          "9C:8E:CD:27:F1:74", "Amcrest Technologies",                 12,  64,  "80, 554", "", ""),
            ("192.168.1.80",  "home",  "office",      "mesh access point",   "mesh-node.lan",         "",          "FC:EC:DA:58:0A:80", "Ubiquiti Inc",                         2,   64,  "22, 443", "", ""),
            ("192.168.1.88",  "",      "",            "",                    "",                      "",          "50:C7:BF:B1:64:88", "TP-LINK TECHNOLOGIES CO.,LTD.",        11,  64,  "80", "", "MAC changed for smart-plug: was 50:C7:BF:0E:22:3A"),
        };

        return rows.Select(r => new HostEntry
        {
            IpAddress = r.Item1,
            Owner = r.Item2,
            Location = r.Item3,
            CustomName = r.Item4,
            HostName = r.Item5,
            NetBiosName = r.Item6,
            MacAddress = r.Item7,
            Vendor = r.Item8,
            ResponseTimeMs = r.Item9,
            Ttl = r.Item10,
            OpenPorts = r.Item11,
            Advertised = r.Item12,
            Alert = r.Item13,
            Status = "Alive",
            IsGateway = r.Item1 == GatewayIp,
            IsLocalPc = r.Item1 == LocalPcIp
        }).ToList();
    }
}
