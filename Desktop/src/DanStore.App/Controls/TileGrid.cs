using Avalonia;
using Avalonia.Controls;

namespace DanStore.App.Controls;

/// <summary>
/// A grid that fits as many columns as the width allows (each at least
/// <see cref="MinItemWidth"/>) and stretches the items to fill each row, so a
/// page of tiles never ends in a ragged gap on the right.
/// </summary>
public sealed class TileGrid : Panel
{
    public static readonly StyledProperty<double> MinItemWidthProperty =
        AvaloniaProperty.Register<TileGrid, double>(nameof(MinItemWidth), 170);

    public static readonly StyledProperty<double> SpacingProperty =
        AvaloniaProperty.Register<TileGrid, double>(nameof(Spacing), 12);

    /// <summary>When set, never uses more columns than this.</summary>
    public static readonly StyledProperty<int> MaxColumnsProperty =
        AvaloniaProperty.Register<TileGrid, int>(nameof(MaxColumns), int.MaxValue);

    static TileGrid() =>
        AffectsMeasure<TileGrid>(MinItemWidthProperty, SpacingProperty, MaxColumnsProperty);

    public double MinItemWidth
    {
        get => GetValue(MinItemWidthProperty);
        set => SetValue(MinItemWidthProperty, value);
    }

    public double Spacing
    {
        get => GetValue(SpacingProperty);
        set => SetValue(SpacingProperty, value);
    }

    public int MaxColumns
    {
        get => GetValue(MaxColumnsProperty);
        set => SetValue(MaxColumnsProperty, value);
    }

    private (int Columns, double ItemWidth) Layout(double width)
    {
        var count = Math.Max(1, Children.Count);
        if (double.IsInfinity(width)) return (count, MinItemWidth);
        // Slots are sized from the width alone, so a short list keeps the same tile
        // size as a full one instead of stretching two tiles across the page.
        var slots = Math.Clamp((int)Math.Floor((width + Spacing) / (MinItemWidth + Spacing)), 1, Math.Max(1, MaxColumns));
        var itemWidth = (width - Spacing * (slots - 1)) / slots;
        return (Math.Min(slots, count), Math.Max(0, itemWidth));
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var (columns, itemWidth) = Layout(availableSize.Width);
        double height = 0, rowHeight = 0;
        var visible = 0;
        foreach (var child in Children)
        {
            if (!child.IsVisible) continue;
            child.Measure(new Size(itemWidth, double.PositiveInfinity));
            rowHeight = Math.Max(rowHeight, child.DesiredSize.Height);
            if (++visible % columns == 0)
            {
                height += rowHeight + Spacing;
                rowHeight = 0;
            }
        }
        if (visible % columns != 0) height += rowHeight;
        else if (visible > 0) height -= Spacing;
        var width = double.IsInfinity(availableSize.Width)
            ? visible * (itemWidth + Spacing) - Spacing
            : availableSize.Width;
        return new Size(Math.Max(0, width), height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var (columns, itemWidth) = Layout(finalSize.Width);
        double y = 0, rowHeight = 0;
        var column = 0;
        var row = new List<Control>(columns);
        foreach (var child in Children)
        {
            if (!child.IsVisible) continue;
            row.Add(child);
            rowHeight = Math.Max(rowHeight, child.DesiredSize.Height);
            if (++column == columns)
            {
                Place(row, y, itemWidth, rowHeight);
                y += rowHeight + Spacing;
                row.Clear();
                rowHeight = 0;
                column = 0;
            }
        }
        if (row.Count > 0) Place(row, y, itemWidth, rowHeight);
        return finalSize;
    }

    private void Place(List<Control> row, double y, double itemWidth, double rowHeight)
    {
        for (var i = 0; i < row.Count; i++)
            row[i].Arrange(new Rect(i * (itemWidth + Spacing), y, itemWidth, rowHeight));
    }
}
