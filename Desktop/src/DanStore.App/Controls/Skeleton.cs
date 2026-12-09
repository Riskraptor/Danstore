using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DanStore.App.Services;

namespace DanStore.App.Controls;

/// <summary>
/// A placeholder block shaped like content that is on its way, with a soft
/// highlight sweeping across it (a shimmer). Every block on screen follows
/// one shared clock in window coordinates, so neighbouring blocks read as a
/// single wave. With <see cref="IsAnimated"/> off (Windows "Animation
/// effects" off) it is a still block.
/// </summary>
public sealed class Skeleton : Control
{
    public static readonly StyledProperty<IBrush?> BackgroundProperty =
        Border.BackgroundProperty.AddOwner<Skeleton>();

    /// <summary>The moving highlight: a horizontal gradient, drawn across a band <see cref="BandWidth"/> wide.</summary>
    public static readonly StyledProperty<IBrush?> HighlightProperty =
        AvaloniaProperty.Register<Skeleton, IBrush?>(nameof(Highlight));

    public static readonly StyledProperty<CornerRadius> CornerRadiusProperty =
        Border.CornerRadiusProperty.AddOwner<Skeleton>();

    public static readonly StyledProperty<bool> IsAnimatedProperty =
        AvaloniaProperty.Register<Skeleton, bool>(nameof(IsAnimated), true);

    /// <summary>Width of the highlight band, in pixels.</summary>
    public const double BandWidth = 280;

    static Skeleton()
    {
        AffectsRender<Skeleton>(BackgroundProperty, HighlightProperty, CornerRadiusProperty, IsAnimatedProperty);
    }

    public IBrush? Background
    {
        get => GetValue(BackgroundProperty);
        set => SetValue(BackgroundProperty, value);
    }

    public IBrush? Highlight
    {
        get => GetValue(HighlightProperty);
        set => SetValue(HighlightProperty, value);
    }

    public CornerRadius CornerRadius
    {
        get => GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
    }

    public bool IsAnimated
    {
        get => GetValue(IsAnimatedProperty);
        set => SetValue(IsAnimatedProperty, value);
    }

    /// <summary>Whether this block is moving with the shared clock right now.</summary>
    internal bool IsTicking => Shimmer.Contains(this);

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (IsAnimated) Shimmer.Add(this);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        Shimmer.Remove(this);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsAnimatedProperty)
        {
            if (IsAnimated && this.GetVisualRoot() is not null) Shimmer.Add(this);
            else Shimmer.Remove(this);
        }
    }

    public override void Render(DrawingContext context)
    {
        var size = Bounds.Size;
        if (size.Width <= 0 || size.Height <= 0) return;
        var shape = new RoundedRect(new Rect(size), CornerRadius);
        if (Background is { } background) context.DrawRectangle(background, null, shape);
        // Motion.IsReduced too: blocks in pop-ups don't see the window's reduce-motion class.
        if (!IsAnimated || Motion.IsReduced || Highlight is not { } highlight || TopLevel.GetTopLevel(this) is not { } top) return;

        // Where the band is, in window coordinates, then in ours.
        var sweep = Shimmer.Progress;
        if (sweep is < 0 or > 1) return;
        var origin = this.TranslatePoint(default, top) ?? default;
        var x = -BandWidth + sweep * (top.Bounds.Width + BandWidth) - origin.X;
        if (x >= size.Width || x + BandWidth <= 0) return;
        using (context.PushClip(shape))
        using (context.PushTransform(Matrix.CreateTranslation(x, 0)))
        {
            context.DrawRectangle(highlight, null, new Rect(0, 0, BandWidth, size.Height));
        }
    }

    /// <summary>
    /// The shared clock: while any animated block is on screen it redraws
    /// those blocks every frame; when none is visible it only checks a few
    /// times a second, and it stops altogether when none is attached.
    /// Nothing is allocated per frame.
    /// </summary>
    private static class Shimmer
    {
        private const double PeriodSeconds = 1.7;
        private const double SweepShare = 0.75; // the rest of the period is a pause between waves
        private static readonly HashSet<Skeleton> Live = [];
        private static readonly Action<TimeSpan> OnFrameCallback = OnFrame;
        private static readonly DispatcherTimer Idle = new(TimeSpan.FromMilliseconds(250), DispatcherPriority.Background, (_, _) => Wake());
        private static readonly long PeriodTicks = (long)(PeriodSeconds * Stopwatch.Frequency);
        private static bool _frameRequested;

        /// <summary>0 to 1 across the window during a sweep; above 1 during the pause.</summary>
        public static double Progress => Stopwatch.GetTimestamp() % PeriodTicks / (double)PeriodTicks / SweepShare;

        public static bool Contains(Skeleton s) => Live.Contains(s);

        public static void Add(Skeleton s)
        {
            if (Live.Add(s)) Wake();
        }

        public static void Remove(Skeleton s)
        {
            Live.Remove(s);
            if (Live.Count == 0) Idle.Stop();
        }

        private static void Wake()
        {
            if (_frameRequested) return;
            if (Motion.IsReduced)
            {
                // Still blocks need no frames; look again later in case that changes.
                if (Live.Count > 0) Idle.Start();
                return;
            }
            foreach (var s in Live)
            {
                if (!s.IsEffectivelyVisible || TopLevel.GetTopLevel(s) is not { } top) continue;
                Idle.Stop();
                _frameRequested = true;
                top.RequestAnimationFrame(OnFrameCallback);
                return;
            }
            if (Live.Count > 0) Idle.Start();
            else Idle.Stop();
        }

        private static void OnFrame(TimeSpan _)
        {
            _frameRequested = false;
            TopLevel? next = null;
            foreach (var s in Live)
            {
                if (!s.IsEffectivelyVisible) continue;
                s.InvalidateVisual();
                next ??= TopLevel.GetTopLevel(s);
            }
            if (next is not null && !Motion.IsReduced)
            {
                _frameRequested = true;
                next.RequestAnimationFrame(OnFrameCallback);
            }
            else if (Live.Count > 0)
            {
                Idle.Start();
            }
        }
    }
}
