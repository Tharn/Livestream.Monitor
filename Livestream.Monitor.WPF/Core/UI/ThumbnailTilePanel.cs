using System;
using System.Windows;
using System.Windows.Controls;

namespace Livestream.Monitor.WPF.Core.UI;

/// <summary>
/// Lays out tiles in a fixed grid of <see cref="Columns"/> by <see cref="Rows"/>. Each tile keeps the given aspect ratio
/// and is surrounded by half of <see cref="Spacing"/> on every side, so neighboring tiles are <see cref="Spacing"/> apart.
/// The tiles are as large as possible while the whole grid fits both the available width and height. The grid is
/// centered horizontally. Its size does not depend on the number of tiles, so a part-filled page keeps the same tiles.
/// </summary>
public sealed class ThumbnailTilePanel : Panel
{
    private const double FallbackCellWidth = 320;

    public static readonly DependencyProperty ColumnsProperty = DependencyProperty.Register(
        nameof(Columns),
        typeof(int),
        typeof(ThumbnailTilePanel),
        new FrameworkPropertyMetadata(6, FrameworkPropertyMetadataOptions.AffectsMeasure),
        value => (int)value >= 1);

    public static readonly DependencyProperty RowsProperty = DependencyProperty.Register(
        nameof(Rows),
        typeof(int),
        typeof(ThumbnailTilePanel),
        new FrameworkPropertyMetadata(5, FrameworkPropertyMetadataOptions.AffectsMeasure),
        value => (int)value >= 1);

    public static readonly DependencyProperty SpacingProperty = DependencyProperty.Register(
        nameof(Spacing),
        typeof(double),
        typeof(ThumbnailTilePanel),
        new FrameworkPropertyMetadata(6d, FrameworkPropertyMetadataOptions.AffectsMeasure),
        value => (double)value >= 0 && !double.IsInfinity((double)value));

    public static readonly DependencyProperty AspectRatioProperty = DependencyProperty.Register(
        nameof(AspectRatio),
        typeof(double),
        typeof(ThumbnailTilePanel),
        new FrameworkPropertyMetadata(16d / 9d, FrameworkPropertyMetadataOptions.AffectsMeasure),
        value => (double)value > 0 && !double.IsInfinity((double)value));

    private double cellWidth;
    private double cellHeight;

    public int Columns
    {
        get => (int)GetValue(ColumnsProperty);
        set => SetValue(ColumnsProperty, value);
    }

    /// <summary>Rows the grid must fit into the available height. Tiles beyond Columns x Rows go below it.</summary>
    public int Rows
    {
        get => (int)GetValue(RowsProperty);
        set => SetValue(RowsProperty, value);
    }

    public double Spacing
    {
        get => (double)GetValue(SpacingProperty);
        set => SetValue(SpacingProperty, value);
    }

    /// <summary>Width divided by height of each tile, excluding spacing.</summary>
    public double AspectRatio
    {
        get => (double)GetValue(AspectRatioProperty);
        set => SetValue(AspectRatioProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var children = InternalChildren;
        var columns = Columns;
        var spacing = Spacing;

        cellWidth = double.IsInfinity(availableSize.Width)
            ? FallbackCellWidth
            : Math.Floor(availableSize.Width / columns);

        if (!double.IsInfinity(availableSize.Height))
        {
            // Widest tile whose row still fits: (tile height + spacing) * Rows <= available height.
            var fittingTileHeight = Math.Floor(availableSize.Height / Rows) - spacing;
            var fittingCellWidth = Math.Floor(fittingTileHeight * AspectRatio) + spacing;
            cellWidth = Math.Min(cellWidth, fittingCellWidth);
        }

        cellWidth = Math.Max(spacing + 1, cellWidth);
        var tileWidth = cellWidth - spacing;
        var tileHeight = Math.Floor(tileWidth / AspectRatio);
        cellHeight = tileHeight + spacing;

        var tileSize = new Size(tileWidth, tileHeight);
        for (var i = 0; i < children.Count; i++)
            children[i].Measure(tileSize);

        var rows = Math.Max(Rows, (children.Count + columns - 1) / columns);
        var width = double.IsInfinity(availableSize.Width) ? columns * cellWidth : availableSize.Width;
        return new Size(width, rows * cellHeight);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var children = InternalChildren;
        var columns = Columns;
        var half = Spacing / 2;

        // Center the grid so the pixels left over by rounding down the cell width are split between both edges.
        var offsetX = Math.Max(0, Math.Floor((finalSize.Width - columns * cellWidth) / 2));

        for (var i = 0; i < children.Count; i++)
        {
            var x = offsetX + i % columns * cellWidth + half;
            var y = i / columns * cellHeight + half;
            children[i].Arrange(new Rect(x, y, cellWidth - Spacing, cellHeight - Spacing));
        }

        return finalSize;
    }
}
