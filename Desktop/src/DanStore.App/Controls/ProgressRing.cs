using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace DanStore.App.Controls;

/// <summary>
/// A small circular progress indicator: fills as a value grows, or spins
/// when the amount of work isn't known yet. Colours come from styles.
/// </summary>
public sealed class ProgressRing : Panel
{
    public static readonly StyledProperty<double> ValueProperty = AvaloniaProperty.Register<ProgressRing, double>(nameof(Value));
    public static readonly StyledProperty<bool> IsIndeterminateProperty = AvaloniaProperty.Register<ProgressRing, bool>(nameof(IsIndeterminate));
    public static readonly StyledProperty<double> ThicknessProperty = AvaloniaProperty.Register<ProgressRing, double>(nameof(Thickness), 2.5);

    private readonly Ellipse _track = new();
    private readonly Arc _arc = new() { StartAngle = -90, StrokeLineCap = PenLineCap.Round };

    /// <summary>
    /// Screen readers skip the ring: it always sits in a named button or next
    /// to words that say what is happening (and those carry the progress).
    /// </summary>
    protected override Avalonia.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new DecorativeAutomationPeer(this);

    public ProgressRing()
    {
        Children.Add(_track);
        Children.Add(_arc);
        Update();
    }

    public double Value
    {
        get => GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public bool IsIndeterminate
    {
        get => GetValue(IsIndeterminateProperty);
        set => SetValue(IsIndeterminateProperty, value);
    }

    public double Thickness
    {
        get => GetValue(ThicknessProperty);
        set => SetValue(ThicknessProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ValueProperty || change.Property == IsIndeterminateProperty || change.Property == ThicknessProperty) Update();
    }

    // A ring on a page that is away (its view kept for Back) stays styled, and a
    // styled spin would keep turning unseen: it only spins while on screen.
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Update();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        Update();
    }

    /// <summary>Whether the arc is turning right now.</summary>
    internal bool IsSpinning => _arc.Classes.Contains("spin");

    private void Update()
    {
        _track.StrokeThickness = Thickness;
        _arc.StrokeThickness = Thickness;
        _arc.SweepAngle = IsIndeterminate ? 100 : Math.Clamp(Value, 0, 1) * 360;
        _arc.Classes.Set("spin", IsIndeterminate && this.IsAttachedToVisualTree());
        // A sliver of arc reads as "started" rather than "stuck at zero".
        if (!IsIndeterminate && _arc.SweepAngle < 6) _arc.SweepAngle = 6;
    }
}
