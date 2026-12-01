using System.Linq;
using System.Windows;
using System.Windows.Media;
using ControlzEx.Theming;

namespace Livestream.Monitor.WPF.Core.UI;

/// <summary>Replaces the gray backgrounds of the dark themes with black.</summary>
public static class BlackDarkTheme
{
    private static readonly string[] ColorKeys = ["MahApps.Colors.ThemeBackground", "MahApps.Colors.Flyout"];

    private static readonly object[] BrushKeys =
    [
        "MahApps.Brushes.ThemeBackground",
        "MahApps.Brushes.Window.Background",
        "MahApps.Brushes.Control.Background",
        "MahApps.Brushes.Flyout.Background",
        "MahApps.Brushes.Menu.Background",
        "MahApps.Brushes.ContextMenu.Background",
        "MahApps.Brushes.SubMenu.Background",
        "MahApps.Brushes.MenuItem.Background",
        SystemColors.WindowBrushKey,
    ];

    /// <summary>Changes the loaded themes, so call this before a dark theme is first used.</summary>
    public static void Apply()
    {
        var black = new SolidColorBrush(Colors.Black);
        black.Freeze();

        var darkThemes = ThemeManager.Current.Themes.Where(theme => theme.BaseColorScheme == ThemeManager.BaseColorDark);
        foreach (var theme in darkThemes)
        {
            // Entries in the theme's own dictionary take precedence over those in the dictionaries it merges.
            foreach (var key in ColorKeys) theme.Resources[key] = Colors.Black;
            foreach (var key in BrushKeys) theme.Resources[key] = black;
        }
    }
}
