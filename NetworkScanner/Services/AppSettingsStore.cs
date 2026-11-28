using System.IO;
using System.Text.Json;

namespace NetworkScanner.Services;

public sealed class AppSettingsStore
{
    private readonly string _filePath;
    private readonly object _lock = new();

    public AppSettingsStore()
    {
        var dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "NetworkScanner");
        Directory.CreateDirectory(dir);
        _filePath = Path.Combine(dir, "app-settings.json");
        Load();
    }

    public bool ScanOnStartup { get; set; } = true;
    public bool MacChangeAlertsEnabled { get; set; } = true;
    public int ResidualListenSeconds { get; set; } = 10;
    public bool DeepQuietScanEnabled { get; set; } = true;
    public bool ShowAllSubnetAddresses { get; set; }
    public bool ShowOfflineKnownDevices { get; set; }
    public string ScanRange { get; set; } = "";
    public bool DarkMode { get; set; }

    public void Save()
    {
        lock (_lock)
        {
            var data = new AppSettingsData
            {
                ScanOnStartup = ScanOnStartup,
                MacChangeAlertsEnabled = MacChangeAlertsEnabled,
                ResidualListenSeconds = ResidualListenSeconds,
                DeepQuietScanEnabled = DeepQuietScanEnabled,
                ShowAllSubnetAddresses = ShowAllSubnetAddresses,
                ShowOfflineKnownDevices = ShowOfflineKnownDevices,
                ScanRange = ScanRange,
                DarkMode = DarkMode
            };
            var json = JsonSerializer.Serialize(data, new JsonSerializerOptions { WriteIndented = true });
            SafeFile.WriteAllTextAtomic(_filePath, json);
        }
    }

    private void Load()
    {
        if (!File.Exists(_filePath))
            return;

        try
        {
            var json = File.ReadAllText(_filePath);
            var loaded = JsonSerializer.Deserialize<AppSettingsData>(json);
            if (loaded is null)
                return;

            ScanOnStartup = loaded.ScanOnStartup;
            MacChangeAlertsEnabled = loaded.MacChangeAlertsEnabled;
            ResidualListenSeconds = Math.Clamp(loaded.ResidualListenSeconds, 5, 30);
            DeepQuietScanEnabled = loaded.DeepQuietScanEnabled;
            ShowAllSubnetAddresses = loaded.ShowAllSubnetAddresses;
            ShowOfflineKnownDevices = loaded.ShowOfflineKnownDevices;
            ScanRange = loaded.ScanRange ?? "";
            DarkMode = loaded.DarkMode;
        }
        catch (Exception ex)
        {
            SafeFile.Quarantine(_filePath, ex, "Your settings file");
        }
    }

    private sealed class AppSettingsData
    {
        public bool ScanOnStartup { get; set; } = true;
        public bool MacChangeAlertsEnabled { get; set; } = true;
        public int ResidualListenSeconds { get; set; } = 10;
        public bool DeepQuietScanEnabled { get; set; } = true;
        public bool ShowAllSubnetAddresses { get; set; }
        public bool ShowOfflineKnownDevices { get; set; }
        public string? ScanRange { get; set; }
        public bool DarkMode { get; set; }
        }
}