using System.Reflection;

namespace NetworkScanner.Services;

/// <summary>One page in the help window.</summary>
/// <param name="Title">Shown in the topic list and as the page heading.</param>
/// <param name="Body">
/// Paragraphs separated by blank lines. Lines starting with "• " are bullets,
/// lines starting with "## " are sub-headings, and **text** is bold.
/// </param>
public sealed record HelpTopic(string Title, string Body);

/// <summary>
/// All user-facing help text. Menu names here must match MainWindow.axaml exactly.
/// </summary>
public static class AppHelpText
{
    public static string VersionText
    {
        get
        {
            var assembly = Assembly.GetExecutingAssembly();
            var informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            // Strip any "+commit" suffix the SDK appends.
            var version = informational?.Split('+')[0] ?? assembly.GetName().Version?.ToString(3) ?? "unknown";
            return $"Version {version}";
        }
    }

    public const string Author = "Jeff Molofee (NeHe)";

    public static IReadOnlyList<HelpTopic> Build(int nonResponsiveRetrySeconds, string dataFolder) =>
    [
        new("Getting started",
            """
            Network Scanner finds the devices on your local network and shows what it can learn about each one: name, MAC address, maker, response time and open ports.

            ## Your first scan
            • When the app opens it scans automatically (turn this off with **Scan → Scan on startup**).
            • Press **F5** or click **Scan network** to scan again at any time.
            • The line above the button shows the range being scanned, **This PC** (gold) and the **Gateway** (your router, green).

            ## What happens during a scan
            • Every address in the range is pinged, and the system's ARP table is read to catch devices that ignore ping.
            • Devices that are found get looked up further: host name, NetBIOS name, maker (from the MAC address) and a quick check of common ports.
            • The app listens briefly for devices announcing themselves (Bonjour/mDNS and UPnP). That is the **Advertised** column.
            • If **Deep scan** is on, addresses that did not answer get a second, slower attempt.

            ## Labelling your devices
            Click a device's **Owner**, **Location** or **Custom Name** cell to type your own label. Labels are remembered by MAC address, so they stay with the device even if its IP address changes. See **Custom labels**.
            """),

        new("Reading the grid",
            """
            ## Columns
            • **IP**: the device's address on your network.
            • **Owner / Location / Custom Name**: your custom labels. Click to edit.
            • **Host name**: the name your router's DNS gives the device (often ends in .Home or .lan).
            • **NetBIOS**: the Windows network name, mostly for PCs and NAS boxes.
            • **MAC**: the hardware address. Labels and alerts are keyed on this.
            • **Vendor**: the maker, looked up from the first half of the MAC.
            • **Ping (ms)**: round-trip time. **-1** means the device did not answer ping. It was found another way, such as the ARP table.
            • **TTL**: hop limit from the ping reply. Roughly 64 = Linux, Apple, Android or most IoT; 128 = Windows; 255 = routers and printers. **-1** means no ping reply, or (on Linux) that the system did not report it.
            • **Open ports**: common TCP ports that accepted a connection, such as 22 (SSH), 80/443 (web), 445 (file sharing) and 3389 (Remote Desktop).
            • **Advertised**: raw text the device broadcast about itself via Bonjour or UPnP.
            • **Alerts**: warnings about MAC address changes. See **Alerts**.

            ## Row colours
            • **Gold** row: this PC.
            • **Green** row: the gateway (your router).
            • **Grey** row: a device seen in an earlier scan that is not online now (only with **View → Show offline devices**), or an address where nothing answered (only with **View → Show all addresses in range**).

            ## Right-click a row
            • **Copy IP** or **Copy row** to the clipboard.
            • **Clear alert (accept current MAC)**: see **Alerts**.
            • **Forget this device**: after asking, delete its custom labels and last-seen history, for a device that has left your network.

            ## Searching
            Type in the **Search** box (top right, or press **Ctrl+F**) to show only rows where any column contains that text: IP, MAC, host name, vendor, open ports, your custom labels and so on. Upper or lower case does not matter.
            • MAC addresses match with or without separators, so **04d9f5**, **04-D9-F5** and **04:D9:F5** all find the same device.
            • The count beside the box shows how many rows match.
            • Press **Esc** or click **✕** to clear the search.
            • **Copy device list** and **Export to CSV…** include only the rows you can see.

            ## Choosing columns
            Use **View → Columns** to show or hide individual columns, **Show all columns** to bring them all back, or **View → Compact layout** for just IP, labels, MAC and vendor.
            """),

        new("Scan range",
            """
            By default the app scans the network your PC is connected to (for example 192.168.1.0/24, which is 254 addresses).

            ## Changing it
            Click the blue underlined range above **Scan network**, or use **Scan → Set scan range…**. You can enter:
            • A CIDR range: **192.168.1.0/24**
            • A start–end range: **192.168.1.10-192.168.1.50**
            • A single address: **192.168.1.20**

            **Use detected network** in that window returns to your PC's automatic range. Your choice is saved and used next time.
            """),

        new("Custom labels",
            """
            **Owner**, **Location** and **Custom Name** are your own notes about each device. Click a cell in the grid to edit it.

            ## How they are saved
            • Labels are saved by **MAC address**, not IP. If your router gives the device a new IP, the labels follow it.
            • A label can only be saved once the scanner knows the device's real MAC. Devices without a MAC (or with a blank one) cannot be labelled.
            • Labels are saved to device-custom.json in the data folder as soon as you finish editing.

            ## Phones, tablets and private MAC addresses
            Many phones and tablets use a **private (randomised) MAC** per Wi‑Fi network, and some change it periodically. When that happens the device looks new and its labels will not carry over. You can turn off private addressing for your home network in the device's Wi‑Fi settings, or label it again.

            ## Hiding custom labels
            **View → Hide custom labels** hides the three label columns without deleting anything. **View → Columns → Show all columns** brings them back.

            ## Backing up
            • **File → Back up custom labels…** saves only what you typed in yourself (Owner, Location and Custom Name). Scan results, host names, vendors and settings are not included.
            • **File → Restore custom labels…** merges a backup back in. Labels filled in in the backup replace the current ones for that device; nothing is deleted.
            """),

        new("Alerts",
            """
            When **Tools → MAC change alerts** is on, each scan compares devices against what was seen before. Warnings appear in red in the **Alerts** column.

            ## What triggers an alert
            • A device name (host name or NetBIOS) that used to belong to one MAC address now appears with a different one. This can mean the device was replaced, it changed its private MAC, or something on the network is impersonating it.
            • A device using a private/randomised MAC is noted so you know its identity may change.

            Only names the devices report themselves are compared. Your custom labels are never used for alerts.

            ## Clearing an alert
            Click the alert text, or right-click the row and choose **Clear alert (accept current MAC)**. The current MAC is accepted as the device's normal one. Your custom labels are not touched.
            """),

        new("Menus",
            $"""
            ## File
            • **Show data folder…**: open the folder holding your custom labels and settings.
            • **Export to CSV…**: save the current grid as a CSV file (opens in Excel).
            • **Back up custom labels…** / **Restore custom labels…**: save or restore only what you typed in (Owner, Location, Custom Name). See **Custom labels**.
            • **Copy device list**: copy the grid as text and as a table you can paste into email or Word.
            • **Exit**

            ## Scan
            • **Scan now (F5)**: scan the current range.
            • **Stop**: cancel a scan in progress.
            • **Set scan range…**: see **Scan range**.
            • **Scan on startup**: scan automatically when the app opens.
            • **Deep scan**: after the normal scan, retry addresses that did not answer. Slower, but finds sleeping devices; a few last tries run before it finishes.

            ## View
            • **Columns**: show or hide individual columns, or **Show all columns**.
            • **Compact layout**: IP, custom labels, MAC and vendor only.
            • **Hide custom labels**: hide Owner, Location and Custom Name. **Columns → Show all columns** brings them back.
            • **Show all addresses in range**: add a row for every address in the range that did not answer.
            • **Show offline devices**: grey rows for devices seen before that are not online now.
            • **Dark mode**

            ## Tools
            • **Update vendor database**: download the latest MAC-to-maker list from the IEEE.
            • **Deep scan wait time**: how long Deep scan keeps trying each silent address (currently **{nonResponsiveRetrySeconds} seconds**). Longer finds more sleeping devices but takes longer.
            • **MAC change alerts**: turn alert checking on or off. See **Alerts**.

            ## Help
            • **View help (F1)**: this window.
            • **About Network Scanner**: version and data folder.
            """),

        new("Troubleshooting",
            """
            ## A device my router lists is missing
            Your router knows every device that asked it for an address, even ones that are asleep now. This PC can only see devices that answer during the scan.
            • Turn on **Scan → Deep scan**, and try a longer **Tools → Deep scan wait time**.
            • Wake the device (open the app on a phone, press a button on a smart plug) and press **F5**.
            • Turn on **View → Show offline devices** to see devices from earlier scans.

            ## A device has no name
            Many smart-home devices never register a name with the router. Give them a **Custom Name** instead.

            ## Ping shows -1 but the device is listed
            The device does not answer ping (common for phones, consoles and firewalled PCs), but it was found in the ARP table, so it is on the network.

            ## The vendor is blank or wrong
            Use **Tools → Update vendor database**. Devices with private MAC addresses never have a vendor.

            ## Something went wrong
            Errors are written to **app.log** in the data folder (**File → Show data folder…**). If a data file is ever damaged, the app sets it aside with a .corrupt name instead of overwriting it, and tells you when it starts.
            """),

        new("Data files",
            $"""
            Everything the app saves is in:
            {dataFolder}

            • **device-custom.json**: your custom labels. Back this up with **File → Back up custom labels…**.
            • **app-settings.json**: your preferences and custom scan range.
            • **device-baseline.json**: MAC history used for alerts.
            • **device-presence.json**: last-seen details for offline devices.
            • **app.log**: error details, if anything has gone wrong.

            Files are written safely: a new copy is fully written before it replaces the old one, so a crash cannot leave a half-saved file.
            """),
    ];
}
