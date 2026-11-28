using System.Windows;
using System.Windows.Threading;
using NetworkScanner.Services;

namespace NetworkScanner;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            AppLog.Write("Fatal unhandled error", args.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            AppLog.Write("Unobserved background task error", args.Exception);
            args.SetObserved();
        };

        var settings = new AppSettingsStore();
        ThemeManager.ApplyTheme(settings.DarkMode);
        base.OnStartup(e);
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        AppLog.Write("Unhandled error", e.Exception);
        e.Handled = true;

        MessageBox.Show(
            $"Something went wrong:\n{e.Exception.Message}\n\n" +
            $"The app will keep running. Details were written to:\n{AppLog.LogPath}",
            "Network Scanner",
            MessageBoxButton.OK,
            MessageBoxImage.Error);
    }
}
