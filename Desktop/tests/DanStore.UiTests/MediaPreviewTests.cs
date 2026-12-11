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

    private static async Task<(AppDetailsViewModel Page, AppDetailsView View)> OpenPage(Session s, AppDetails details)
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
    private static AppDetails LocalListing(Session s, string id, params (int W, int H)[] shapes)
    {
        var images = shapes.Select((sh, i) => new StoreImage("screenshot", MakePng(s.Root, $"{id}-{i}-{sh.W}x{sh.H}", sh.W, sh.H), sh.W, sh.H)).ToList();
        return new AppDetails
        {
            ProductId = id, Title = "Contoso Paint", Publisher = "Contoso", DisplayPrice = "Free", Price = 0,
            ScreenshotImages = images, Screenshots = images.Select(i => i.Url).ToList(), Description = "An app.",
        };
    }

    private static List<Button> TrailerButtons(Control view) =>
        view.GetVisualDescendants().OfType<Button>().Where(b => NameOf(b)?.StartsWith("Play the trailer", StringComparison.Ordinal) == true).ToList();

    private static List<Button> ShotButtons(Control view) =>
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

    private static AppDetails WithTrailers(Session s, string id, params string[] titles) => LocalListing(s, id, (1920, 1080)) with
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
}
