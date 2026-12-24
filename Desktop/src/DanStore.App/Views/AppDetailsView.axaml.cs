using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.Immutable;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DanStore.App.Controls;
using DanStore.App.Services;
using DanStore.App.ViewModels;

namespace DanStore.App.Views;

public partial class AppDetailsView : UserControl
{
    /// <summary>At least this wide, the panel stays at the left while the page scrolls beside it, as in the Microsoft Store.</summary>
    public const double PinnedWidth = 1100;

    /// <summary>Narrower than this, the header's buttons go under the title (see the styles in the .axaml).</summary>
    public const double NarrowWidth = 1000;

    /// <summary>How many lines of the description show before Show more.</summary>
    public const int CollapsedLines = 10;

    /// <summary>The pinned panel's width.</summary>
    public const double PanelWidth = 320;

    /// <summary>Between the pinned panel and the page.</summary>
    private const double Gap = 24;

    /// <summary>Between the window's edges and what's on the page.</summary>
    private const double Edge = 40;

    /// <summary>The page beside a pinned panel; wider windows centre the two together.</summary>
    private const double PinnedContentWidth = 960;

    /// <summary>The page in one column.</summary>
    private const double ColumnWidth = 1240;

    /// <summary>The compact bar's slide, a little longer than its 150 ms, before it is hidden for good.</summary>
    private static readonly TimeSpan BarSlide = TimeSpan.FromMilliseconds(170);

    private AppDetailsViewModel? _vm;
    private bool? _pinned;
    private double _descriptionWidth = -1;
    private bool _barShown;
    private IDisposable? _hideBar;
    private string? _heroUrl;
    private Bitmap? _backdrop;

    public AppDetailsView()
    {
        InitializeComponent();
        SizeChanged += (_, e) => Lay(e.NewSize.Width);
        GalleryScroller.ScrollChanged += (_, _) => UpdateGalleryArrows();
        // A screenshot that's gone for good leaves the row (and the viewer).
        AddHandler(Picture.GoneEvent, (_, e) =>
        {
            if (e.Source is Picture { DataContext: ScreenshotItem item } && DataContext is AppDetailsViewModel vm) vm.ScreenshotGone(item.Url);
        });
        DescriptionText.PropertyChanged += (_, e) =>
        {
            // Where the fold falls changes with the width and the font (and the words: see OnVmChanged).
            // Only a change of width counts, not of height, which folding the text itself makes.
            if (e.Property == BoundsProperty)
            {
                var width = DescriptionText.Bounds.Width;
                if (Math.Abs(width - _descriptionWidth) < 1) return;
                _descriptionWidth = width;
                UpdateDescription();
            }
            else if (e.Property == TextBlock.FontFamilyProperty || e.Property == TextBlock.FontSizeProperty || e.Property == TextBlock.FontWeightProperty)
            {
                UpdateDescription();
            }
        };
        PageScroller.ScrollChanged += (_, _) => UpdateCompactBar();
        // The wheel over a pinned panel with nothing more of its own to show scrolls the page.
        PanelHost.AddHandler(PointerWheelChangedEvent, ScrollPageFromPanel, RoutingStrategies.Bubble);
    }

    private AppDetailsViewModel? Vm => DataContext as AppDetailsViewModel;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_vm is not null) _vm.PropertyChanged -= OnVmChanged;
        _vm = DataContext as AppDetailsViewModel;
        if (_vm is not null)
        {
            _vm.PropertyChanged += OnVmChanged;
            _vm.IsPanelPinned = _pinned == true;
        }
        UpdateDescription();
        ApplyTint();
        ShowBackdrop();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        ShowBackdrop();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        // Off screen: the softened picture is let go, and made again if the page comes back.
        _heroUrl = null;
        BackdropImage.Source = null;
        _backdrop?.Dispose();
        _backdrop = null;
    }

    private void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(AppDetailsViewModel.DescriptionExpanded) or nameof(AppDetailsViewModel.Description):
                UpdateDescription();
                break;
            case nameof(AppDetailsViewModel.HeroTint):
                ApplyTint();
                ShowBackdrop();
                break;
            case nameof(AppDetailsViewModel.HeroUrl):
                ShowBackdrop();
                break;
        }
    }

    // ── Wide and narrow ────────────────────────────────────────────────

    /// <summary>
    /// Wide: the panel at the left, outside the page's scroller, so it stays
    /// put; the page beside it. Narrow: the panel heads a single column.
    /// </summary>
    private void Lay(double width)
    {
        var pinned = width >= PinnedWidth;
        Header.Classes.Set("pinned", pinned);
        Header.Classes.Set("narrow", !pinned && width < NarrowWidth);
        if (pinned != _pinned)
        {
            _pinned = pinned;
            MovePanel(pinned);
        }
        if (pinned)
        {
            var extra = Math.Max(0, (width - (Edge + PanelWidth + Gap + PinnedContentWidth + Edge)) / 2);
            InfoPanel.Margin = new Thickness(Edge + extra, 32, 0, 32);
            PageContent.Margin = new Thickness(Gap, 32, Edge + extra, 48);
            PageContent.MaxWidth = PinnedContentWidth;
        }
        else
        {
            InfoPanel.Margin = default;
            PageContent.Margin = new Thickness(Edge, 32, Edge, 48);
            PageContent.MaxWidth = ColumnWidth;
        }
        if (_vm is { } vm) vm.IsPanelPinned = pinned;
        UpdateCompactBar();
    }

    private void MovePanel(bool pinned)
    {
        // Whatever in the panel has the focus keeps it.
        var focused = InfoPanel.IsKeyboardFocusWithin ? TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() : null;
        if (pinned)
        {
            PageContent.Children.Remove(InfoPanel);
            InfoPanel.Width = PanelWidth;
            PanelHost.Content = InfoPanel;
            PanelHost.IsVisible = true;
        }
        else
        {
            PanelHost.Content = null;
            PanelHost.IsVisible = false;
            InfoPanel.Width = double.NaN;
            if (!PageContent.Children.Contains(InfoPanel)) PageContent.Children.Insert(0, InfoPanel);
        }
        (focused as InputElement)?.Focus();
    }

    private void ScrollPageFromPanel(object? sender, PointerWheelEventArgs e)
    {
        if (e.Handled) return;
        var bottom = Math.Max(0, PageScroller.Extent.Height - PageScroller.Viewport.Height);
        PageScroller.Offset = new Vector(PageScroller.Offset.X, Math.Clamp(PageScroller.Offset.Y - e.Delta.Y * 50, 0, bottom));
        e.Handled = true;
    }

    /// <summary>How wide the page's own vertical scroll bar is; 0 without one.</summary>
    private double PageScrollBarWidth() =>
        PageScroller.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.ScrollBar>()
            .FirstOrDefault(b => b.Orientation == Avalonia.Layout.Orientation.Vertical && ReferenceEquals(b.TemplatedParent, PageScroller))
            is { IsVisible: true } bar ? bar.Bounds.Width : 0;

    /// <summary>The compact bar shows once a single column has scrolled past the panel, and goes when it comes back.</summary>
    private void UpdateCompactBar()
    {
        var show = _pinned == false && InfoPanel.TranslatePoint(new Point(0, InfoPanel.Bounds.Height), PageScroller) is { Y: <= 0 };
        if (_vm is { } vm) vm.ShowCompactBar = show;
        if (show == _barShown) return;
        _barShown = show;
        _hideBar?.Dispose();
        _hideBar = null;
        if (show)
        {
            // The page's scroll bar sits over the page's right edge: the bar stops short of it.
            CompactBar.Margin = new Thickness(0, 0, PageScrollBarWidth(), 0);
            CompactBar.IsVisible = true;
            // A moment later, so it slides down from above rather than appearing in place.
            if (Motion.IsReduced) CompactBar.Classes.Set("shown", true);
            else Dispatcher.UIThread.Post(() => CompactBar.Classes.Set("shown", _barShown), DispatcherPriority.Render);
        }
        else
        {
            CompactBar.Classes.Set("shown", false);
            if (Motion.IsReduced) CompactBar.IsVisible = false;
            else _hideBar = DispatcherTimer.RunOnce(() => CompactBar.IsVisible = _barShown, BarSlide);
        }
    }

    // ── The app's colour, or its artwork ───────────────────────────────

    /// <summary>
    /// A listing with a colour of its own tints the panel; its text takes
    /// whichever theme reads on the colour, with any line that would still be
    /// faint made darker or lighter (HeroBackdrop.PaletteFor).
    /// </summary>
    private void ApplyTint()
    {
        foreach (var key in HeroBackdrop.TintedKeys) PanelTheme.Resources.Remove(key);
        if (_vm?.HeroTint is not ISolidColorBrush tint)
        {
            PanelTheme.ClearValue(ThemeVariantScope.RequestedThemeVariantProperty);
            InfoPanel.ClearValue(Border.BackgroundProperty);
            return;
        }
        var palette = HeroBackdrop.PaletteFor(tint.Color, HeroBackdrop.ColorOf);
        PanelTheme.RequestedThemeVariant = palette.Variant;
        foreach (var (key, color) in palette.Colors) PanelTheme.Resources[key] = new ImmutableSolidColorBrush(color);
        InfoPanel.Background = tint;
    }

    /// <summary>The artwork behind the top of the page, blurred once, away from the UI thread.</summary>
    private async void ShowBackdrop()
    {
        var url = _vm is { UsesTint: false } vm && this.IsAttachedToVisualTree() ? vm.HeroUrl : null;
        if (url == _heroUrl) return;
        _heroUrl = url;
        BackdropImage.Opacity = 0;
        BackdropImage.Source = null;
        // Ours alone (the picture it came from belongs to the image cache).
        _backdrop?.Dispose();
        _backdrop = null;
        if (url is null) return;
        try
        {
            if (await AppServices.Current.Images.LoadAsync(url, 480) is not { } picture || url != _heroUrl) return;
            var blurred = await Task.Run(() => HeroBackdrop.Render(picture));
            if (blurred is null) return;
            if (url != _heroUrl)
            {
                blurred.Dispose();
                return;
            }
            _backdrop = blurred;
            BackdropImage.Source = blurred;
            BackdropImage.Opacity = 0.5;
        }
        catch (Exception ex)
        {
            Core.Log.Info($"No backdrop from {url}: {Core.Log.Causes(ex)}");
        }
    }

    // ── The description ────────────────────────────────────────────────

    /// <summary>
    /// The description as shown: all of it, or folded, the words that fit in
    /// <see cref="CollapsedLines"/> lines followed by "…". Show more (or less)
    /// appears only when there is more to show.
    /// </summary>
    private void UpdateDescription()
    {
        var expanded = _vm?.DescriptionExpanded == true;
        DescriptionText.MaxLines = expanded ? 0 : CollapsedLines;
        var full = _vm?.Description?.TrimEnd() ?? "";
        var more = TextFold.LineCount(DescriptionText, full) > CollapsedLines;
        ShowMore.IsVisible = more;
        // Folded by hand: a fold that ends a paragraph would otherwise look like the whole description.
        var shown = more && !expanded ? TextFold.Fold(DescriptionText, full, CollapsedLines) : full;
        if (DescriptionText.Text != shown) DescriptionText.Text = shown;
    }

    /// <summary>
    /// How many lines <paramref name="text"/> takes in full at its current
    /// width, however many it is allowed to show; 0 before it has a width.
    /// </summary>
    internal static int FullLineCount(TextBlock text) => TextFold.LineCount(text, text.Text);

    // ── The "…" menu and the rows ──────────────────────────────────────

    private async void DownloadFiles(object? sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm) return;
        var folder = await Pickers.FolderAsync($"Save {vm.DisplayTitle}'s files to");
        if (folder is not null) vm.DownloadTo(folder);
    }

    /// <summary>
    /// The row's arrows show only when there's more than fits, and each is faint at its end,
    /// as on the website.
    /// </summary>
    private void UpdateGalleryArrows()
    {
        var hidden = GalleryScroller.Extent.Width - GalleryScroller.Viewport.Width;
        GalleryBack.IsVisible = GalleryForward.IsVisible = hidden > 0.5;
        GalleryBack.IsEnabled = GalleryScroller.Offset.X > 0.5;
        GalleryForward.IsEnabled = GalleryScroller.Offset.X < hidden - 0.5;
    }

    private void ScrollBack(object? sender, RoutedEventArgs e) => HomeView.ScrollRow(sender, -1);
    private void ScrollForward(object? sender, RoutedEventArgs e) => HomeView.ScrollRow(sender, 1);
}
