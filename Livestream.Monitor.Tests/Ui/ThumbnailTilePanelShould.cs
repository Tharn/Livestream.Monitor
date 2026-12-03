using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Livestream.Monitor.Tests.TestFramework;
using Livestream.Monitor.WPF.Core.UI;
using Xunit;

namespace Livestream.Monitor.Tests.Ui;

public class ThumbnailTilePanelShould
{
    [Fact]
    public Task ArrangeTilesInSixColumnsWithSpacingAndAspectRatio() => StaThread.Run(() =>
    {
        var panel = new ThumbnailTilePanel { Columns = 6, Spacing = 6, AspectRatio = 16d / 9d };
        for (var i = 0; i < 24; i++)
            panel.Children.Add(new Border());

        // 1206 / 6 = 201 per cell, so each tile is 195 wide and floor(195 * 9 / 16) = 109 high.
        const double TileWidth = 195;
        const double TileHeight = 109;
        const double Cell = TileWidth + 6;
        const double Row = TileHeight + 6;
        var size = new Size(1206, 1000);
        panel.Measure(size);
        panel.Arrange(new Rect(size));

        Assert.Equal(4 * Row, panel.DesiredSize.Height);
        AssertTile(0, 3, 3);
        AssertTile(5, 3 + 5 * Cell, 3);
        AssertTile(6, 3, 3 + Row);
        AssertTile(23, 3 + 5 * Cell, 3 + 3 * Row);
        return Task.CompletedTask;

        void AssertTile(int index, double x, double y)
        {
            var tile = (UIElement)panel.Children[index];
            var offset = VisualTreeHelper.GetOffset(tile);
            Assert.Equal(x, offset.X);
            Assert.Equal(y, offset.Y);
            Assert.Equal(TileWidth, tile.RenderSize.Width);
            Assert.Equal(TileHeight, tile.RenderSize.Height);
        }
    });

    [Fact]
    public Task CenterTheGridWhenTheWidthDoesNotDivideEvenly() => StaThread.Run(() =>
    {
        var panel = new ThumbnailTilePanel();
        panel.Children.Add(new Border());

        // 1210 / 6 rounds down to 201 per cell, leaving 4 pixels: 2 on each side.
        var size = new Size(1210, 500);
        panel.Measure(size);
        panel.Arrange(new Rect(size));

        Assert.Equal(2 + 3, VisualTreeHelper.GetOffset(panel.Children[0]).X);
        return Task.CompletedTask;
    });
}
