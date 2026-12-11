using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using DanStore.App.Controls;
using DanStore.App.Platform;
using DanStore.App.Services;
using DanStore.App.ViewModels;
using DanStore.App.Views;
using DanStore.Core.Settings;
using DanStore.Core.Store;
using static DanStore.UiTests.AccessibilityTests;

namespace DanStore.UiTests;

/// <summary>
/// The app page's trailers and screenshots, and the picture viewer: trailers
/// open DanStore's own player page, the viewer keeps the keyboard, says when a
/// picture is on its way or can't be had, decodes only what it shows and lets
/// it go, and the row is one Tab stop. Local pictures and a pretend picture
/// server, so no network; links are caught rather than opened.
/// </summary>
public sealed class MediaPreviewTests
{
    private const string Halo = "sf-product-halo-infinite.json";

    private static AppDetails Listing(string fixture) =>
        StorefrontClient.ParseProduct(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", fixture)))!;

    /// <summary>Every link the app would open, caught instead of opened.</summary>
    private static List<string> CatchLinks(Session s)
    {
        var opened = new List<string>();
        ((SimulatedPlatform)s.Services.Platform).Opening = opened.Add;
        return opened;
    }

    private static AppCard Seed(AppDetails d) =>
        new(d.ProductId, d.Title, d.Publisher, null, null, null, d.DisplayPrice, d.Price, d.Kind, null, null, false);

    internal static async Task<(AppDetailsViewModel Page, AppDetailsView View)> OpenPage(Session s, AppDetails details)
    {
        var page = new AppDetailsViewModel(s.Vm, details.ProductId, Seed(details)) { Details = details };
        s.Vm.NavigateTo(page);
        AppDetailsView? view = null;
        await Until(() => (view = s.Window.GetVisualDescendants().OfType<AppDetailsView>().FirstOrDefault(v => ReferenceEquals(v.DataContext, page))) is { Bounds.Width: > 0 });
        await Settle(300);
        return (page, view!);
    }

    /// <summary>A plain picture of one colour, <paramref name="w"/> by <paramref name="h"/>, saved as a PNG.</summary>
    internal static string MakePng(string root, string name, int w, int h)
    {
        Directory.CreateDirectory(root);
        var path = Path.Combine(root, name + ".png");
        if (File.Exists(path)) return path;
        using var bmp = new WriteableBitmap(new PixelSize(w, h), new Vector(96, 96), Avalonia.Platform.PixelFormat.Bgra8888, Avalonia.Platform.AlphaFormat.Premul);
        using (var fb = bmp.Lock())
        {
            var colour = unchecked((int)(0xFF000000u | (uint)(name.GetHashCode() & 0x00FFFFFF)));
            var row = Enumerable.Repeat(colour, w).ToArray();
            for (var y = 0; y < h; y++) System.Runtime.InteropServices.Marshal.Copy(row, 0, fb.Address + y * fb.RowBytes, w);
        }
        bmp.Save(path);
        return path;
    }

    /// <summary>A listing whose screenshots are local pictures of the given shapes.</summary>
    internal static AppDetails LocalListing(Session s, string id, params (int W, int H)[] shapes)
    {
        var images = shapes.Select((sh, i) => new StoreImage("screenshot", MakePng(s.Root, $"{id}-{i}-{sh.W}x{sh.H}", sh.W, sh.H), sh.W, sh.H)).ToList();
        return new AppDetails
        {
            ProductId = id, Title = "Contoso Paint", Publisher = "Contoso", DisplayPrice = "Free", Price = 0,
            ScreenshotImages = images, Screenshots = images.Select(i => i.Url).ToList(), Description = "An app.",
        };
    }

    internal static List<Button> TrailerButtons(Control view) =>
        view.GetVisualDescendants().OfType<Button>().Where(b => NameOf(b)?.StartsWith("Play the trailer", StringComparison.Ordinal) == true).ToList();

    internal static List<Button> ShotButtons(Control view) =>
        view.GetVisualDescendants().OfType<Button>().Where(b => NameOf(b)?.StartsWith("Screenshot ", StringComparison.Ordinal) == true).ToList();

    private static Panel Layer(Session s) => s.Window.FindControl<Panel>("LightboxLayer")!;

    private static bool InViewer(Session s) => Focused(s) is Visual v && Layer(s).IsVisualAncestorOf(v);

    // ── Trailers ────────────────────────────────────────────────────────

    [AvaloniaFact]
    public async Task A_trailer_opens_DanStores_player_page()
    {
        using var s = Open();
        var opened = CatchLinks(s);
        var (page, view) = await OpenPage(s, Listing(Halo));
        var trailers = TrailerButtons(view);
        Assert.Equal(2, trailers.Count);

        // The second trailer: its page on DanStore's site, by the product and the trailer's number.
        trailers[1].Focus();
        await Press(s, Key.Enter);
        var url = Assert.Single(opened);
        Assert.Equal("https://danstore.kavangi.co.ke/watch/9PP5G1F0C2B6/2", url);
        Assert.DoesNotContain(".m3u8", url, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(".mpd", url, StringComparison.OrdinalIgnoreCase);

        trailers[0].Focus();
        await Press(s, Key.Enter);
        Assert.Equal("https://danstore.kavangi.co.ke/watch/9PP5G1F0C2B6/1", opened[^1]);

        // Its tooltip: the title in full, then where it plays.
        Assert.Equal("Operation Infinite\nPlays in your browser", ToolTip.GetTip(trailers[1]));
    }

    /// <summary>The Store's trailer "title" is often a description of the picture, much too long for a card.</summary>
    internal const string LongTitle = "Tai chainsawing a locust with other gears in the background while the sun sets over a ruined city";

    internal static AppDetails WithTrailers(Session s, string id, params string[] titles) => LocalListing(s, id, (1920, 1080)) with
    {
        Trailers = titles.Select((t, i) => new Trailer(t, $"https://cdn.trailers.xboxservices.com/videos/{i}/manifest.mpd",
            MakePng(s.Root, $"{id}-trailer{i}", 1920, 1080), 1920, 1080)).ToList(),
    };

    [AvaloniaFact]
    public async Task A_long_trailer_title_shows_in_full_in_the_tooltip()
    {
        using var s = Open();
        var (_, view) = await OpenPage(s, WithTrailers(s, "9NLONGTITLE1", LongTitle, "Launch trailer"));
        var trailers = TrailerButtons(view);
        Assert.Equal(2, trailers.Count);
        string[] Texts(Button b) => b.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text ?? "").ToArray();

        // A long one: the card says which trailer it is, and the tooltip has it all.
        Assert.Equal(["Trailer 1"], Texts(trailers[0]));
        Assert.Equal($"{LongTitle}\nPlays in your browser", ToolTip.GetTip(trailers[0]));
        // A screen reader still hears it all.
        Assert.Equal($"Play the trailer \"{LongTitle}\" in your browser", NameOf(trailers[0]));

        // A short one keeps its own title.
        Assert.Equal(["Launch trailer"], Texts(trailers[1]));
        Assert.Equal("Launch trailer\nPlays in your browser", ToolTip.GetTip(trailers[1]));
    }

    // ── The picture viewer and the keyboard ─────────────────────────────

    private static Button ViewerButton(Session s, string name) =>
        Layer(s).GetVisualDescendants().OfType<Button>().First(b => NameOf(b) == name);

    private static async Task<List<string>> OpenViewer(Session s, int count, int index = 0)
    {
        var files = Enumerable.Range(0, count).Select(i => MakePng(s.Root, $"viewer-{i}", 640, 360)).ToList();
        s.Vm.ShowScreenshots(files, index);
        await Until(() => Focused(s) == s.Window.FindControl<Button>("LightboxClose"));
        return files;
    }

    [AvaloniaFact]
    public async Task The_viewer_keeps_the_focus_and_the_arrow_keys_at_the_last_picture()
    {
        using var s = Open();
        await OpenViewer(s, 3);

        // Next, twice, to the last picture: the focus stays in the viewer.
        ViewerButton(s, "Next picture").Focus(NavigationMethod.Tab);
        await Press(s, Key.Enter);
        await Press(s, Key.Enter);
        Assert.Equal(2, s.Vm.Lightbox!.Index);
        Assert.True(InViewer(s), $"the focus went to {Focused(s)}");
        // The arrow keys still move between pictures, and Tab stays in the viewer.
        await Press(s, Key.Left);
        Assert.Equal(1, s.Vm.Lightbox!.Index);
        for (var i = 0; i < 6; i++)
        {
            await Press(s, Key.Tab);
            Assert.True(InViewer(s), $"Tab left the viewer for {Focused(s)}");
        }

        // The same at the first picture, with Previous.
        ViewerButton(s, "Previous picture").Focus(NavigationMethod.Tab);
        await Press(s, Key.Enter);
        Assert.Equal(0, s.Vm.Lightbox!.Index);
        Assert.True(InViewer(s), $"the focus went to {Focused(s)}");
        await Press(s, Key.Right);
        Assert.Equal(1, s.Vm.Lightbox!.Index);

        // Home and End go to the ends.
        await Press(s, Key.End);
        Assert.Equal(2, s.Vm.Lightbox!.Index);
        await Press(s, Key.Home);
        Assert.Equal(0, s.Vm.Lightbox!.Index);

        // Even with the focus lost, the keys still work the viewer, and Tab comes back into it.
        s.Window.FocusManager!.ClearFocus();
        await Press(s, Key.Right);
        Assert.Equal(1, s.Vm.Lightbox!.Index);
        await Press(s, Key.Tab);
        Assert.True(InViewer(s), $"Tab went to {Focused(s)}");
    }

    private static async Task Shortcut(Session s, Key key, PhysicalKey physical)
    {
        s.Window.KeyPress(key, RawInputModifiers.Control, physical, null);
        s.Window.KeyRelease(key, RawInputModifiers.Control, physical, null);
        await Settle(150);
    }

    [AvaloniaFact]
    public async Task A_shortcut_closes_the_picture_viewer_first()
    {
        using var s = Open();
        var (page, _) = await OpenPage(s, LocalListing(s, "9NSHORTCUT01", (1920, 1080), (1920, 1080)));

        // Ctrl+2: the Apps page, with the viewer gone rather than left over it.
        s.Vm.ShowScreenshots(page.Screenshots, 0);
        await Until(() => Focused(s) == s.Window.FindControl<Button>("LightboxClose"));
        await Shortcut(s, Key.D2, PhysicalKey.Digit2);
        Assert.Null(s.Vm.Lightbox);
        Assert.Same(s.Vm.Apps, s.Vm.CurrentPage);
        Assert.False(Layer(s).IsVisible);

        // Ctrl+F: the search box, which the viewer would have covered.
        s.Vm.ShowScreenshots(page.Screenshots, 1);
        await Until(() => Focused(s) == s.Window.FindControl<Button>("LightboxClose"));
        await Shortcut(s, Key.F, PhysicalKey.F);
        Assert.Null(s.Vm.Lightbox);
        await Settle(200);
        Assert.Same(s.Window.FindControl<TextBox>("SearchBox"), Focused(s));

        // A link from outside (a second launch, a danstore:// link) opens its page without the viewer over it.
        s.Vm.ShowScreenshots(page.Screenshots, 0);
        s.Vm.HandleActivation(["danstore://library"]);
        Assert.Null(s.Vm.Lightbox);
        Assert.Same(s.Vm.Library, s.Vm.CurrentPage);
    }

    private static Image ViewerPicture(Session s) => s.Window.FindControl<Image>("LightboxPicture")!;

    private static async Task Click(Session s, Point point, MouseButton button = MouseButton.Left)
    {
        s.Window.MouseMove(point);
        s.Window.MouseDown(point, button);
        s.Window.MouseUp(point, button);
        await Settle(150);
    }

    private static Point CentreOf(Session s, Control control) =>
        control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), s.Window)!.Value;

    [AvaloniaFact]
    public async Task A_press_beside_the_picture_closes_the_viewer_but_not_one_on_the_picture_or_its_buttons()
    {
        using var s = Open();
        await OpenViewer(s, 3, 1);
        await Until(() => ViewerPicture(s).Source is not null && ViewerPicture(s).Bounds.Width > 0);

        // On the picture, and on its buttons: it stays open.
        await Click(s, CentreOf(s, ViewerPicture(s)));
        Assert.NotNull(s.Vm.Lightbox);
        await Click(s, CentreOf(s, ViewerButton(s, "Next picture")));
        Assert.Equal(2, s.Vm.Lightbox!.Index);

        // On the dark backdrop beside it: closed.
        await Click(s, new Point(6, s.Window.Bounds.Height / 2));
        Assert.Null(s.Vm.Lightbox);

        // The mouse's Back button and Escape still close it.
        await OpenViewer(s, 3);
        await Click(s, CentreOf(s, ViewerPicture(s)), MouseButton.XButton1);
        Assert.Null(s.Vm.Lightbox);
        await OpenViewer(s, 3);
        await Press(s, Key.Escape);
        Assert.Null(s.Vm.Lightbox);
    }

    [AvaloniaFact]
    public async Task A_press_on_a_faint_arrow_leaves_the_viewer_open()
    {
        using var s = Open();
        await OpenViewer(s, 3);
        await Until(() => ViewerPicture(s).Source is not null && ViewerPicture(s).Bounds.Width > 0);

        // Next pressed quickly through them all, and once too many: it stays open, at the last.
        for (var i = 0; i < 4; i++) await Click(s, CentreOf(s, ViewerButton(s, "Next picture")));
        Assert.NotNull(s.Vm.Lightbox);
        Assert.Equal(2, s.Vm.Lightbox!.Index);
        var next = ViewerButton(s, "Next picture");
        Assert.False(next.IsEffectivelyEnabled);
        await Click(s, CentreOf(s, next));
        Assert.NotNull(s.Vm.Lightbox);
        Assert.Equal(2, s.Vm.Lightbox!.Index);

        // The same with Previous at the first.
        s.Vm.Lightbox.First();
        var previous = ViewerButton(s, "Previous picture");
        Assert.False(previous.IsEffectivelyEnabled);
        await Click(s, CentreOf(s, previous));
        Assert.NotNull(s.Vm.Lightbox);
        Assert.Equal(0, s.Vm.Lightbox!.Index);

        // One picture: both arrows faint, and a press on either leaves it open.
        await OpenViewer(s, 1);
        foreach (var name in new[] { "Previous picture", "Next picture" })
        {
            var arrow = ViewerButton(s, name);
            Assert.False(arrow.IsEffectivelyEnabled, $"{name} should be faint, and skipped by the keyboard");
            await Click(s, CentreOf(s, arrow));
            Assert.True(s.Vm.Lightbox is not null, $"a press on the faint {name} arrow closed the viewer");
        }

        // The backdrop beside them still closes it.
        await Click(s, new Point(6, s.Window.Bounds.Height / 2));
        Assert.Null(s.Vm.Lightbox);
    }

    [AvaloniaFact]
    public async Task A_press_on_the_picture_while_it_loads_leaves_the_viewer_open()
    {
        using var s = Open();
        var server = ServePictures(s, 640, 360);
        server.HoldAbove = 500;
        var listing = WebListing("9NSPINPRESS01", 2, 1920, 1080);
        var (page, view) = await OpenPage(s, listing);
        await Until(() => RowPictures(view).All(p => p.State == ImageState.Loaded));
        page.ShowScreenshotCommand.Execute(listing.Screenshots[0]);
        await Until(() => Spinner(s).IsEffectivelyVisible);

        // The spinner sits over the middle of the picture: a press on its ring is a press on the picture.
        var spinner = Spinner(s);
        var ring = spinner.TranslatePoint(new Point(spinner.Bounds.Width / 2, 1), s.Window)!.Value;
        Assert.True(BoundsIn(s, ViewerPicture(s)).Contains(ring));
        await Click(s, ring);
        Assert.True(s.Vm.Lightbox is not null, "a press on the spinner over the picture closed the viewer");
        await Click(s, CentreOf(s, spinner));
        Assert.NotNull(s.Vm.Lightbox);
        Assert.True(Spinner(s).IsEffectivelyVisible);

        server.Release.SetResult();
        await Until(() => !Spinner(s).IsEffectivelyVisible);
    }

    // ── Asking the Store's picture server ───────────────────────────────

    /// <summary>
    /// The Store's picture server, pretend: it makes any size up to about eight times the
    /// picture's own width, and refuses more with a 400 (Gaming Services' 50x50 screenshot
    /// is refused at w=500). Keeps every address asked for.
    /// </summary>
    internal sealed class PictureServer(byte[] picture, int width) : HttpMessageHandler
    {
        public System.Collections.Concurrent.ConcurrentQueue<string> Asked { get; } = new();

        /// <summary>Refuses every resized request, whatever the size.</summary>
        public bool RefuseResizing { get; set; }

        /// <summary>Refuses everything (pictures taken down).</summary>
        public bool RefuseAll { get; set; }

        /// <summary>Refuses these pictures (by their address without ?w=), at any size.</summary>
        public System.Collections.Concurrent.ConcurrentDictionary<string, byte> Refused { get; } = new();

        /// <summary>Requests for more than this width (or the picture as it is) wait for <see cref="Release"/>: a slow connection.</summary>
        public int HoldAbove { get; set; } = int.MaxValue;

        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var uri = request.RequestUri!;
            Asked.Enqueue(uri.ToString());
            var query = System.Web.HttpUtility.ParseQueryString(uri.Query);
            var asked = int.TryParse(query["w"], out var w) ? w : 0;
            if ((asked == 0 ? width : asked) > HoldAbove) await Release.Task.WaitAsync(ct);
            var refused = RefuseAll || Refused.ContainsKey(uri.GetLeftPart(UriPartial.Path)) || (asked > 0 && (RefuseResizing || asked > width * 8));
            return refused
                ? new HttpResponseMessage(System.Net.HttpStatusCode.BadRequest) { Content = new StringContent("Bad request") }
                : new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new ByteArrayContent(picture) };
        }
    }

    private const string StoreImageUrl = "https://store-images.s-microsoft.com/image/apps.12345.test-screenshot.png";

    private static (ImageLoader Loader, PictureServer Server) Loader(int width, int height, string? root = null)
    {
        root ??= BrowsingUiTests.TempRoot();
        var server = new PictureServer(File.ReadAllBytes(MakePng(root, $"served-{width}x{height}", width, height)), width);
        return (new ImageLoader(Path.Combine(root, "Images"), server) { Retries = [] }, server);
    }

    [AvaloniaFact]
    public async Task Sized_never_asks_past_the_original_width()
    {
        // Wider than the picture is: the picture as it is, never enlarged by the server.
        Assert.Equal(StoreImageUrl, ImageLoader.Sized(StoreImageUrl, 1400, listedWidth: 50));
        Assert.Equal(StoreImageUrl, ImageLoader.Sized(StoreImageUrl, 1400, listedWidth: 698));
        Assert.Equal(StoreImageUrl, ImageLoader.Sized(StoreImageUrl, 698, listedWidth: 698));
        // Narrower: resized by the server, as before.
        Assert.Equal(StoreImageUrl + "?w=390&mode=scale&q=90", ImageLoader.Sized(StoreImageUrl, 390, listedWidth: 698));
        Assert.Equal(StoreImageUrl + "?w=390&mode=scale&q=90", ImageLoader.Sized(StoreImageUrl, 390));

        // Gaming Services' 50x50 "screenshot", asked for at the viewer's 1400: one request, for the picture
        // as it is, decoded no wider than it is.
        var (loader, server) = Loader(50, 50);
        var bitmap = await loader.LoadAsync(StoreImageUrl, 1400, listedWidth: 50);
        Assert.NotNull(bitmap);
        Assert.Equal([StoreImageUrl], server.Asked);
        Assert.Equal(50, bitmap.PixelSize.Width);
    }

    [AvaloniaFact]
    public async Task A_refused_size_falls_back_to_the_original()
    {
        var (loader, server) = Loader(50, 50);
        server.RefuseResizing = true;

        var bitmap = await loader.LoadAsync(StoreImageUrl, 1400);

        Assert.NotNull(bitmap);
        Assert.Equal([StoreImageUrl + "?w=1400&mode=scale&q=90", StoreImageUrl], server.Asked);

        // Kept on disk under the size asked for: the next launch asks nothing.
        var (again, _) = (new ImageLoader(Path.GetDirectoryName(loader.CacheFile(StoreImageUrl))!, server) { Retries = [] }, server);
        Assert.NotNull(await again.LoadAsync(StoreImageUrl, 1400));
        Assert.Equal(2, server.Asked.Count);

        // A picture that's gone altogether is asked for twice at most, and stays gone.
        server.RefuseAll = true;
        Assert.Null(await loader.LoadAsync(StoreImageUrl.Replace("12345", "99999"), 400));
        Assert.Equal(4, server.Asked.Count);
    }

    // ── The viewer while a picture loads, and when it can't ─────────────

    /// <summary>A pretend picture server behind the whole app, serving a <paramref name="width"/> by <paramref name="height"/> picture.</summary>
    internal static PictureServer ServePictures(Session s, int width, int height)
    {
        var server = new PictureServer(File.ReadAllBytes(MakePng(s.Root, $"served-{width}x{height}", width, height)), width);
        s.Services.Images = new ImageLoader(Path.Combine(s.Root, "WebImages"), server) { Retries = [], Scale = s.Services.Images.Scale };
        return server;
    }

    /// <summary>A listing whose screenshots are on the Store's picture server, listed at <paramref name="w"/> by <paramref name="h"/>.</summary>
    internal static AppDetails WebListing(string id, int count, int w, int h)
    {
        var images = Enumerable.Range(0, count).Select(i => new StoreImage("screenshot", $"https://store-images.s-microsoft.com/image/apps.{id}.{i}.png", w, h)).ToList();
        return new AppDetails
        {
            ProductId = id, Title = "Contoso Paint", Publisher = "Contoso", DisplayPrice = "Free", Price = 0,
            ScreenshotImages = images, Screenshots = images.Select(i => i.Url).ToList(), Description = "An app.",
        };
    }

    internal static List<Picture> RowPictures(Control view) =>
        view.GetVisualDescendants().OfType<StackPanel>().First(p => p.Name == "Gallery").GetVisualDescendants().OfType<Picture>().ToList();

    private static List<string> VisibleTexts(Session s) =>
        Layer(s).GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text ?? "").ToList();

    private static Control Spinner(Session s) => s.Window.FindControl<Control>("LightboxSpinner")!;

    [AvaloniaFact]
    public async Task The_viewer_shows_the_small_picture_while_the_big_one_loads()
    {
        using var s = Open();
        var server = ServePictures(s, 640, 360);
        server.HoldAbove = 500;
        var listing = WebListing("9NSMALLFIRST1", 2, 1920, 1080);
        var (page, view) = await OpenPage(s, listing);
        await Until(() => RowPictures(view).All(p => p.State == ImageState.Loaded));
        var small = s.Services.Images.TryGetCached(listing.Screenshots[0], page.ScreenshotItems[0].DecodeWidth, 1920);
        Assert.NotNull(small);

        // Opened from the row, and laid out at once (no waiting, so no time for the spinner).
        page.ShowScreenshotCommand.Execute(listing.Screenshots[0]);
        s.Window.UpdateLayout();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        var opened = System.Diagnostics.Stopwatch.StartNew();
        Assert.True(s.Vm.Lightbox!.Area.Width > 0);
        // The row's copy at once, stretched to fit, and no spinner yet.
        Assert.Same(small, ViewerPicture(s).Source);
        Assert.False(Spinner(s).IsEffectivelyVisible);
        // The big one is slow: after a moment a quiet spinner, which a screen reader calls "Loading picture".
        await Until(() => Spinner(s).IsEffectivelyVisible);
        Assert.True(opened.ElapsedMilliseconds >= 250, $"the spinner showed after {opened.ElapsedMilliseconds} ms");
        Assert.Equal("Loading picture", NameOf(Spinner(s)));
        Assert.Same(small, ViewerPicture(s).Source);

        server.Release.SetResult();
        await Until(() => ViewerPicture(s).Source is Bitmap big && !ReferenceEquals(big, small));
        Assert.True(((Bitmap)ViewerPicture(s).Source!).PixelSize.Width > small.PixelSize.Width);
        Assert.False(Spinner(s).IsEffectivelyVisible);
        // Never wider than the picture is listed.
        Assert.All(server.Asked, url => Assert.True(!url.Contains("w=") || int.Parse(System.Web.HttpUtility.ParseQueryString(new Uri(url).Query)["w"]!) <= 1920, url));
    }

    [AvaloniaFact]
    public async Task The_viewer_says_when_a_picture_cant_load_and_offers_Try_again()
    {
        using var s = Open();
        var server = ServePictures(s, 640, 360);
        var listing = WebListing("9NREFUSED0001", 3, 1920, 1080);
        server.Refused[listing.Screenshots[0]] = 0;
        s.Vm.ShowScreenshots(listing.ScreenshotImages.Select(i => new ViewerPicture(i.Url, i.Width, i.Height)).ToList(), 0, listing.Title);

        await Until(() => VisibleTexts(s).Contains("Couldn't load this picture."));
        var retry = ViewerButton(s, "Try loading the picture again");
        Assert.Equal("Try again", retry.Content);
        Assert.True(retry.IsEffectivelyVisible);

        // Fixed at the other end: Try again brings it, and the message goes.
        server.Refused.Clear();
        retry.Focus(NavigationMethod.Tab);
        await Press(s, Key.Enter);
        await Until(() => ViewerPicture(s).Source is not null);
        Assert.DoesNotContain("Couldn't load this picture.", VisibleTexts(s));

        // The focus, on Try again as it went, stays in the viewer.
        await Until(() => InViewer(s));

        // Offline (the last picture, not fetched ahead): it says so, and the picture comes by itself once the internet is back.
        server.RefuseAll = true;
        s.Services.Internet.IsOnline = false;
        await Press(s, Key.End);
        Assert.Equal("3 / 3", s.Vm.Lightbox!.Position);
        await Until(() => VisibleTexts(s).Contains("You're offline. Pictures will load when you're back online."));
        Assert.True(ViewerButton(s, "Try loading the picture again").IsEffectivelyVisible);
        server.RefuseAll = false;
        s.Services.Internet.IsOnline = true;
        s.Vm.Lightbox!.OnNetworkRestored();
        await Until(() => !s.Vm.Lightbox!.HasProblem && ViewerPicture(s).Source is not null);
        Assert.DoesNotContain("You're offline. Pictures will load when you're back online.", VisibleTexts(s));
    }

    // ── Decoding only what's shown ──────────────────────────────────────

    private static Panel Area(Session s) => s.Window.FindControl<Panel>("LightboxArea")!;

    [AvaloniaFact]
    public async Task The_viewer_decodes_a_phone_screenshot_to_its_shown_size()
    {
        using var s = Open();
        var (page, view) = await OpenPage(s, LocalListing(s, "9NPHONESHOT01", (1080, 2340), (1920, 1080)));
        ShotButtons(view)[0].Focus(NavigationMethod.Tab);
        await Press(s, Key.Enter);
        await Until(() => s.Vm.Lightbox is { IsLoading: false, HeldCount: > 0 });

        var decoded = ((Bitmap)ViewerPicture(s).Source!).PixelSize;
        var scaling = s.Window.RenderScaling;
        Assert.True(decoded.Height <= Area(s).Bounds.Height * scaling + 1, $"decoded {decoded} for an area {Area(s).Bounds.Size}");
        Assert.True(decoded.Width <= 1080, $"decoded {decoded}");
        // Shown as big as it fits: tall, not a thumbnail.
        Assert.True(decoded.Height >= Area(s).Bounds.Height * scaling - 2, $"decoded {decoded} for an area {Area(s).Bounds.Size}");

        // A landscape one fits the width instead, and never past its own 1920.
        await Press(s, Key.Right);
        await Until(() => s.Vm.Lightbox is { IsLoading: false } v && v.Index == 1 && ViewerPicture(s).Source is Bitmap b && b.PixelSize.Width > 300);
        decoded = ((Bitmap)ViewerPicture(s).Source!).PixelSize;
        Assert.True(decoded.Width <= Area(s).Bounds.Width * scaling + 1 && decoded.Height <= Area(s).Bounds.Height * scaling + 1, $"decoded {decoded} for an area {Area(s).Bounds.Size}");
    }

    [AvaloniaFact]
    public async Task Closing_the_viewer_lets_its_full_size_pictures_go()
    {
        using var s = Open();
        var shapes = Enumerable.Range(0, 6).Select(i => i % 2 == 0 ? (1080, 2340) : (1920, 1080)).ToArray();
        var listing = LocalListing(s, "9NLETGO000001", shapes);
        var (_, view) = await OpenPage(s, listing);
        ShotButtons(view)[0].Focus(NavigationMethod.Tab);
        await Press(s, Key.Enter);
        var viewer = s.Vm.Lightbox!;
        var widths = new List<int>();
        for (var i = 0; i < shapes.Length; i++)
        {
            await Until(() => viewer is { IsLoading: false } && viewer.Index == i && viewer.HeldCount > 0);
            widths.Add(((Bitmap)ViewerPicture(s).Source!).PixelSize.Width);
            // Only the one shown and its neighbours are kept while it's open.
            Assert.True(viewer.HeldCount <= 3, $"{viewer.HeldCount} kept at picture {i + 1}");
            if (i < shapes.Length - 1) await Press(s, Key.Right);
        }

        await Press(s, Key.Escape);
        Assert.Null(s.Vm.Lightbox);
        Assert.Equal(0, viewer.HeldCount);
        Assert.Null(viewer.Shown);
        // Nor are they in the shared cache, at the old 1400 or at the size they were shown.
        for (var i = 0; i < shapes.Length; i++)
        {
            Assert.Null(s.Services.Images.TryGetCached(listing.Screenshots[i], 1400));
            Assert.Null(s.Services.Images.TryGetCached(listing.Screenshots[i], widths[i]));
        }
    }

    [AvaloniaFact]
    public async Task The_shared_picture_cache_is_capped_by_size_not_count()
    {
        var root = BrowsingUiTests.TempRoot();
        var loader = new ImageLoader(Path.Combine(root, "Images")) { Retries = [] };
        Assert.Equal(150L * 1024 * 1024, loader.MemoryLimit);

        // Room for three 100x100 pictures: the fourth and fifth push out the least recently shown.
        loader.MemoryLimit = 3 * 100 * 100 * 4;
        var files = Enumerable.Range(0, 5).Select(i => MakePng(root, $"cap-{i}", 100, 100)).ToList();
        foreach (var file in files.Take(3)) Assert.NotNull(await loader.LoadAsync(file, 100));
        Assert.NotNull(loader.TryGetCached(files[0], 100)); // shown again: now the most recent
        foreach (var file in files.Skip(3)) Assert.NotNull(await loader.LoadAsync(file, 100));

        Assert.True(loader.MemoryUsed <= loader.MemoryLimit, $"{loader.MemoryUsed} bytes kept");
        Assert.NotNull(loader.TryGetCached(files[0], 100));
        Assert.Null(loader.TryGetCached(files[1], 100));
        Assert.Null(loader.TryGetCached(files[2], 100));
        Assert.NotNull(loader.TryGetCached(files[4], 100));
    }

    // ── The viewer's header and strip of thumbnails ─────────────────────

    private static Rect BoundsIn(Session s, Visual v) => new(v.TranslatePoint(default, s.Window)!.Value, v.Bounds.Size);

    private static TextBlock ViewerText(Session s, string text) =>
        Layer(s).GetVisualDescendants().OfType<TextBlock>().First(t => t.IsEffectivelyVisible && t.Text == text);

    private static List<Button> Thumbs(Session s) =>
        Layer(s).GetVisualDescendants().OfType<Button>().Where(b => NameOf(b)?.StartsWith("Show screenshot ", StringComparison.Ordinal) == true).ToList();

    [AvaloniaTheory]
    [InlineData(ThemeChoice.Light, 1280)]
    [InlineData(ThemeChoice.Dark, 1280)]
    [InlineData(ThemeChoice.Light, 780)]
    public async Task The_viewer_has_a_header_and_a_strip_of_thumbnails(ThemeChoice theme, double width)
    {
        using var s = Open(theme, width);
        var listing = LocalListing(s, "9NTHUMBSTRIP1", (1920, 1080), (1080, 2340), (1920, 1080));
        var (page, view) = await OpenPage(s, listing);
        await Until(() => RowPictures(view).All(p => p.State == ImageState.Loaded));
        ShotButtons(view)[1].Focus(NavigationMethod.Tab);
        await Press(s, Key.Enter);
        await Until(() => Thumbs(s).Count == 3 && Thumbs(s).All(t => t.Bounds.Width > 0));
        var window = s.Window.Bounds;

        // The header: whose pictures on the left; where you are and Close on the right.
        var name = BoundsIn(s, ViewerText(s, "Contoso Paint"));
        var position = BoundsIn(s, ViewerText(s, "2 / 3"));
        var close = BoundsIn(s, s.Window.FindControl<Button>("LightboxClose")!);
        Assert.True(name.Bottom <= 56 && position.Bottom <= 56 && close.Bottom <= 56, $"header: {name} {position} {close}");
        Assert.True(name.X < window.Width / 2 && position.X > window.Width / 2 && close.X > position.X, $"header: {name} {position} {close}");
        Assert.True(close.Right <= window.Width && name.Right <= position.X, $"header: {name} {position} {close} in {window.Width}");

        // The strip at the bottom: one small picture each, named for a screen reader, the current one outlined.
        var thumbs = Thumbs(s);
        Assert.Equal(["Show screenshot 1", "Show screenshot 2", "Show screenshot 3"], thumbs.Select(NameOf));
        foreach (var thumb in thumbs)
        {
            var box = BoundsIn(s, thumb);
            Assert.True(box.Y > window.Height - 100 && box.Right <= window.Width, $"thumb at {box} in {window}");
            Assert.InRange(thumb.GetVisualDescendants().OfType<Picture>().Single().Bounds.Height, 55.5, 56.5);
        }
        Assert.Equal([false, true, false], thumbs.Select(t => t.Classes.Contains("current")));
        // They're the row's own pictures, already decoded: nothing new to fetch.
        var rowImages = RowPictures(view).Select(p => p.GetVisualDescendants().OfType<Image>().Single().Source).ToList();
        await Until(() => thumbs.All(t => t.GetVisualDescendants().OfType<Picture>().Single().State == ImageState.Loaded));
        Assert.Equal(rowImages, thumbs.Select(t => t.GetVisualDescendants().OfType<Image>().Single().Source));

        // Choosing one shows it, and the outline moves with it.
        thumbs[2].Focus(NavigationMethod.Tab);
        await Press(s, Key.Enter);
        Assert.Equal(2, s.Vm.Lightbox!.Index);
        Assert.Equal("3 / 3", s.Vm.Lightbox.Position);
        Assert.Equal([false, false, true], Thumbs(s).Select(t => t.Classes.Contains("current")));
    }

    // ── A picture that's gone ───────────────────────────────────────────

    [AvaloniaFact]
    public async Task A_screenshot_that_cant_load_leaves_the_row()
    {
        using var s = Open();
        var listing = LocalListing(s, "9NGONESHOT001", (1920, 1080), (1080, 2340), (1920, 1080));
        // The middle picture is gone.
        var images = listing.ScreenshotImages.ToList();
        images[1] = images[1] with { Url = Path.Combine(s.Root, "gone.png") };
        listing = listing with { ScreenshotImages = images, Screenshots = images.Select(i => i.Url).ToList() };
        var (_, view) = await OpenPage(s, listing);

        // It leaves the row, and the others are renumbered.
        await Until(() => ShotButtons(view).Count == 2);
        Assert.Equal(["Screenshot 1 of 2, show it bigger", "Screenshot 2 of 2, show it bigger"], ShotButtons(view).Select(NameOf));
        Assert.All(RowPictures(view), p => Assert.NotEqual(ImageState.Failed, p.State));

        // Nor is it in the viewer.
        ShotButtons(view)[1].Focus(NavigationMethod.Tab);
        await Press(s, Key.Enter);
        Assert.Equal("2 / 2", s.Vm.Lightbox!.Position);
        Assert.Equal(images[2].Url, s.Vm.Lightbox.Current);
        await Press(s, Key.Escape);

        // One found gone while the viewer is open (its small picture in the strip) leaves it too, and the one shown stays.
        var pictures = new[] { listing.ScreenshotImages[0], listing.ScreenshotImages[2], images[1] with { Url = Path.Combine(s.Root, "gone-too.png") } }
            .Select(i => new ViewerPicture(i.Url, i.Width, i.Height)).ToList();
        s.Vm.ShowScreenshots(pictures, 1, "Contoso Paint");
        await Until(() => s.Vm.Lightbox!.Count == 2);
        Assert.Equal("2 / 2", s.Vm.Lightbox!.Position);
        Assert.Equal(pictures[1].Url, s.Vm.Lightbox.Current);
        Assert.Equal(["Show screenshot 1", "Show screenshot 2"], Thumbs(s).Select(NameOf));
    }

    // ── The row ─────────────────────────────────────────────────────────

    private static Button RowArrow(Control view, string name) => view.GetVisualDescendants().OfType<Button>().First(b => NameOf(b) == name);

    [AvaloniaFact]
    public async Task The_gallery_arrows_hide_when_everything_fits()
    {
        using var s = Open();
        // One picture: nothing to scroll, so no arrows.
        var (_, view) = await OpenPage(s, LocalListing(s, "9NONEPICTURE1", (1920, 1080)));
        Assert.False(RowArrow(view, "Scroll the pictures left").IsVisible);
        Assert.False(RowArrow(view, "Scroll the pictures right").IsVisible);

        // Eight: the arrows show, each faint at its end.
        (_, view) = await OpenPage(s, LocalListing(s, "9NEIGHTPICS01", Enumerable.Repeat((1920, 1080), 8).ToArray()));
        var left = RowArrow(view, "Scroll the pictures left");
        var right = RowArrow(view, "Scroll the pictures right");
        Assert.True(left.IsVisible && right.IsVisible);
        Assert.False(left.IsEnabled);
        Assert.True(right.IsEnabled);
        for (var i = 0; i < 10 && right.IsEnabled; i++)
        {
            right.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            await Settle(100);
        }
        Assert.False(right.IsEnabled);
        Assert.True(left.IsEnabled);
    }

    [AvaloniaFact]
    public async Task The_pictures_row_is_one_Tab_stop_and_the_arrow_keys_move_along_it()
    {
        using var s = Open();
        var listing = WithTrailers(s, "9NROWKEYS0001", "Launch trailer");
        listing = listing with
        {
            ScreenshotImages = LocalListing(s, "9NROWKEYS0001", Enumerable.Repeat((1920, 1080), 7).ToArray()).ScreenshotImages,
        };
        listing = listing with { Screenshots = listing.ScreenshotImages.Select(i => i.Url).ToList() };
        var (_, view) = await OpenPage(s, listing);
        var items = TrailerButtons(view).Concat(ShotButtons(view)).ToList();
        Assert.Equal(8, items.Count);
        var names = items.Select(NameOf).ToList();
        var scroller = view.FindControl<ScrollViewer>("GalleryScroller")!;

        // Tab comes into the row once, at its first item.
        items[0].Focus(NavigationMethod.Tab);
        await Press(s, Key.Tab);
        Assert.DoesNotContain(items, i => ReferenceEquals(i, Focused(s)));
        s.Window.KeyPress(Key.Tab, RawInputModifiers.Shift, PhysicalKey.Tab, null);
        s.Window.KeyRelease(Key.Tab, RawInputModifiers.Shift, PhysicalKey.Tab, null);
        await Settle(80);
        Assert.Same(items[0], Focused(s));

        // Right and Left move along it; End and Home go to its ends, scrolled into view.
        await Press(s, Key.Right);
        Assert.Same(items[1], Focused(s));
        await Press(s, Key.Left);
        Assert.Same(items[0], Focused(s));
        await Press(s, Key.End);
        Assert.Same(items[^1], Focused(s));
        await Settle(200);
        Assert.True(scroller.Offset.X > 0, "the row didn't scroll to its last picture");
        var last = items[^1].TranslatePoint(default, scroller)!.Value.X;
        Assert.True(last + items[^1].Bounds.Width <= scroller.Viewport.Width + 1, $"the last picture is at {last}");
        await Press(s, Key.Home);
        Assert.Same(items[0], Focused(s));
        await Settle(200);
        Assert.Equal(0, scroller.Offset.X, 1);

        // From inside the row, Tab leaves it.
        await Press(s, Key.Right);
        await Press(s, Key.Tab);
        Assert.DoesNotContain(items, i => ReferenceEquals(i, Focused(s)));

        // The screen-reader names are the same as before.
        Assert.Equal(names, TrailerButtons(view).Concat(ShotButtons(view)).Select(NameOf));
        Assert.Equal("Play the trailer \"Launch trailer\" in your browser", names[0]);
        Assert.Equal("Screenshot 1 of 7, show it bigger", names[1]);
    }
}
