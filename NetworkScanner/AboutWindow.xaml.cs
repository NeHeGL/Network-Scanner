using System.Diagnostics;
using System.Windows;
using NetworkScanner.Services;

namespace NetworkScanner;

public partial class AboutWindow : Window
{
    private readonly string _dataFolder;

    public AboutWindow(string dataFolder)
    {
        InitializeComponent();
        _dataFolder = dataFolder;
        VersionText.Text = AppHelpText.VersionText;
        AuthorText.Text = $"{AppHelpText.Author} · 2026";
        DataFolderText.Text = dataFolder;
    }

    private void OpenDataFolder_OnClick(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{_dataFolder}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AppLog.Write("Could not open data folder", ex);
            MessageBox.Show(this, $"Could not open the folder:\n{ex.Message}", "About", MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    private void Close_OnClick(object sender, RoutedEventArgs e) => Close();
}
