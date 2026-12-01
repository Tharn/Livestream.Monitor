using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ControlzEx.Theming;
using Livestream.Monitor.Tests.TestFramework;
using Livestream.Monitor.WPF.Core.UI;
using MahApps.Metro.Controls;
using Xunit;

namespace Livestream.Monitor.Tests.Ui;

public class BlackDarkThemeShould
{
    [Theory]
    [InlineData("Dark.Blue", "#FF000000")]
    [InlineData("Dark.Crimson", "#FF000000")]
    [InlineData("Light.Blue", "#FFFFFFFF")]
    public Task BlackenOnlyTheBackgroundsOfDarkThemes(string themeName, string expected) => StaThread.Run(() =>
    {
        // Registers the pack URI scheme and loads the assembly that holds the themes.
        _ = Application.Current;
        _ = typeof(MetroWindow);
        BlackDarkTheme.Apply();

        var element = new ContentControl();
        ThemeManager.Current.ChangeTheme(element, themeName);

        var window = (SolidColorBrush)element.FindResource("MahApps.Brushes.Window.Background");
        var menu = (SolidColorBrush)element.FindResource("MahApps.Brushes.ContextMenu.Background");
        Assert.Equal(expected, window.Color.ToString());
        Assert.Equal(expected, menu.Color.ToString());
        return Task.CompletedTask;
    });
}
