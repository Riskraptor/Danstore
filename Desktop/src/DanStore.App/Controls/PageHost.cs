using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DanStore.App.Services;
using DanStore.App.ViewModels;
using NavigationDirection = DanStore.App.ViewModels.NavigationDirection;

namespace DanStore.App.Controls;

/// <summary>
/// The main area: shows the current page, and keeps the views of the pages
/// Back and Forward lead to, so going back finds a page as it was left:
/// scrolled where it was, sections open, pictures loaded, the focus where it
/// was (see <see cref="RememberedFocus"/>). Kept are the page on screen, the
/// last <see cref="KeptBackPages"/> pages Back goes through and the next
/// <see cref="KeptForwardPages"/> Forward goes to. Any other page's view is
/// let go (hidden views keep their styles, so they cost memory); if that page comes
/// back its view is made again, scrolled to where it was left (each view's
/// <c>PageScroller</c> notes that in <see cref="PageViewModel.ScrollOffset"/>
/// when its page is hidden). Views are made from the app's data templates
/// (App.axaml), as a ContentControl would.
/// <para>
/// As in Windows 11, a new page rises a little into place as it fades in, and
/// a page Back returns to fades in quickly. Nothing moves while the window
/// has the reduce-motion class (Windows' animation effects are off: Services/Motion).
/// </para>
/// </summary>
public sealed class PageHost : Control
{
    /// <summary>How many of the pages Back goes through keep their views.</summary>
    public const int DefaultKeptBackPages = 5;

    /// <summary>How many of the pages Forward goes through keep their views: the next ones.</summary>
    public const int KeptForwardPages = 2;

    /// <summary>How far below its place a new page starts.</summary>
    public const double RiseDistance = 24;

    public static readonly TimeSpan ForwardDuration = TimeSpan.FromMilliseconds(250);
    public static readonly TimeSpan BackDuration = TimeSpan.FromMilliseconds(120);

    /// <summary>
    /// The name of the ScrollViewer that scrolls a whole page, in each page's
    /// view. Browse and Search keep their own name for it (Scroller): their
    /// view's content is that scroller, which <see cref="ScrollerOf"/> finds too.
    /// </summary>
    public const string ScrollerName = "PageScroller";

    public static readonly StyledProperty<object?> PageProperty =
        AvaloniaProperty.Register<PageHost, object?>(nameof(Page));

    /// <summary>How <see cref="Page"/> was reached: set before it changes.</summary>
    public static readonly StyledProperty<NavigationDirection> DirectionProperty =
        AvaloniaProperty.Register<PageHost, NavigationDirection>(nameof(Direction), NavigationDirection.Replace);

    /// <summary>The pages Back goes through, the most recent first.</summary>
    public static readonly StyledProperty<IEnumerable<object>?> BackPagesProperty =
        AvaloniaProperty.Register<PageHost, IEnumerable<object>?>(nameof(BackPages));

    /// <summary>The pages Forward goes through, the next first.</summary>
    public static readonly StyledProperty<IEnumerable<object>?> ForwardPagesProperty =
        AvaloniaProperty.Register<PageHost, IEnumerable<object>?>(nameof(ForwardPages));

    /// <summary>A new page: up from <see cref="RiseDistance"/> below, fading in.</summary>
    internal static readonly Animation Rise = new()
    {
        Duration = ForwardDuration,
        Easing = new CubicEaseOut(),
        Children =
        {
            new KeyFrame { Cue = new Cue(0), Setters = { new Setter(OpacityProperty, 0d), new Setter(TranslateTransform.YProperty, RiseDistance) } },
            new KeyFrame { Cue = new Cue(1), Setters = { new Setter(OpacityProperty, 1d), new Setter(TranslateTransform.YProperty, 0d) } },
        },
    };

    /// <summary>The page Back returns to: a quick fade in.</summary>
    internal static readonly Animation Fade = new()
    {
        Duration = BackDuration,
        Children =
        {
            new KeyFrame { Cue = new Cue(0), Setters = { new Setter(OpacityProperty, 0d) } },
            new KeyFrame { Cue = new Cue(1), Setters = { new Setter(OpacityProperty, 1d) } },
        },
    };

    /// <summary>A page and its view; most recently shown last in <see cref="_kept"/>.</summary>
    private sealed class Entry(object page, Control view)
    {
        public object Page { get; } = page;
        public Control View { get; } = view;

        /// <summary>What had the focus on the page when it was hidden, and whether it showed the keyboard's focus ring.</summary>
        public IInputElement? Focus { get; set; }
        public bool FocusVisible { get; set; }
    }

    private readonly List<Entry> _kept = [];
    private Entry? _current;
    private CancellationTokenSource? _transition;
    private ScrollRestore? _restore;

    public object? Page
    {
        get => GetValue(PageProperty);
        set => SetValue(PageProperty, value);
    }

    public NavigationDirection Direction
    {
        get => GetValue(DirectionProperty);
        set => SetValue(DirectionProperty, value);
    }

    public IEnumerable<object>? BackPages
    {
        get => GetValue(BackPagesProperty);
        set => SetValue(BackPagesProperty, value);
    }

    public IEnumerable<object>? ForwardPages
    {
        get => GetValue(ForwardPagesProperty);
        set => SetValue(ForwardPagesProperty, value);
    }

    /// <summary>How many of the pages Back goes through keep their views (<see cref="DefaultKeptBackPages"/>).</summary>
    public int KeptBackPages { get; set; } = DefaultKeptBackPages;

    /// <summary>How many pages have a view kept, the one on screen included.</summary>
    internal int KeptCount => _kept.Count;

    /// <summary>The way the page on screen is coming in, while it is; null once it is in place.</summary>
    public NavigationDirection? Transition { get; private set; }

    /// <summary>Whether pages move as they come in: not while Windows' animation effects are off.</summary>
    public bool Animates => TopLevel.GetTopLevel(this) is not { } top || !top.Classes.Contains(Motion.ReduceMotionClass);

    /// <summary>
    /// What had the focus on <paramref name="page"/> when it was last hidden, if
    /// its view was kept and that is still on it; and whether the keyboard's
    /// focus ring showed, so it can again.
    /// </summary>
    public (IInputElement Element, bool Visible)? RememberedFocus(object? page) =>
        Find(page) is { Focus: Visual element } entry && entry.View.IsVisualAncestorOf(element)
            ? ((IInputElement)element, entry.FocusVisible)
            : null;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == PageProperty) Show(change.NewValue);
    }

    private Entry? Find(object? page)
    {
        if (page is null) return null;
        foreach (var entry in _kept)
        {
            if (ReferenceEquals(entry.Page, page)) return entry;
        }
        return null;
    }

    private void Show(object? page)
    {
        var direction = Direction;
        StopTransition();
        if (_current is { } old)
        {
            if (ReferenceEquals(old.Page, page)) return;
            Hide(old);
        }
        _current = null;
        if (page is not null)
        {
            var entry = Find(page);
            if (entry is null)
            {
                entry = new Entry(page, Build(page));
            }
            else
            {
                _kept.Remove(entry);
            }
            _kept.Add(entry);
            _current = entry;
            // A kept view stays a logical child while it is hidden, keeping its styles: shown again,
            // it has nothing to restyle. A new one gets its styles before it is shown (and their transitions don't play).
            if (!LogicalChildren.Contains(entry.View)) LogicalChildren.Add(entry.View);
            VisualChildren.Add(entry.View);
            if (page is PageViewModel { ScrollOffset: var offset } && offset != default && ScrollerOf(entry.View) is { } scroller)
                _restore = new ScrollRestore(scroller, offset);
            if (direction != NavigationDirection.Replace && Animates) Animate(entry.View, direction);
        }
        Trim();
        InvalidateMeasure();
    }

    /// <summary>Takes a page off screen, noting where it was scrolled to and what had the focus on it.</summary>
    private void Hide(Entry entry)
    {
        var view = entry.View;
        var focused = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement();
        if (focused is Visual visual && view.IsVisualAncestorOf(visual))
        {
            entry.Focus = focused;
            entry.FocusVisible = visual is StyledElement { Classes: var classes } && classes.Contains(":focus-visible");
        }
        else
        {
            entry.Focus = null;
        }

        // Left before it had got back to where it was: where it was still stands.
        var restoring = _restore is { IsActive: true };
        _restore?.Dispose();
        _restore = null;
        if (!restoring && entry.Page is PageViewModel page && ScrollerOf(view) is { } scroller) page.ScrollOffset = scroller.Offset;

        // Off screen only: it stays a logical child, styled, until it is let go (Trim).
        VisualChildren.Remove(view);
    }

    /// <summary>Makes a page's view from the data templates (App.axaml).</summary>
    private Control Build(object page)
    {
        var view = this.FindDataTemplate(page)?.Build(page) ?? new TextBlock { Text = page.ToString() };
        view.DataContext = page;
        return view;
    }

    /// <summary>Lets go of the views of pages that neither Back nor Forward is likely to reach soon.</summary>
    private void Trim()
    {
        var keep = new HashSet<object>(ReferenceEqualityComparer.Instance);
        if (_current is not null) keep.Add(_current.Page);
        if (BackPages is { } back)
        {
            foreach (var page in back.Take(Math.Max(0, KeptBackPages))) keep.Add(page);
        }
        if (ForwardPages is { } forward)
        {
            // The next ones Forward goes to; further on, a page is made again (scrolled as it was left) if it is reached.
            foreach (var page in forward.Take(KeptForwardPages)) keep.Add(page);
        }
        // Without the history to go by: the most recently shown, as many as Back would keep.
        var unknown = BackPages is null && ForwardPages is null;
        var spare = unknown ? Math.Max(0, KeptBackPages) : 0;
        for (var i = _kept.Count - 1; i >= 0; i--)
        {
            var entry = _kept[i];
            if (keep.Contains(entry.Page)) continue;
            if (spare-- > 0) continue;
            _kept.RemoveAt(i);
            // A view that follows its page (AppDetailsView) stops, and the two can go.
            entry.View.DataContext = null;
            LogicalChildren.Remove(entry.View);
        }
    }

    /// <summary>The scroller that scrolls the whole page: the one named <see cref="ScrollerName"/>, or else the view's own content.</summary>
    internal static ScrollViewer? ScrollerOf(Control view) =>
        NameScope.GetNameScope(view)?.Find(ScrollerName) as ScrollViewer ?? (view as ContentControl)?.Content as ScrollViewer;

    // ── Coming in ──────────────────────────────────────────────────────

    private void Animate(Control view, NavigationDirection direction)
    {
        var cts = new CancellationTokenSource();
        _transition = cts;
        Transition = direction;
        if (direction == NavigationDirection.Forward) view.RenderTransform ??= new TranslateTransform();
        _ = Run(direction == NavigationDirection.Forward ? Rise : Fade);

        async Task Run(Animation animation)
        {
            try
            {
                await animation.RunAsync(view, cts.Token);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                Core.Log.Info($"Page transition: {ex.Message}");
            }
            finally
            {
                if (_transition == cts)
                {
                    _transition = null;
                    Transition = null;
                }
                cts.Dispose();
            }
        }
    }

    /// <summary>Another page is coming: the one coming in now is put straight into place.</summary>
    private void StopTransition()
    {
        if (_transition is not { } cts) return;
        _transition = null;
        Transition = null;
        cts.Cancel();
    }

    // ── Layout ─────────────────────────────────────────────────────────

    protected override Size MeasureOverride(Size availableSize)
    {
        if (_current?.View is not { } view) return default;
        view.Measure(availableSize);
        return view.DesiredSize;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        _current?.View.Arrange(new Rect(finalSize));
        return finalSize;
    }

    /// <summary>
    /// Puts a page's scroller back where it was, once the page is long enough to
    /// get there: as it is laid out, and as what loads late (pictures, rows)
    /// makes it longer. Stops when it gets there, when the user scrolls, or
    /// after <see cref="Patience"/>, whether or not anything happens on the page
    /// by then: after that, where the page is counts as where it was left.
    /// </summary>
    private sealed class ScrollRestore : IDisposable
    {
        private static readonly TimeSpan Patience = TimeSpan.FromSeconds(3);
        private readonly ScrollViewer _scroller;
        private readonly Vector _target;
        private readonly DateTime _until = DateTime.UtcNow + Patience;
        private readonly IDisposable _giveUp;
        private bool _trying = true;
        private Vector _set;

        public ScrollRestore(ScrollViewer scroller, Vector target)
        {
            _scroller = scroller;
            _target = target;
            _giveUp = DispatcherTimer.RunOnce(Dispose, Patience);
            scroller.ScrollChanged += OnScrollChanged;
            Apply();
            // Once laid out, when the page's length is known.
            if (IsActive) Dispatcher.UIThread.Post(Apply, DispatcherPriority.Loaded);
        }

        /// <summary>Still trying to get back there: true only within <see cref="Patience"/>, even if the timer is late.</summary>
        public bool IsActive => _trying && DateTime.UtcNow <= _until;

        private void Apply()
        {
            if (!IsActive)
            {
                Dispose();
                return;
            }
            _scroller.Offset = _target;
            _set = _scroller.Offset;
            if (Close(_set, _target)) Dispose();
        }

        private void OnScrollChanged(object? sender, ScrollChangedEventArgs e)
        {
            if (!IsActive) Dispose();
            else if (e.ExtentDelta != default || e.ViewportDelta != default) Apply();
            // Moved, but not by us: the user is scrolling, so leave it to them.
            else if (!Close(_scroller.Offset, _set)) Dispose();
        }

        private static bool Close(Vector a, Vector b) => Math.Abs(a.X - b.X) < 0.5 && Math.Abs(a.Y - b.Y) < 0.5;

        public void Dispose()
        {
            if (!_trying) return;
            _trying = false;
            _giveUp.Dispose();
            _scroller.ScrollChanged -= OnScrollChanged;
        }
    }
}
