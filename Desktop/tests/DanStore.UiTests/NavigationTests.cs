using System.Diagnostics;
using Avalonia;
using Avalonia.Animation.Easings;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DanStore.App.Controls;
using DanStore.App.Services;
using DanStore.App.ViewModels;
using DanStore.App.Views;
using DanStore.Core.Settings;
using DanStore.Core.Store;
using Xunit.Abstractions;
using static DanStore.UiTests.AccessibilityTests;
using NavigationDirection = DanStore.App.ViewModels.NavigationDirection;

namespace DanStore.UiTests;

/// <summary>
/// Moving between pages: Back puts you back where you were (the same page,
/// scrolled as you left it, the focus where it was), Forward goes on again,
/// and pages come in as Windows 11's do, holding still when Windows'
/// animations are off. Against a pretend Store, so no network.
/// </summary>
public sealed class NavigationTests(ITestOutputHelper output)
{
    private const string Halo = "sf-product-halo-infinite.json";
    private const string Spotify = "sf-product-spotify.json";
    private const string Minecraft = "sf-product-minecraft.json";
    private const string PaintNet = "sf-product-paintnet.json";

    private static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "Fixtures", name);

    private static AppDetails Listing(string fixture) => StorefrontClient.ParseProduct(File.ReadAllText(Fixture(fixture)))!;

    private static AppCard Seed(AppDetails d) =>
        new(d.ProductId, d.Title, d.Publisher, null, null, null, d.DisplayPrice, d.Price, d.Kind, null, null, false);

    private static AppDetailsViewModel PageFor(Session s, AppDetails details) =>
        new(s.Vm, details.ProductId, Seed(details)) { Details = details };

    private static AppDetailsView? ViewFor(Session s, PageViewModel page) =>
        s.Window.GetVisualDescendants().OfType<AppDetailsView>().FirstOrDefault(v => ReferenceEquals(v.DataContext, page));

    /// <summary>Waits for <paramref name="page"/> to be the one on screen, laid out, and returns its view.</summary>
    private static async Task<AppDetailsView> Shown(Session s, PageViewModel page)
    {
        AppDetailsView? view = null;
        await Until(() => ReferenceEquals(s.Vm.CurrentPage, page) && (view = ViewFor(s, page)) is { Bounds.Width: > 0 });
        await Settle(250);
        return view!;
    }

    private static async Task<(AppDetailsViewModel Page, AppDetailsView View)> OpenPage(Session s, AppDetails details)
    {
        var page = PageFor(s, details);
        s.Vm.NavigateTo(page);
        return (page, await Shown(s, page));
    }

    /// <summary>A window whose own Store is given, to hold some of its answers back.</summary>
    private static Session OpenWith(BrowsingUiTests.FakeStore store, double width = 1280)
    {
        var root = BrowsingUiTests.TempRoot();
        var services = BrowsingUiTests.Services(root, store);
        services.Settings.Theme = ThemeChoice.Light;
        DanStore.App.App.ApplyTheme(ThemeChoice.Light);
        var vm = new MainViewModel(services);
        var window = new MainWindow { DataContext = vm, Width = width, Height = 820 };
        window.Show();
        return new Session(window, vm, services, root);
    }

    private static T Named<T>(Control view, string name) where T : Control =>
        view.GetVisualDescendants().OfType<T>().First(c => c.Name == name);

    private static ScrollViewer ScrollerOf(Control view) => Named<ScrollViewer>(view, "PageScroller");

    private static async Task ScrollTo(Control view, double y)
    {
        var scroller = ScrollerOf(view);
        await Until(() => scroller.Extent.Height - scroller.Viewport.Height >= y);
        scroller.Offset = new Vector(0, y);
        await Settle(150);
        Assert.Equal(y, scroller.Offset.Y, 1);
    }

    private static PageHost HostOf(Session s) => s.Window.GetVisualDescendants().OfType<PageHost>().Single();

    private static async Task AltPress(Session s, Key key)
    {
        var physical = key == Key.Right ? PhysicalKey.ArrowRight : PhysicalKey.ArrowLeft;
        s.Window.KeyPress(key, RawInputModifiers.Alt, physical, null);
        s.Window.KeyRelease(key, RawInputModifiers.Alt, physical, null);
        await Settle(120);
    }

    /// <summary>The mouse's side buttons: XButton1 is Back, XButton2 Forward.</summary>
    private static async Task Click(Session s, MouseButton button)
    {
        var middle = new Point(s.Window.Bounds.Width / 2, s.Window.Bounds.Height / 2);
        s.Window.MouseDown(middle, button);
        s.Window.MouseUp(middle, button);
        await Settle(120);
    }

    private static void Picture(string path)
    {
        using var picture = new WriteableBitmap(new PixelSize(320, 180), new Vector(96, 96));
        picture.Save(path);
    }

    /// <summary>
    /// The listing with its icon and screenshots as files on this PC: no picture
    /// on its page waits on the network, so a slow connection can't change how
    /// (or when) the page settles.
    /// </summary>
    private static AppDetails Offline(Session s, AppDetails listing)
    {
        Directory.CreateDirectory(s.Root);
        var shots = listing.ScreenshotImages.Select((shot, i) => shot with { Url = Path.Combine(s.Root, $"{listing.ProductId}-shot{i}.png") }).ToList();
        var icon = Path.Combine(s.Root, $"{listing.ProductId}-icon.png");
        foreach (var path in shots.Select(shot => shot.Url).Append(icon).Where(p => !File.Exists(p))) Picture(path);
        return listing with { IconUrl = icon, ScreenshotImages = shots, Screenshots = shots.Select(shot => shot.Url).ToList() };
    }

    private static bool IsHeadingOf(object? focused, Control view) =>
        focused is TextBlock text && view.IsVisualAncestorOf(text) && ControlAutomationPeer.CreatePeerForElement(text).GetHeadingLevel() == 1;

    // ── Back and Forward ───────────────────────────────────────────────

    [AvaloniaFact]
    public async Task Back_reuses_the_same_view_and_scroll_position()
    {
        using var s = Open();
        var (first, view) = await OpenPage(s, Listing(Halo));
        await Until(() => first.HasRelated);
        await ScrollTo(view, 1200);
        await OpenPage(s, Listing(Spotify));

        s.Vm.GoBack();
        var back = await Shown(s, first);
        Assert.Same(view, back);
        Assert.Equal(1200, ScrollerOf(back).Offset.Y, 1);
        Assert.Equal(1200, first.ScrollOffset.Y, 1);
    }

    [AvaloniaFact]
    public async Task Forward_after_back_returns_to_the_page()
    {
        using var s = Open();
        var (first, _) = await OpenPage(s, Listing(Halo));
        var (second, secondView) = await OpenPage(s, Listing(Spotify));
        Assert.False(s.Vm.CanGoForward);

        await AltPress(s, Key.Left);
        await Shown(s, first);
        Assert.True(s.Vm.CanGoForward);

        await AltPress(s, Key.Right);
        Assert.Same(secondView, await Shown(s, second));
        Assert.False(s.Vm.CanGoForward);
        Assert.True(s.Vm.CanGoBack);

        // Nothing ahead: Forward does nothing.
        await AltPress(s, Key.Right);
        Assert.Same(second, s.Vm.CurrentPage);
    }

    [AvaloniaFact]
    public async Task Mouse_forward_button_goes_forward()
    {
        using var s = Open();
        var (first, firstView) = await OpenPage(s, Listing(Halo));
        var (second, secondView) = await OpenPage(s, Listing(Spotify));

        await Click(s, MouseButton.XButton1);
        Assert.Same(firstView, await Shown(s, first));
        await Click(s, MouseButton.XButton2);
        Assert.Same(secondView, await Shown(s, second));
        Assert.False(s.Vm.CanGoForward);
    }

    [AvaloniaFact]
    public async Task Opening_a_new_page_clears_forward()
    {
        using var s = Open();
        var (first, _) = await OpenPage(s, Listing(Halo));
        await OpenPage(s, Listing(Spotify));
        s.Vm.GoBack();
        await Shown(s, first);
        Assert.True(s.Vm.CanGoForward);

        var (third, _) = await OpenPage(s, Listing(Minecraft));
        Assert.False(s.Vm.CanGoForward);
        s.Vm.GoForward();
        Assert.Same(third, s.Vm.CurrentPage);
        await AltPress(s, Key.Right);
        Assert.Same(third, s.Vm.CurrentPage);

        // Back goes to the page it was opened from.
        s.Vm.GoBack();
        Assert.Same(first, s.Vm.CurrentPage);
    }

    [AvaloniaFact]
    public async Task Evicted_page_is_rebuilt_with_scroll_restored()
    {
        using var s = Open();
        var halo = Listing(Halo);
        var pages = new List<(AppDetailsViewModel Page, AppDetailsView View, double Y)>();
        for (var i = 0; i < 8; i++)
        {
            var (page, view) = await OpenPage(s, halo);
            var y = 400 + 100 * i;
            await ScrollTo(view, y);
            pages.Add((page, view, y));
        }

        // Back seven times, to the first. The last few pages' views were kept;
        // further back they were let go, and are made again, scrolled as they were left.
        for (var i = 6; i >= 0; i--)
        {
            s.Vm.GoBack();
            var (page, view, y) = pages[i];
            var shown = await Shown(s, page);
            if (7 - i <= PageHost.DefaultKeptBackPages) Assert.Same(view, shown);
            else Assert.NotSame(view, shown);
            await Until(() => Math.Abs(ScrollerOf(shown).Offset.Y - y) < 1, 5);
            // Never blank.
            Assert.True(Named<TextBlock>(shown, "Heading").IsEffectivelyVisible);
            Assert.True(Named<Control>(shown, "Gallery").IsEffectivelyVisible);
        }
    }

    [AvaloniaFact]
    public async Task Forward_keeps_the_next_two_pages_and_makes_the_rest_again_scrolled_as_they_were()
    {
        using var s = Open();
        var halo = Listing(Halo);
        var pages = new List<(AppDetailsViewModel Page, AppDetailsView View, double Y)>();
        for (var i = 0; i < 8; i++)
        {
            var (page, view) = await OpenPage(s, halo);
            var y = 400 + 100 * i;
            await ScrollTo(view, y);
            pages.Add((page, view, y));
        }

        // Back seven times: the first app page, Home behind it, seven pages ahead.
        // (The views Back shows are the ones Forward would find again.)
        var views = pages.Select(p => (Control)p.View).ToArray();
        for (var i = 6; i >= 0; i--)
        {
            s.Vm.GoBack();
            views[i] = await Shown(s, pages[i].Page);
        }
        // At most: the page on screen, five behind it, two ahead.
        var host = HostOf(s);
        Assert.InRange(host.KeptCount, 1, 1 + PageHost.DefaultKeptBackPages + PageHost.KeptForwardPages);

        // Forward again: the next two are as they were left, the rest are made again, scrolled where they were.
        for (var i = 1; i < 8; i++)
        {
            s.Vm.GoForward();
            var (page, _, y) = pages[i];
            var shown = await Shown(s, page);
            if (i <= PageHost.KeptForwardPages) Assert.Same(views[i], shown);
            else Assert.NotSame(views[i], shown);
            await Until(() => Math.Abs(ScrollerOf(shown).Offset.Y - y) < 1, 5);
            Assert.True(Named<TextBlock>(shown, "Heading").IsEffectivelyVisible);
            Assert.InRange(host.KeptCount, 1, 1 + PageHost.DefaultKeptBackPages + PageHost.KeptForwardPages);
        }
    }

    [AvaloniaFact]
    public async Task A_place_a_page_cannot_get_back_to_gives_way_to_where_it_is()
    {
        using var s = Open();
        var (page, view) = await OpenPage(s, Offline(s, Listing(Halo)));
        var scroller = ScrollerOf(view);
        var other = PageFor(s, Offline(s, Listing(Spotify)));
        s.Vm.NavigateTo(other);
        await Shown(s, other);

        // Somewhere further down than the page goes: it gets as near as it can, and nothing changes after.
        page.ScrollOffset = new Vector(0, 1_000_000);
        s.Vm.GoBack();
        await Shown(s, page);
        await Settle(3500);

        // Long after it stopped trying, where the page really is counts.
        s.Vm.NavigateTo(PageFor(s, Offline(s, Listing(Minecraft))));
        Assert.True(scroller.Offset.Y > 0);
        Assert.Equal(scroller.Offset.Y, page.ScrollOffset.Y, 1);
    }

    // ── How pages come in ──────────────────────────────────────────────

    [AvaloniaFact]
    public async Task No_transition_when_motion_is_reduced()
    {
        using var s = Open();
        var host = HostOf(s);
        Assert.True(host.Animates);

        // A new page rises 24 px into place as it fades in, over 250 ms…
        Assert.Equal(TimeSpan.FromMilliseconds(250), PageHost.Rise.Duration);
        Assert.IsType<CubicEaseOut>(PageHost.Rise.Easing);
        Assert.Equal(24, PageHost.RiseDistance);
        var first = PageFor(s, Listing(Halo));
        s.Vm.NavigateTo(first);
        Assert.Equal(NavigationDirection.Forward, host.Transition);
        await Until(() => host.Transition is null);
        var view = ViewFor(s, first)!;
        Assert.Equal(1, view.Opacity);
        Assert.Equal(0, Assert.IsType<TranslateTransform>(view.RenderTransform).Y);

        // …and the page Back returns to just fades in, quickly.
        Assert.Equal(TimeSpan.FromMilliseconds(120), PageHost.Fade.Duration);
        s.Vm.GoBack();
        Assert.Equal(NavigationDirection.Back, host.Transition);
        await Until(() => host.Transition is null);

        // Another move while a page is still coming in puts that one straight into place.
        var second = PageFor(s, Listing(Spotify));
        s.Vm.NavigateTo(second);
        Assert.Equal(NavigationDirection.Forward, host.Transition);
        s.Vm.GoBack();
        Assert.Equal(NavigationDirection.Back, host.Transition);
        await Until(() => host.Transition is null);
        Assert.Equal(1, ViewOf(s).Opacity);

        // With Windows' animation effects off, pages simply appear.
        s.Window.Classes.Add(Motion.ReduceMotionClass);
        Assert.False(host.Animates);
        var third = PageFor(s, Listing(Minecraft));
        s.Vm.NavigateTo(third);
        Assert.Null(host.Transition);
        var thirdView = ViewFor(s, third)!;
        Assert.Equal(1, thirdView.Opacity);
        Assert.Null(thirdView.RenderTransform);
        await Settle(100);
        Assert.Equal(1, thirdView.Opacity);
        s.Vm.GoBack();
        Assert.Null(host.Transition);
        Assert.Equal(1, ViewOf(s).Opacity);
    }

    // ── A kept page holds still while it is away ───────────────────────

    /// <summary>The angle the spinner's arc is turned to now.</summary>
    private static double Angle(Avalonia.Controls.Shapes.Arc arc) => arc.RenderTransform switch
    {
        RotateTransform rotate => rotate.Angle,
        TransformGroup group => group.Children.OfType<RotateTransform>().Select(r => r.Angle).FirstOrDefault(),
        _ => 0,
    };

    [AvaloniaFact]
    public async Task Spinner_on_a_kept_page_stops_while_it_is_away()
    {
        using var s = Open();
        s.Vm.Navigate(NavItem.Updates);
        UpdatesView? view = null;
        await Until(() => (view = s.Window.GetVisualDescendants().OfType<UpdatesView>().FirstOrDefault()) is { Bounds.Width: > 0 });
        s.Services.State.IsCheckingUpdates = true;
        ProgressRing? ring = null;
        await Until(() => (ring = view!.GetVisualDescendants().OfType<ProgressRing>().FirstOrDefault(r => r.IsIndeterminate && r.IsEffectivelyVisible)) is not null);
        var arc = ring!.Children.OfType<Avalonia.Controls.Shapes.Arc>().Single();

        async Task<List<double>> Angles()
        {
            var angles = new List<double>();
            for (var i = 0; i < 6; i++)
            {
                await Settle(60);
                angles.Add(Angle(arc));
            }
            output.WriteLine(string.Join(", ", angles.Select(a => a.ToString("0.0"))));
            return angles;
        }

        // On screen, it turns.
        Assert.True(ring.IsSpinning);
        Assert.True((await Angles()).Distinct().Count() > 1);

        // Away, its view kept for Back (and so still styled), it holds still.
        var other = PageFor(s, Listing(Spotify));
        s.Vm.NavigateTo(other);
        await Shown(s, other);
        Assert.False(arc.IsAttachedToVisualTree());
        Assert.False(ring.IsSpinning);
        Assert.Single((await Angles()).Distinct());

        // Back, the same ring turns again.
        s.Vm.GoBack();
        await Until(() => arc.IsAttachedToVisualTree() && ring.IsSpinning);
        Assert.True((await Angles()).Distinct().Count() > 1);
        s.Services.State.IsCheckingUpdates = false;
    }

    // ── A kept page comes back as it was left ──────────────────────────

    [AvaloniaFact]
    public async Task Kept_app_page_comes_back_looking_as_it_was()
    {
        using var s = Open(width: 900);
        // The artwork is on disk already (from an earlier visit).
        const string hero = "https://example.invalid/halo-hero.jpg";
        Picture(s.Services.Images.CacheFile(hero));
        var (page, view) = await OpenPage(s, Offline(s, Listing(Halo)) with { HeroUrl = hero, BackgroundColor = null });
        var backdrop = Named<Image>(view, "BackdropImage");
        await Until(() => backdrop.Source is not null);

        // One column, scrolled past the header: the compact bar shows.
        var scroller = ScrollerOf(view);
        var panel = Named<Control>(view, "InfoPanel");
        var bar = Named<Control>(view, "CompactBar");
        await ScrollTo(view, 1500);
        await Until(() => page.ShowCompactBar && bar.IsEffectivelyVisible && bar.Classes.Contains("shown"));

        // Away, the artwork is let go…
        await OpenPage(s, Listing(Spotify));
        Assert.Null(backdrop.Source);

        // …and back, the same page is as it was, the artwork made again.
        s.Vm.GoBack();
        Assert.Same(view, await Shown(s, page));
        await Until(() => backdrop.Source is not null);
        Assert.Equal(1500, scroller.Offset.Y, 1);
        Assert.Contains(panel, scroller.GetVisualDescendants());
        Assert.False(page.IsPanelPinned);
        Assert.True(page.ShowCompactBar);
        Assert.True(bar.IsEffectivelyVisible && bar.Classes.Contains("shown"));

        // The window widened while the page was away: back, the panel is pinned at the left.
        await OpenPage(s, Listing(Spotify));
        s.Window.Width = 1400;
        await Settle(200);
        s.Vm.GoBack();
        Assert.Same(view, await Shown(s, page));
        await Until(() => page.IsPanelPinned && !bar.IsEffectivelyVisible);
        Assert.DoesNotContain(panel, scroller.GetVisualDescendants());
        Assert.False(page.ShowCompactBar);
        await Until(() => backdrop.Source is not null);
    }

    // ── Quick Back while the page was still loading ────────────────────

    [AvaloniaFact]
    public async Task Related_row_fills_after_a_quick_back()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var related = File.ReadAllText(Fixture("web-related-whatsapp.json"));
        var store = BrowsingUiTests.ChartsStore();
        store.Routes["/GetRelatedProductsList/"] = async ct =>
        {
            await gate.Task.WaitAsync(ct);
            return related;
        };
        using var s = OpenWith(store);
        var (page, _) = await OpenPage(s, Listing(Halo));
        await Until(() => store.Requests.Any(r => r.Contains("/GetRelatedProductsList/")));
        Assert.False(page.HasRelated);

        // Away and straight back, before the page has heard it was left.
        s.Vm.NavigateTo(PageFor(s, Listing(Spotify)));
        s.Vm.GoBack();
        gate.SetResult();
        await Until(() => page.HasRelated, 10);
    }

    [AvaloniaFact]
    public async Task Page_from_a_link_still_arrives_after_a_quick_back()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var spotify = Listing(Spotify);
        var json = File.ReadAllText(Fixture(Spotify));
        var store = BrowsingUiTests.ChartsStore();
        store.Routes[$"/v9.0/products/{spotify.ProductId}"] = async ct =>
        {
            await gate.Task.WaitAsync(ct);
            return json;
        };
        using var s = OpenWith(store);
        // Opened from a link: nothing is known until the page arrives.
        var page = new AppDetailsViewModel(s.Vm, spotify.ProductId, null);
        s.Vm.NavigateTo(page);
        await Until(() => store.Requests.Any(r => r.Contains($"/v9.0/products/{spotify.ProductId}")));

        s.Vm.NavigateTo(PageFor(s, Listing(Halo)));
        s.Vm.GoBack();
        gate.SetResult();
        await Until(() => page.Details is not null && !page.IsLoading, 10);
        var view = await Shown(s, page);
        Assert.True(Named<TextBlock>(view, "Heading").IsEffectivelyVisible);
        Assert.Null(page.Error);
    }

    // ── Where the focus goes ───────────────────────────────────────────

    [AvaloniaFact]
    public async Task Back_puts_the_focus_back_where_it_was()
    {
        using var s = Open();
        var (first, firstView) = await OpenPage(s, Listing(Halo));
        var report = Named<Button>(firstView, "ReportLink");
        report.Focus(NavigationMethod.Tab);
        await Settle(100);
        Assert.Same(report, Focused(s));

        // A new page: the focus goes to its heading, not left on the old page.
        var (second, secondView) = await OpenPage(s, Listing(Spotify));
        await Until(() => IsHeadingOf(Focused(s), secondView));

        // Back: where it was on the page, and a screen reader still hears which page this is.
        await AltPress(s, Key.Left);
        await Shown(s, first);
        await Until(() => ReferenceEquals(Focused(s), report));
        Assert.Contains(first.Title, s.Vm.PoliteAnnouncement);

        // Forward again: the page's heading.
        await AltPress(s, Key.Right);
        await Shown(s, second);
        await Until(() => IsHeadingOf(Focused(s), secondView));
    }

    [AvaloniaFact]
    public async Task Back_to_a_list_made_again_still_puts_the_focus_in_the_page()
    {
        using var s = Open();
        s.Vm.Navigate(NavItem.Library);
        LibraryView? view = null;
        await Until(() => !s.Vm.Library.IsLoading && (view = s.Window.GetVisualDescendants().OfType<LibraryView>().FirstOrDefault()) is { Bounds.Width: > 0 });
        Button? open = null;
        await Until(() => (open = view!.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.Content is "Open" && b.IsEffectivelyVisible)) is not null);
        Assert.True(open!.Focus(NavigationMethod.Tab));
        await Settle(100);

        var other = PageFor(s, Listing(Spotify));
        s.Vm.NavigateTo(other);
        await Shown(s, other);
        // Back, the Library makes its list again as it comes back, so the button that had the focus can be gone.
        s.Vm.GoBack();
        await Until(() => ReferenceEquals(s.Vm.CurrentPage, s.Vm.Library) && view!.IsAttachedToVisualTree());
        await Settle(600);
        Assert.False(open.IsAttachedToVisualTree());
        await Until(() => Focused(s) is Visual focused && view!.IsVisualAncestorOf(focused), 5);
    }

    [AvaloniaFact]
    public async Task Back_to_a_page_made_again_focuses_its_heading_and_keeps_its_place()
    {
        // One column, so the heading scrolls with the page.
        using var s = Open(width: 900);
        var halo = Listing(Halo);
        var (first, firstView) = await OpenPage(s, halo);
        await Until(() => first.HasRelated);
        Named<Button>(firstView, "ReportLink").Focus(NavigationMethod.Tab);
        await Settle(150);
        var y = ScrollerOf(firstView).Offset.Y;
        Assert.True(y > 500, $"the page only scrolled to {y:0}");
        for (var i = 0; i < PageHost.DefaultKeptBackPages + 1; i++) await OpenPage(s, halo);

        for (var i = 0; i < PageHost.DefaultKeptBackPages + 1; i++) s.Vm.GoBack();
        var view = await Shown(s, first);
        Assert.NotSame(firstView, view);
        // The heading has the focus, without the page jumping back up to it.
        await Until(() => IsHeadingOf(Focused(s), view));
        await Until(() => Math.Abs(ScrollerOf(view).Offset.Y - y) < 1, 5);
        await Settle(200);
        Assert.Equal(y, ScrollerOf(view).Offset.Y, 1);
    }

    // ── Timings and memory: run with DANSTORE_TIMINGS=1 ────────────────

    private static long PrivateBytes()
    {
        for (var i = 0; i < 3; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
        GC.Collect();
        using var process = Process.GetCurrentProcess();
        process.Refresh();
        return process.PrivateMemorySize64;
    }

    /// <summary>Starts a move and pumps the UI thread until <paramref name="shown"/> says the page is laid out.</summary>
    private static double Time(Action go, Func<bool> shown)
    {
        var watch = Stopwatch.StartNew();
        go();
        while (!shown())
        {
            if (watch.Elapsed > TimeSpan.FromSeconds(20)) throw new TimeoutException("The page never showed");
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        }
        return watch.Elapsed.TotalMilliseconds;
    }

    private static bool LaidOut(Control? view) => view is { Bounds.Width: > 0, IsArrangeValid: true, IsMeasureValid: true };

    private static string Summary(List<double> times)
    {
        var sorted = times.Order().ToList();
        return $"median {sorted[sorted.Count / 2]:0.0} ms (min {sorted[0]:0.0}, max {sorted[^1]:0.0}, n={sorted.Count})";
    }

    /// <summary>
    /// How long moving between pages takes headless (to the page laid out), and
    /// what keeping pages' views costs: private bytes after eight app pages,
    /// against Home alone. Off unless DANSTORE_TIMINGS=1; the numbers go to the
    /// test's output (a detailed console logger shows them).
    /// </summary>
    [AvaloniaFact]
    public async Task Timings()
    {
        if (Environment.GetEnvironmentVariable("DANSTORE_TIMINGS") != "1") return;
        using var s = Open();
        await Until(() => s.Window.GetVisualDescendants().OfType<HomeView>().Any(v => v.Bounds.Width > 0) && !s.Vm.Home.IsLoading);
        await Settle(800);
        var listings = new[] { Halo, Spotify, Minecraft, PaintNet }.Select(Listing).ToList();

        // Memory: eight app pages opened one after another.
        var before = PrivateBytes();
        for (var i = 0; i < 8; i++)
        {
            var (page, _) = await OpenPage(s, listings[i % listings.Count]);
            await Until(() => page.HasRelated || !page.IsLoading);
            await Settle(200);
        }
        await Settle(500);
        var after = PrivateBytes();
        output.WriteLine($"Pages kept besides the one showing: {PageHost.DefaultKeptBackPages} back, {PageHost.KeptForwardPages} forward");
        output.WriteLine($"Private bytes: Home {before / 1048576.0:0.0} MB, after 8 app pages {after / 1048576.0:0.0} MB, growth {(after - before) / 1048576.0:0.0} MB");
        // Back seven times, a page at a time, to the first app page: where the most pages lie ahead.
        for (var i = 0; i < 7; i++)
        {
            s.Vm.GoBack();
            await Until(() => LaidOut(ViewFor(s, s.Vm.CurrentPage)));
            await Settle(200);
        }
        await Settle(500);
        var afterBack = PrivateBytes();
        output.WriteLine($"Private bytes after Back x7: {afterBack / 1048576.0:0.0} MB, growth over Home {(afterBack - before) / 1048576.0:0.0} MB");
        while (s.Vm.CanGoBack) s.Vm.GoBack();
        await Settle(500);

        // The work of showing a page, not the time its transition takes to play.
        s.Window.Classes.Add(Motion.ReduceMotionClass);
        var open = new List<double>();
        var backHome = new List<double>();
        var backApp = new List<double>();
        for (var round = 0; round < 7; round++)
        {
            // An app page whose listing is already known, as from a card.
            var a = PageFor(s, listings[round % listings.Count]);
            open.Add(Time(() => s.Vm.NavigateTo(a), () => LaidOut(ViewFor(s, a))));
            await Settle(400);

            // Another, then Back to the first.
            var b = PageFor(s, listings[(round + 1) % listings.Count]);
            s.Vm.NavigateTo(b);
            await Shown(s, b);
            await Settle(400);
            backApp.Add(Time(s.Vm.GoBack, () => LaidOut(ViewFor(s, a))));
            await Settle(400);

            // Back to Home.
            backHome.Add(Time(s.Vm.GoBack, () => LaidOut(s.Window.GetVisualDescendants().OfType<HomeView>().FirstOrDefault())));
            await Settle(400);
        }
        // The first round warms things up.
        output.WriteLine($"Open an app page (listing known): {Summary(open.Skip(1).ToList())}");
        output.WriteLine($"Back to an app page: {Summary(backApp.Skip(1).ToList())}");
        output.WriteLine($"Back to Home: {Summary(backHome.Skip(1).ToList())}");
    }
}
