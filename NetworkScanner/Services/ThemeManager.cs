using System.Windows;

namespace NetworkScanner.Services;

public static class ThemeManager
{
    public static void ApplyTheme(bool darkMode)
    {
        if (Application.Current is null)
            return;

        if (Application.Current.Resources is not ResourceDictionary root)
            return;

        // Classic menu chrome (wedge arrows, checkbox glyphs) — not Fluent minimal style.
        Application.Current.ThemeMode = ThemeMode.None;

        ResourceDictionary? existing = null;
        foreach (var dict in root.MergedDictionaries)
        {
            if (dict.Contains("ThemeKind"))
            {
                existing = dict;
                break;
            }
        }

        if (existing is not null)
            root.MergedDictionaries.Remove(existing);

        var source = new Uri(
            darkMode
                ? "Themes/Dark.xaml"
                : "Themes/Light.xaml",
            UriKind.Relative);
        root.MergedDictionaries.Add(new ResourceDictionary { Source = source });

        foreach (Window window in Application.Current.Windows)
        {
            window.ThemeMode = ThemeMode.None;
            if (window is FrameworkElement fe)
                fe.InvalidateVisual();
        }
    }
}