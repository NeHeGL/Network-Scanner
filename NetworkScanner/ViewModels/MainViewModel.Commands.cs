using System.Diagnostics;
using System.IO;
using System.Text.Json;
using NetworkScanner.Models;
using CommunityToolkit.Mvvm.Input;
using Avalonia.Platform.Storage;
using NetworkScanner.Services;

namespace NetworkScanner.ViewModels;

public partial class MainViewModel
{
    [RelayCommand]
    private async Task OpenDataFolderAsync()
    {
        try
        {
            Directory.CreateDirectory(_profiles.DataDirectory);
            Process.Start(new ProcessStartInfo
            {
                FileName = _profiles.DataDirectory,
                UseShellExecute = true
            });
            StatusText = $"Data folder: {_profiles.DataDirectory}";
        }
        catch (Exception ex)
        {
            await Dialogs.Show("Network Scanner", $"Could not open data folder:\n{ex.Message}");
        }
    }

    [RelayCommand]
    private async Task ExportScanResultsAsync()
    {
        if (Hosts.Count == 0)
        {
            await Dialogs.Show("Export", "Run a scan first.");
            return;
        }

        var path = await PickSaveFileAsync(
            $"network-scan-{DateTime.Now:yyyyMMdd-HHmm}.csv", CsvFiles, JsonFiles);
        if (path is null)
            return;

        try
        {
            if (path.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            {
                var rows = ScanExportService.OrderByIp(Hosts).Select(h => new
                {
                    h.IpAddress,
                    h.Owner,
                    h.Location,
                    CustomName = h.CustomName,
                    h.HostName,
                    h.NetBiosName,
                    h.MacAddress,
                    h.Vendor,
                    h.ResponseTimeMs,
                    h.Ttl,
                    h.OpenPorts,
                    h.Alert
                });
                var json = JsonSerializer.Serialize(rows, new JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(path, json);
            }
            else
            {
                ScanExportService.WriteCsvFile(path, HostsView.Cast<HostEntry>(), MacChangeAlertsEnabled);
            }

            StatusText = $"Exported {VisibleHostCount} row(s) to {Path.GetFileName(path)}.";
        }
        catch (Exception ex)
        {
            await Dialogs.Show("Export", $"Export failed:\n{ex.Message}");
        }
    }

    [RelayCommand]
    private async Task ExportCustomInformationAsync()
    {
        var path = await PickSaveFileAsync($"custom-labels-{DateTime.Now:yyyyMMdd}.json", JsonFiles);
        if (path is null)
            return;

        try
        {
            _profiles.CopyProfilesTo(path);
            StatusText = $"Backed up custom labels to {Path.GetFileName(path)}.";
        }
        catch (Exception ex)
        {
            await Dialogs.Show("Back up custom labels", $"Backup failed:\n{ex.Message}");
        }
    }

    [RelayCommand]
    private async Task ImportCustomInformationAsync()
    {
        if (DemoData.IsEnabled)
        {
            StatusText = "Restore is turned off in demo mode.";
            return;
        }

        var path = await PickOpenFileAsync(JsonFiles);
        if (path is null)
            return;

        try
        {
            var merged = _profiles.MergeImportFromFile(path);
            foreach (var host in Hosts)
                ApplyProfile(host);

            StatusText = $"Restored custom labels — merged {merged} device(s).";
        }
        catch (Exception ex)
        {
            await Dialogs.Show("Restore custom labels", $"Restore failed:\n{ex.Message}");
        }
    }

    [RelayCommand]
    private async Task CopyDeviceListAsync()
    {
        if (Hosts.Count == 0)
        {
            await Dialogs.Show("Copy", "Nothing to copy — run a scan first.");
            return;
        }

        if (Dialogs.MainWindow?.Clipboard is not { } clipboard)
            return;

        await ScanExportService.CopyHostsToClipboardAsync(
            clipboard, HostsView.Cast<HostEntry>(), MacChangeAlertsEnabled);
        StatusText = $"Copied {VisibleHostCount} device(s) to the clipboard.";
    }

    [RelayCommand]
    private async Task UpdateVendorDatabaseAsync()
    {
        StatusText = "Downloading IEEE vendor list…";
        try
        {
            var count = await OuiDatabaseService.UpdateUserDatabaseAsync();
            foreach (var host in Hosts)
            {
                if (string.IsNullOrWhiteSpace(host.MacAddress))
                    continue;
                host.Vendor = MacVendorLookup.Lookup(host.MacAddress);
            }

            StatusText = $"Vendor database updated ({count} prefixes).";
        }
        catch (Exception ex)
        {
            StatusText = "Vendor update failed.";
            await Dialogs.Show("Tools", $"Could not update vendor database:\n{ex.Message}");
        }
    }

    [RelayCommand]
    private void SetListenDuration(string? secondsText)
    {
        if (!int.TryParse(secondsText, out var seconds))
            return;

        ResidualListenSeconds = seconds;
        StatusText = $"Deep scan wait time set to {seconds} seconds per address.";
    }

    [RelayCommand]
    private async Task ChangeScanRangeAsync()
    {
        if (IsScanning)
        {
            await Dialogs.Show("Scan range", "Stop the current scan before changing the range.");
            return;
        }

        var detected = SubnetHelper.DetectLocalNetwork();
        var detectedCidr = detected is null ? null : SubnetHelper.FormatDetectedCidr(detected);
        var current = _settings.ScanRange.Trim();
        if (current.Length == 0)
            current = detectedCidr ?? detected?.RangeDisplay ?? "";

        if (Dialogs.MainWindow is not { } owner)
            return;

        var dialog = new ScanRangeWindow(current, detectedCidr);
        if (!await dialog.ShowDialog<bool>(owner))
            return;

        if (dialog.UseDetectedNetwork)
        {
            _settings.ScanRange = "";
            _settings.Save();
            RefreshNetwork();
            StatusText = detected is null
                ? "Cleared custom range — connect to a network or set a range manually."
                : "Using automatically detected network.";
            return;
        }

        var range = dialog.RangeText.Trim();
        if (range.Length == 0)
        {
            _settings.ScanRange = "";
            _settings.Save();
            RefreshNetwork();
            return;
        }

        var targets = SubnetHelper.ParseRange(range);
        if (targets.Count == 0)
        {
            await Dialogs.Show("Scan range",
                "Could not parse that range. Use CIDR (192.168.1.0/24), start-end, or a single IPv4 address.");
            return;
        }

        _settings.ScanRange = range;
        _settings.Save();
        RefreshNetwork();
        StatusText = $"Scan range: {range} ({targets.Count} addresses).";
    }

    [RelayCommand]
    private async Task ShowHelpAsync()
    {
        if (Dialogs.MainWindow is not { } owner)
            return;

        var topics = AppHelpText.Build(ResidualListenSeconds, _profiles.DataDirectory);
        await new HelpWindow(topics).ShowDialog(owner);
    }

    [RelayCommand]
    private async Task ShowAboutAsync()
    {
        if (Dialogs.MainWindow is { } owner)
            await new AboutWindow(_profiles.DataDirectory).ShowDialog(owner);
    }

    private static readonly FilePickerFileType CsvFiles = new("CSV files") { Patterns = ["*.csv"] };
    private static readonly FilePickerFileType JsonFiles = new("JSON files") { Patterns = ["*.json"] };

    private static async Task<string?> PickSaveFileAsync(string suggestedName, params FilePickerFileType[] types)
    {
        if (Dialogs.MainWindow?.StorageProvider is not { } storage)
            return null;

        var file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            SuggestedFileName = suggestedName,
            DefaultExtension = Path.GetExtension(suggestedName).TrimStart('.'),
            FileTypeChoices = types,
            ShowOverwritePrompt = true
        });
        return file?.TryGetLocalPath();
    }

    private static async Task<string?> PickOpenFileAsync(params FilePickerFileType[] types)
    {
        if (Dialogs.MainWindow?.StorageProvider is not { } storage)
            return null;

        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions { FileTypeFilter = types });
        return files.Count > 0 ? files[0].TryGetLocalPath() : null;
    }
}
