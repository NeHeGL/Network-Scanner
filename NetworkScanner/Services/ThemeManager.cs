using Avalonia;
using Avalonia.Styling;

namespace NetworkScanner.Services;

public static class ThemeManager
{
    public static void ApplyTheme(bool darkMode)
    {
        if (Application.Current is { } app)
            app.RequestedThemeVariant = darkMode ? ThemeVariant.Dark : ThemeVariant.Light;
    }
}
