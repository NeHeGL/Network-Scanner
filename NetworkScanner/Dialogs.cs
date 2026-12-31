using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Layout;
using Avalonia.Media;

namespace NetworkScanner;

/// <summary>Plain message box (Avalonia has none) and access to the main window.</summary>
internal static class Dialogs
{
    public static Window? MainWindow =>
        (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow;

    public static Task Show(string title, string message)
    {
        var ok = new Button
        {
            Content = "OK",
            IsDefault = true,
            IsCancel = true,
            HorizontalAlignment = HorizontalAlignment.Right
        };
        var window = new Window
        {
            Title = title,
            Icon = MainWindow?.Icon,
            SizeToContent = SizeToContent.WidthAndHeight,
            CanResize = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new StackPanel
            {
                Margin = new Thickness(20),
                Spacing = 16,
                MinWidth = 300,
                MaxWidth = 520,
                Children =
                {
                    new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
                    ok
                }
            }
        };
        ok.Click += (_, _) => window.Close();
        window.Opened += (_, _) => ok.Focus();

        if (MainWindow is { IsVisible: true } owner)
            return window.ShowDialog(owner);

        window.Show();
        return Task.CompletedTask;
    }
}
