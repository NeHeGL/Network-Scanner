# Network Scanner

## Easy setup (from the source code)

Download the source (**Code**, then **Download ZIP**) and unzip it. Then:

- **Windows:** double-click `setup.bat`.
- **Linux and macOS:** run `sh setup.sh`.

A small window offers **Start app**, **Build single program** and **Add shortcuts**. It installs what is needed, and asks before installing Python or other tools.
The menu itself runs on Python; if you only want to build, you can run the build script directly instead.

![Network Scanner](app_image.jpg)

**2026 Jeff Molofee (NeHe)**

See every device on your home network, give each one a name you'll recognise, and find out when something new or unexpected shows up.

Runs on Windows and Linux (tested on Ubuntu), and builds on macOS (untested).

## Why?

Your router's device list is usually a wall of cryptic host names, MAC addresses, and "unknown" entries. Network Scanner finds everything that answers on your local network, works out who made it, checks what it's running, and lets you label each device with an **owner**, a **location** and a **name**. Your labels follow the device even when its IP address changes. It also warns you when a known device suddenly appears with a different MAC address.

## Features

- **Fast scan** of your local subnet (or any range you choose) using ping plus the system's ARP table, so devices that ignore ping are still found
- **Device details:** host name, NetBIOS name, MAC address, maker (from the built-in IEEE vendor list), ping time, TTL, and common open ports
- **Bonjour / UPnP announcements** that devices broadcast about themselves
- **Custom labels:** Owner, Location and Custom Name, saved by MAC address so they survive IP changes
- **MAC change alerts:** flags private/randomised MACs and devices whose MAC address changed
- **Deep scan:** retries silent addresses to catch sleeping phones and IoT gear
- **Search box** (Ctrl+F) that filters every column, including MACs typed with or without separators
- **Export to CSV**, copy the device list, and back up or restore your custom labels
- **Dark and light themes**
- Built-in help (F1)
- One program file, no installer

## What's New

### v2.0.1

- **Fixed:** the **Advertised** column could stay empty. The app now asks on every network adapter, not only the one the system picked.
- **Fixed:** Bonjour replies were not being read. Devices now show their service and friendly name.
- **Fixed:** the UPnP search request was malformed, so some devices could ignore it.

### v2.0.0

- The interface is rebuilt in Avalonia, so the same program now runs on Linux as well as Windows, and builds on macOS. Your labels and settings carry over.
- Offline devices are now shown with grey text, as the help describes.
- Fixed: a device's Bonjour/UPnP announcement could mark an online row as not online.
- Fixed: the table copied to the clipboard had wrong positions in its HTML format.
- NetBIOS names are read on Linux and macOS too.

### v1.1.2

- The program now loads its libraries in memory at startup instead of unpacking them to disk first, and the built-in MAC vendor list is read from inside the `.exe`.

### v1.1.1

- Updated from .NET 9 to .NET 10 LTS. .NET 9 support ended on 2026-11-10; the `.exe` is still self-contained, so there is nothing new to install.
- Text you type into the Owner, Location and Custom Name cells now uses the theme colours instead of black.

### v1.0.0

- First public release.

## Requirements

- **Windows 10 or 11**, or **Linux** (tested on Ubuntu; build from source). macOS builds from source and is untested.
- No .NET install needed for the release `.exe` (it's self-contained)
- To build from source: the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)

## Download

Grab the latest zip from [Releases](https://github.com/NeHeGL/Network-Scanner/releases), extract it, and run `NetworkScanner.exe`. There's nothing to install.

Windows may show a SmartScreen warning the first time because the exe isn't code-signed. Choose **More info → Run anyway**.

## Usage

1. The app scans your network when it opens (turn this off with **Scan → Scan on startup**). Press **F5** or click **Scan network** to scan again.
2. Click a device's **Owner**, **Location** or **Custom Name** cell to label it.
3. Type in the **Search** box to filter the list by anything: IP, MAC, name, vendor, port.
4. Turn on **Scan → Deep scan** to find devices that are asleep.
5. Use **Help → View help (F1)** for a full guide to every menu and column.

## Build from source

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) (`dotnet --version` should print 10.x).

### Linux and macOS

```sh
sh build_linux.sh    # or: sh build_mac.sh
./network-scanner
```

This builds one self-contained program, `network-scanner`. On Ubuntu and Debian the script installs anything missing (it asks for your `sudo` password). Tested on Ubuntu; **the macOS build has not been tried, as the author has no Mac**.

### Build the release `.exe` (Windows)

Double-click **`build_windows.bat`**, or run it from a command prompt:

```bat
build_windows.bat
```

This publishes a self-contained, single-file `NetworkScanner.exe` (about 60 MB) into the project root. The .NET runtime and the vendor database are bundled inside, so the exe runs on any Windows 10/11 PC without installing anything. The intermediate output lands in `publish\`.

### Run during development

Press **Start app** in the setup menu (`setup.bat`, or `sh setup.sh`).

Or with the .NET CLI directly:

```powershell
dotnet run --project NetworkScanner -c Release
```

You can also open `NetworkScanner.sln` in Visual Studio 2022 (17.12 or newer) and press F5.

### Demo mode

Starting the app with `--demo` shows a made-up network of 22 devices instead of scanning. Nothing is scanned or saved in this mode, which makes it safe for screenshots. The fake devices live in `NetworkScanner/Services/DemoData.cs`.

### Updating the vendor database

`NetworkScanner/Data/oui-vendors.json` is generated from the IEEE MAC address registry. To refresh it before a build:

```powershell
.\NetworkScanner\Data\update-oui.ps1
```

Users can also refresh their own copy at any time from **Tools → Update vendor database**.

### Releasing

Releases are built by GitHub Actions (`.github/workflows/release.yml`):

1. Add a `### vX.Y.Z` section under **What's New** in this README and push it.
2. Open **Actions → Release → Run workflow** and enter the version (e.g. `v1.0.1`).

The workflow runs `build_windows.bat` (the same script as above), zips `NetworkScanner.exe` with this README, `LICENSE` and `app_image.jpg` as `Network-Scanner-vX.Y.Z-windows-x64.zip`, tags the commit and publishes the release using that What's New section as the notes.

## Your data

Everything the app saves stays on your computer, in `%LOCALAPPDATA%\NetworkScanner` (Windows), `~/.local/share/NetworkScanner` (Linux) or `~/Library/Application Support/NetworkScanner` (macOS):

| File | Contents |
|---|---|
| `device-custom.json` | Your custom labels (Owner, Location, Custom Name), keyed by MAC address |
| `app-settings.json` | Preferences and custom scan range |
| `device-baseline.json` | MAC history used for alerts |
| `device-presence.json` | Last-seen details for offline devices |
| `app.log` | Error details, if anything goes wrong |

Files are written safely (a complete new copy replaces the old one), and a damaged file is set aside rather than overwritten. Nothing is sent anywhere. The only network traffic outside your LAN is the optional vendor database download from the IEEE.

## Notes

- The app only sees devices that answer during a scan. A device your router lists may be asleep; try Deep scan or wake it up.
- Many phones use a private (randomised) MAC per Wi-Fi network, so their labels may not carry over if the MAC changes.
- Scan only networks you own or have permission to scan.

## License

Licensed under the **GNU General Public License v3.0** (GPL-3.0). Free to use and change; if you share a modified version, you must share its source under the same license. See [LICENSE](LICENSE).

© 2026 Jeff Molofee

## Support

If you find this project useful, you can support my work on [Ko-fi](https://ko-fi.com/nehegl).

[![Support me on Ko-fi](https://ko-fi.com/img/githubbutton_sm.svg)](https://ko-fi.com/nehegl)
