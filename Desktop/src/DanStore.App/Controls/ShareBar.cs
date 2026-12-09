using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Media;

namespace DanStore.App.Controls;

/// <summary>
/// A thin rounded bar filled to <see cref="Value"/> (0 to 1) of its width: a
/// line of the ratings breakdown. A screen reader reads it as its
/// AutomationProperties.Name, so the whole line can be said in words.
/// </summary>
public sealed class ShareBar : Control
{
    public static readonly StyledProperty<double> ValueProperty =
        AvaloniaProperty.Register<ShareBar, double>(nameof(Value));

    public static readonly StyledProperty<IBrush?> FillProperty =
        AvaloniaProperty.Register<ShareBar, IBrush?>(nameof(Fill));

    public static readonly StyledProperty<IBrush?> TrackProperty =
        AvaloniaProperty.Register<ShareBar, IBrush?>(nameof(Track));

    static ShareBar() => AffectsRender<ShareBar>(ValueProperty, FillProperty, TrackProperty);

    public double Value
    {
        get => GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public IBrush? Fill
    {
        get => GetValue(FillProperty);
        set => SetValue(FillProperty, value);
    }

    public IBrush? Track
    {
        get => GetValue(TrackProperty);
        set => SetValue(TrackProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        var size = Bounds.Size;
        if (size.Width <= 0 || size.Height <= 0) return;
        var radius = size.Height / 2;
        if (Track is { } track) context.DrawRectangle(track, null, new RoundedRect(new Rect(size), radius));
        var share = double.IsFinite(Value) ? Math.Clamp(Value, 0, 1) : 0;
        if (share <= 0 || Fill is not { } fill) return;
        // A sliver still shows as a dot: a few ratings aren't none.
        var width = Math.Max(size.Height, size.Width * share);
        context.DrawRectangle(fill, null, new RoundedRect(new Rect(0, 0, width, size.Height), radius));
    }

    // A TextBlock's own peer reads its text and ignores AutomationProperties.Name, so the bar carries the words.
    protected override AutomationPeer OnCreateAutomationPeer() => new ShareBarPeer(this);

    private sealed class ShareBarPeer(ShareBar owner) : ControlAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Text;

        protected override string? GetNameCore() =>
            base.GetNameCore() is { Length: > 0 } name ? name : $"{Math.Round(((ShareBar)Owner).Value * 100):0}%";
    }
}
