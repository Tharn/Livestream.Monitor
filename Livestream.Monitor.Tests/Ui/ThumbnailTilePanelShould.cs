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
        var panel = new ThumbnailTilePanel { Columns = 6, Rows = 4, Spacing = 6, AspectRatio = 16d / 9d };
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
    public Task RelayoutWhenTheGridSizeChanges() => StaThread.Run(() =>
    {
        var panel = new ThumbnailTilePanel { Columns = 6, Rows = 5, Spacing = 6, AspectRatio = 16d / 9d };
        for (var i = 0; i < 12; i++)
            panel.Children.Add(new Border());
        var size = new Size(1206, 1000);
        panel.Measure(size);
        panel.Arrange(new Rect(size));

        // Switched to 4x3, as the grid size box does: 1206 / 4 rounds down to 301 per cell, so each tile is 295 wide
        // and floor(295 * 9 / 16) = 165 high. The 2 pixels left over center the grid, 1 on each side.
        panel.Columns = 4;
        panel.Rows = 3;
        panel.Measure(size);
        panel.Arrange(new Rect(size));

        var first = (UIElement)panel.Children[0];
        var last = (UIElement)panel.Children[11];
        Assert.Equal(295, first.RenderSize.Width);
        Assert.Equal(165, first.RenderSize.Height);
        Assert.Equal(new Vector(1 + 3, 3), VisualTreeHelper.GetOffset(first));
        Assert.Equal(new Vector(1 + 3 + 3 * 301, 3 + 2 * 171), VisualTreeHelper.GetOffset(last));
        return Task.CompletedTask;
    });

    [Fact]
    public Task CenterTheGridWhenTheWidthDoesNotDivideEvenly() => StaThread.Run(() =>
    {
        var panel = new ThumbnailTilePanel();
        panel.Children.Add(new Border());

        // 1210 / 6 rounds down to 201 per cell, leaving 4 pixels: 2 on each side.
        var size = new Size(1210, 1000);
        panel.Measure(size);
        panel.Arrange(new Rect(size));

        Assert.Equal(2 + 3, VisualTreeHelper.GetOffset(panel.Children[0]).X);
        return Task.CompletedTask;
    });

    [Fact]
    public Task ShrinkTilesSoAllRowsFitTheHeight() => StaThread.Run(() =>
    {
        var panel = new ThumbnailTilePanel { Columns = 6, Rows = 5, Spacing = 6, AspectRatio = 16d / 9d };
        for (var i = 0; i < 30; i++)
            panel.Children.Add(new Border());

        // The width allows 320-pixel cells, but 5 rows in 600 pixels allow only 120 per row: at most 114 high, so
        // floor(114 * 16 / 9) = 202 wide and floor(202 * 9 / 16) = 113 high. Cells are 208 wide, the grid 1248, centered.
        var size = new Size(1920, 600);
        panel.Measure(size);
        panel.Arrange(new Rect(size));

        var first = (UIElement)panel.Children[0];
        var last = (UIElement)panel.Children[29];
        Assert.Equal(202, first.RenderSize.Width);
        Assert.Equal(113, first.RenderSize.Height);
        Assert.Equal(new Vector((1920 - 6 * 208) / 2 + 3, 3), VisualTreeHelper.GetOffset(first));
        Assert.True(VisualTreeHelper.GetOffset(last).Y + last.RenderSize.Height <= 600);
        return Task.CompletedTask;
    });

    [Fact]
    public Task KeepTheTileSizeOnAPartFilledPage() => StaThread.Run(() =>
    {
        var full = new ThumbnailTilePanel();
        var partial = new ThumbnailTilePanel();
        for (var i = 0; i < 30; i++)
            full.Children.Add(new Border());
        partial.Children.Add(new Border());

        var size = new Size(1500, 700);
        foreach (var panel in new[] { full, partial })
        {
            panel.Measure(size);
            panel.Arrange(new Rect(size));
        }

        Assert.Equal(((UIElement)full.Children[0]).RenderSize, ((UIElement)partial.Children[0]).RenderSize);
        return Task.CompletedTask;
    });
}
