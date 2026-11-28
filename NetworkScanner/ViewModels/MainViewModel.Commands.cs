using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using NetworkScanner.Models;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using NetworkScanner.Services;

namespace NetworkScanner.ViewModels;

public partial class MainViewModel
{
    [RelayCommand]
    private void OpenDataFolder()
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
            MessageBox.Show($"Could not open data folder:\n{ex.Message}", "Network Scanner",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    [RelayCommand]
    private void ExportScanResults()
    {
        if (Hosts.Count == 0)
        {
            MessageBox.Show("Run a scan first.", "Export", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var dialog = new SaveFileDialog
        {
            Filter = "CSV files (*.csv)|*.csv|JSON files (*.json)|*.json",
            FileName = $"network-scan-{DateTime.Now:yyyyMMdd-HHmm}.csv",
            DefaultExt = ".csv"
        };

        if (dialog.ShowDialog() != true)
            return;

        try
        {
            if (dialog.FileName.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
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
                File.WriteAllText(dialog.FileName, json);
            }
            else
            {
                ScanExportService.WriteCsvFile(dialog.FileName, HostsView.Cast<HostEntry>(), MacChangeAlertsEnabled);
            }

            StatusText = $"Exported {VisibleHostCount} row(s) to {Path.GetFileName(dialog.FileName)}.";
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Export failed:\n{ex.Message}", "Export", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    [RelayCommand]
    private void ExportCustomInformation()
    {
        var dialog = new SaveFileDialog
        {
            Filter = "JSON (*.json)|*.json",
            FileName = $"custom-labels-{DateTime.Now:yyyyMMdd}.json",
            DefaultExt = ".json"
        };

        if (dialog.ShowDialog() != true)
            return;

        try
        {
            _profiles.CopyProfilesTo(dialog.FileName);
            StatusText = $"Backed up custom labels to {Path.GetFileName(dialog.FileName)}.";
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Backup failed:\n{ex.Message}", "Back up custom labels", MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    [RelayCommand]
    private void ImportCustomInformation()
    {
        if (DemoData.IsEnabled)
        {
            StatusText = "Restore is turned off in demo mode.";
            return;
        }

        var dialog = new OpenFileDialog
        {
            Filter = "JSON (*.json)|*.json",
            DefaultExt = ".json"
        };

        if (dialog.ShowDialog() != true)
            return;

        try
        {
            var merged = _profiles.MergeImportFromFile(dialog.FileName);
            foreach (var host in Hosts)
                ApplyProfile(host);

            StatusText = $"Restored custom labels — merged {merged} device(s).";
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Restore failed:\n{ex.Message}", "Restore custom labels", MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    [RelayCommand]
    private void CopyDeviceList()
    {
        if (Hosts.Count == 0)
        {
            MessageBox.Show("Nothing to copy — run a scan first.", "Copy", MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        ScanExportService.CopyHostsToClipboard(HostsView.Cast<HostEntry>(), MacChangeAlertsEnabled);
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
            MessageBox.Show($"Could not update vendor database:\n{ex.Message}", "Tools",
                MessageBoxButton.OK, MessageBoxImage.Warning);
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
    private void ChangeScanRange()
    {
        if (IsScanning)
        {
            MessageBox.Show("Stop the current scan before changing the range.", "Scan range",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var detected = SubnetHelper.DetectLocalNetwork();
        var detectedCidr = detected is null ? null : SubnetHelper.FormatDetectedCidr(detected);
        var current = _settings.ScanRange.Trim();
        if (current.Length == 0)
            current = detectedCidr ?? detected?.RangeDisplay ?? "";

        var dialog = new ScanRangeWindow(current, detectedCidr)
        {
            Owner = Application.Current.MainWindow
        };
        if (dialog.ShowDialog() != true)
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
            MessageBox.Show(
                "Could not parse that range. Use CIDR (192.168.1.0/24), start-end, or a single IPv4 address.",
                "Scan range", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        _settings.ScanRange = range;
        _settings.Save();
        RefreshNetwork();
        StatusText = $"Scan range: {range} ({targets.Count} addresses).";
    }

    [RelayCommand]
    private void ShowHelp()
    {
        var topics = AppHelpText.Build(ResidualListenSeconds, _profiles.DataDirectory);
        new HelpWindow(topics) { Owner = Application.Current.MainWindow }.ShowDialog();
    }

    [RelayCommand]
    private void ShowAbout()
    {
        new AboutWindow(_profiles.DataDirectory) { Owner = Application.Current.MainWindow }.ShowDialog();
    }
}