using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Interactivity;
using NetworkScanner.Services;

namespace NetworkScanner;

public partial class AboutWindow : Window
{
    private readonly string _dataFolder;

    public AboutWindow() : this(AppPaths.DataDirectory)
    {
    }

    public AboutWindow(string dataFolder)
    {
        InitializeComponent();
        _dataFolder = dataFolder;
        VersionText.Text = AppHelpText.VersionText;
        AuthorText.Text = $"{AppHelpText.Author} · 2026";
        DataFolderText.Text = dataFolder;
        Opened += (_, _) => CloseButton.Focus(); // Esc only reaches a window that has focus
    }

    private async void OpenDataFolder_OnClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo(_dataFolder) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AppLog.Write("Could not open data folder", ex);
            await Dialogs.Show("About", $"Could not open the folder:\n{ex.Message}");
        }
    }

    private void Close_OnClick(object? sender, RoutedEventArgs e) => Close();
}
