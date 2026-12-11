using Avalonia;
using Avalonia.Controls;

namespace DanStore.App.Controls;

/// <summary>
/// Equal columns read across, like the Microsoft Store's "Additional
/// information": up to <see cref="MaxColumns"/>, fewer when they would be
/// narrower than <see cref="MinColumnWidth"/>. Each row is as tall as its
/// tallest item, not as the tallest item anywhere (as a UniformGrid would),
/// so one long list of languages doesn't leave gaps under every other line.
/// </summary>
public sealed class InfoColumns : Panel
{
    public static readonly StyledProperty<int> MaxColumnsProperty =
        AvaloniaProperty.Register<InfoColumns, int>(nameof(MaxColumns), 3);

    public static readonly StyledProperty<double> MinColumnWidthProperty =
        AvaloniaProperty.Register<InfoColumns, double>(nameof(MinColumnWidth), 200);

    public static readonly StyledProperty<double> ColumnSpacingProperty =
        AvaloniaProperty.Register<InfoColumns, double>(nameof(ColumnSpacing), 32);

    public static readonly StyledProperty<double> RowSpacingProperty =
        AvaloniaProperty.Register<InfoColumns, double>(nameof(RowSpacing), 24);

    static InfoColumns() =>
        AffectsMeasure<InfoColumns>(MaxColumnsProperty, MinColumnWidthProperty, ColumnSpacingProperty, RowSpacingProperty);

    public int MaxColumns
    {
        get => GetValue(MaxColumnsProperty);
        set => SetValue(MaxColumnsProperty, value);
    }

    public double MinColumnWidth
    {
        get => GetValue(MinColumnWidthProperty);
        set => SetValue(MinColumnWidthProperty, value);
    }

    public double ColumnSpacing
    {
        get => GetValue(ColumnSpacingProperty);
        set => SetValue(ColumnSpacingProperty, value);
    }

    public double RowSpacing
    {
        get => GetValue(RowSpacingProperty);
        set => SetValue(RowSpacingProperty, value);
    }

    /// <summary>How many columns fit in <paramref name="width"/>.</summary>
    public int ColumnsFor(double width)
    {
        var most = Math.Max(1, MaxColumns);
        if (double.IsInfinity(width)) return most;
        var fit = (int)Math.Floor((width + ColumnSpacing) / (MinColumnWidth + ColumnSpacing));
        return Math.Clamp(fit, 1, most);
    }

    private double ColumnWidth(double width, int columns) => Math.Max(0, (width - (columns - 1) * ColumnSpacing) / columns);

    /// <summary>The items with something to show: a cell whose content is hidden takes no place.</summary>
    private List<Control> Shown() => Children.Where(c => c.IsVisible && c.DesiredSize.Height > 0).ToList();

    protected override Size MeasureOverride(Size availableSize)
    {
        var columns = ColumnsFor(availableSize.Width);
        var width = double.IsInfinity(availableSize.Width) ? double.PositiveInfinity : ColumnWidth(availableSize.Width, columns);
        foreach (var child in Children) child.Measure(new Size(width, double.PositiveInfinity));
        var items = Shown();
        if (items.Count == 0) return default;

        var widest = items.Max(c => c.DesiredSize.Width);
        var rows = Rows(items, columns).ToList();
        var height = rows.Sum(row => row.Max(c => c.DesiredSize.Height)) + (rows.Count - 1) * RowSpacing;
        var total = double.IsInfinity(width)
            ? Math.Min(columns, items.Count) * widest + (Math.Min(columns, items.Count) - 1) * ColumnSpacing
            : availableSize.Width;
        return new Size(total, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var items = Shown();
        var columns = ColumnsFor(finalSize.Width);
        var width = ColumnWidth(finalSize.Width, columns);
        var y = 0.0;
        foreach (var hidden in Children.Except(items)) hidden.Arrange(default);
        foreach (var row in Rows(items, columns))
        {
            var height = row.Max(c => c.DesiredSize.Height);
            for (var i = 0; i < row.Count; i++)
                row[i].Arrange(new Rect(i * (width + ColumnSpacing), y, width, height));
            y += height + RowSpacing;
        }
        return finalSize;
    }

    private static IEnumerable<List<Control>> Rows(List<Control> items, int columns)
    {
        for (var i = 0; i < items.Count; i += columns) yield return items.GetRange(i, Math.Min(columns, items.Count - i));
    }
}
