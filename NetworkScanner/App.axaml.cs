using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using NetworkScanner.Services;

namespace NetworkScanner;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        Dispatcher.UIThread.UnhandledException += OnUnhandledException;

        ThemeManager.ApplyTheme(new AppSettingsStore().DarkMode);

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.MainWindow = new MainWindow();

        base.OnFrameworkInitializationCompleted();
    }

    private void OnUnhandledException(object? sender, DispatcherUnhandledExceptionEventArgs e)
    {
        AppLog.Write("Unhandled error", e.Exception);
        e.Handled = true;

        Dialogs.Show(
            "Network Scanner",
            $"Something went wrong:\n{e.Exception.Message}\n\n" +
            $"The app will keep running. Details were written to:\n{AppLog.LogPath}");
    }
}
