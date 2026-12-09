using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Media;

namespace DanStore.App.Controls;

/// <summary>
/// Five stars, <see cref="Value"/> of them filled: a review's rating. Read by
/// screen readers as "Rated 4 out of 5" (or its AutomationProperties.Name).
/// </summary>
public sealed class StarRating : Control
{
    public static readonly StyledProperty<int> ValueProperty =
        AvaloniaProperty.Register<StarRating, int>(nameof(Value));

    public static readonly StyledProperty<double> StarSizeProperty =
        AvaloniaProperty.Register<StarRating, double>(nameof(StarSize), 12);

    public static readonly StyledProperty<IBrush?> FillProperty =
        AvaloniaProperty.Register<StarRating, IBrush?>(nameof(Fill));

    public static readonly StyledProperty<IBrush?> EmptyFillProperty =
        AvaloniaProperty.Register<StarRating, IBrush?>(nameof(EmptyFill));

    private const int Stars = 5;
    private const double Gap = 2;

    static StarRating()
    {
        AffectsRender<StarRating>(ValueProperty, FillProperty, EmptyFillProperty);
        AffectsMeasure<StarRating>(StarSizeProperty);
    }

    public int Value
    {
        get => GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public double StarSize
    {
        get => GetValue(StarSizeProperty);
        set => SetValue(StarSizeProperty, value);
    }

    public IBrush? Fill
    {
        get => GetValue(FillProperty);
        set => SetValue(FillProperty, value);
    }

    public IBrush? EmptyFill
    {
        get => GetValue(EmptyFillProperty);
        set => SetValue(EmptyFillProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize) => new(Stars * StarSize + (Stars - 1) * Gap, StarSize);

    public override void Render(DrawingContext context)
    {
        // The same star as everywhere else in DanStore.
        if (!this.TryFindResource("Icon.StarFilledSmall", out var resource) || resource is not Geometry star) return;
        var box = star.Bounds;
        if (box.Width <= 0 || box.Height <= 0) return;
        var scale = StarSize / Math.Max(box.Width, box.Height);
        var top = (StarSize - box.Height * scale) / 2;
        for (var i = 0; i < Stars; i++)
        {
            if ((i < Value ? Fill : EmptyFill) is not { } brush) continue;
            var left = i * (StarSize + Gap) + (StarSize - box.Width * scale) / 2;
            using (context.PushTransform(Matrix.CreateTranslation(-box.X, -box.Y) * Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(left, top)))
                context.DrawGeometry(brush, null, star);
        }
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new StarRatingPeer(this);

    private sealed class StarRatingPeer(StarRating owner) : ControlAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Text;

        protected override string? GetNameCore() =>
            base.GetNameCore() is { Length: > 0 } name ? name : $"Rated {((StarRating)Owner).Value} out of 5";
    }
}
