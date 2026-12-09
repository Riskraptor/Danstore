using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.VisualTree;
using DanStore.App.Platform;
using DanStore.App.ViewModels;
using DanStore.App.Views;
using DanStore.Core.Store;
using static DanStore.UiTests.AccessibilityTests;

namespace DanStore.UiTests;

/// <summary>
/// The app page beyond the description, from real Store pages: saying before
/// the click when only the Microsoft Store can install an app, the system
/// requirements checked against this PC, the offer chips, trailers, the age
/// rating, languages and warnings. Against a pretend Store, so no network;
/// links are caught rather than opened.
/// </summary>
public sealed class AppPageTests
{
    private const string Halo = "sf-product-halo-infinite.json";
    private const string ForgeBundle = "sf-product-halo5-forge-bundle.json";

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

    private static T Named<T>(Control view, string name) where T : Control =>
        view.GetVisualDescendants().OfType<T>().First(c => c.Name == name);

    private static bool Shows(Control view, string text) =>
        view.GetVisualDescendants().OfType<TextBlock>().Any(t => t.IsEffectivelyVisible && t.Text == text);

    private const string TrustLine = "From Microsoft's servers · checked before install · no sign-in";

    // ── Only the Microsoft Store can install it ─────────────────────────

    [AvaloniaFact]
    public async Task A_bundle_says_before_the_click_that_only_the_Microsoft_Store_can_install_it_and_hands_over()
    {
        using var s = Open();
        var opened = CatchLinks(s);
        var (page, view) = await OpenPage(s, Listing(ForgeBundle));

        const string reason = "This game comes as a bundle, so only the Microsoft Store can install it.";
        var button = Named<Button>(view, "PrimaryButton");
        Assert.Equal("Get it in the Microsoft Store", button.Content);
        // Said beside the button, in place of the line about Microsoft's servers, and read with it.
        Assert.True(Named<Grid>(view, "StoreOnlyNote").IsEffectivelyVisible);
        Assert.True(Shows(view, reason));
        Assert.False(Shows(view, TrustLine));
        Assert.Equal(reason, HelpOf(button));
        Assert.False(page.CanDownloadFiles);

        await page.PrimaryCommand.ExecuteAsync(null);
        Assert.Equal(["ms-windows-store://pdp/?productid=9NBLGGH4V0FR"], opened);
        Assert.Empty(s.Services.Installs.Jobs);
    }

    [AvaloniaFact]
    public async Task Get_becomes_the_Microsoft_Store_once_the_search_finds_nothing_to_install_and_its_card_says_so_too()
    {
        // A listing that says nothing either way, then a catalog entry with no
        // Windows Update files and no classic installer: a bundle or an add-on.
        const string id = "9NCONTOSO001";
        var details = new AppDetails { ProductId = id, Title = "Contoso Pack", Publisher = "Contoso", DisplayPrice = "Free", Price = 0 };
        var store = BrowsingUiTests.ChartsStore();
        var searched = new TaskCompletionSource();
        store.Routes[$"displaycatalog.mp.microsoft.com/v7.0/products/{id}?"] = async ct =>
        {
            await searched.Task.WaitAsync(ct);
            return $$$"""{"Product":{"ProductId":"{{{id}}}","LocalizedProperties":[{"ProductTitle":"Contoso Pack"}],"DisplaySkuAvailabilities":[]}}""";
        };
        var root = BrowsingUiTests.TempRoot();
        var services = BrowsingUiTests.Services(root, store);
        var vm = new MainViewModel(services);
        var window = new MainWindow { DataContext = vm, Width = 1280, Height = 820 };
        window.Show();
        using var s = new Session(window, vm, services, root);
        var opened = CatchLinks(s);

        var (page, view) = await OpenPage(s, details);
        // Unsure until the search (started as the page opened) is back: Get stays.
        Assert.Equal("Get", page.PrimaryText);
        Assert.True(Shows(view, TrustLine));
        var card = new AppCardViewModel(Seed(details));
        card.Sync(services);
        Assert.Equal("Get", card.ActionText);

        searched.SetResult();
        await Until(() => page.IsStoreOnly);
        const string reason = "This is a bundle or an add-on rather than an app of its own, so only the Microsoft Store can install it.";
        Assert.Equal(reason, page.StoreOnlyReason);
        await Settle(100);
        Assert.Equal("Get it in the Microsoft Store", Named<Button>(view, "PrimaryButton").Content);
        Assert.True(Shows(view, reason));
        Assert.False(Shows(view, TrustLine));

        // A card for it, anywhere in the app, knows without asking the Store again.
        var requests = store.Requests.Count;
        card.Sync(services);
        Assert.Equal(requests, store.Requests.Count);
        Assert.Equal("Store only", card.ActionText);
        Assert.False(card.IsActionAccent);
        Assert.Equal("See why only the Microsoft Store can install Contoso Pack", card.ActionName);
        Assert.EndsWith("Only the Microsoft Store can install it", card.AccessibleName);

        // Neither queues anything: the page hands over, the card opens the page.
        await page.PrimaryCommand.ExecuteAsync(null);
        Assert.Equal([$"ms-windows-store://pdp/?productid={id}"], opened);
        s.Vm.GoBack();
        await vm.CardAction(card);
        await Until(() => s.Vm.CurrentPage is AppDetailsViewModel { ProductId: id } p && !ReferenceEquals(p, page));
        Assert.Empty(services.Installs.Jobs);
    }

    [AvaloniaFact]
    public async Task When_unsure_Get_stays()
    {
        using var s = Open();
        CatchLinks(s);
        var halo = Listing(Halo);
        var (page, _) = await OpenPage(s, halo);
        // The pretend Store has no catalog entry for it ("not in your region"):
        // nothing to say about who can install it.
        await Until(() => s.Services.Installs.TryGetPlanOutcome(halo.ProductId, out _));
        await Settle(100);
        Assert.Equal("Get", page.PrimaryText);
        Assert.Null(page.StoreOnlyReason);
        Assert.True(page.CanDownloadFiles);

        // No files, and the listing says it's the kind the Xbox app installs.
        page.Blocked = new InstallBlockedException("none") { Because = BlockedBecause.NoDownload };
        Assert.Equal("Get it in the Microsoft Store", page.PrimaryText);
        Assert.Equal("This game is copy-protected, so only the Microsoft Store can install it.", page.StoreOnlyReason);

        // Found files always win.
        page.Blocked = null;
        page.FilesFound = true;
        Assert.Equal("Get", page.PrimaryText);

        // The same kind of listing that DanStore does install: Minecraft for Windows.
        var minecraft = Listing("sf-product-minecraft.json");
        Assert.True(minecraft.IsMsixvc);
        var (other, _) = await OpenPage(s, minecraft);
        Assert.Equal("Get", other.PrimaryText);
    }

    // ── What the listing says beyond the description ────────────────────

    [AvaloniaFact]
    public async Task In_the_narrowest_window_the_new_sections_fit_have_plain_names_and_answer_the_keyboard()
    {
        using var s = Open();
        s.Window.Width = s.Window.MinWidth;
        if (OperatingSystem.IsWindows()) s.Window.FontFamily = new FontFamily("Segoe UI");
        var opened = CatchLinks(s);
        var (page, view) = await OpenPage(s, Listing(Halo));

        foreach (var name in (string[])["OfferChips", "Trailers", "RequirementsCard", "AgeRatingCard", "LanguagesCard", "WarningsCard"])
        {
            var section = Named<Control>(view, name);
            Assert.True(section.IsEffectivelyVisible, $"{name} should show");
            var left = section.TranslatePoint(default, view)!.Value.X;
            Assert.True(left >= 0 && left + section.Bounds.Width <= view.Bounds.Width + 0.5,
                $"{name} runs from {left:0} to {left + section.Bounds.Width:0} in a view {view.Bounds.Width:0} wide");
        }
        Assert.Empty(Unnamed(view));

        // Each requirement says whether this PC meets it, in words as well as the icon.
        Assert.Equal("This PC meets every requirement DanStore can check", Named<TextBlock>(view, "RequirementsSummary").Text);
        var card = Named<Control>(view, "RequirementsCard");
        var lines = card.GetVisualDescendants().OfType<Grid>().Select(NameOf).Where(n => !string.IsNullOrEmpty(n)).ToList();
        Assert.Contains("Memory: 16 GB. This PC meets it", lines);
        Assert.Contains("Graphics Processor: Radeon RX 5700 XT or Nvidia RTX 2070. Not checked", lines);
        // Read once, as a line: its texts aren't read again on their own.
        var memory = card.GetVisualDescendants().OfType<TextBlock>().First(t => t.Text == "16 GB");
        Assert.False(Avalonia.Automation.Peers.ControlAutomationPeer.CreatePeerForElement(memory).IsControlElement());
        // The age rating's details are on its card, not repeated in the details list.
        Assert.True(Shows(view, "Blood, Mild Language, Violence"));
        Assert.DoesNotContain(page.Rows, r => r.Label == "Age rating");

        // Tab reaches the trailers, the languages toggle and the warning's link.
        var trailers = view.GetVisualDescendants().OfType<Button>().Where(b => NameOf(b)?.StartsWith("Play the trailer", StringComparison.Ordinal) == true).ToList();
        Assert.Equal(["Play the trailer \"Halo Infinite - Campaign\" in your browser", "Play the trailer \"Operation Infinite\" in your browser"], trailers.Select(NameOf));
        var toggle = Named<Button>(view, "LanguagesToggle");
        Assert.Equal("Show all 18 languages", NameOf(toggle));
        var learnMore = view.GetVisualDescendants().OfType<Button>().Single(b => NameOf(b) == "Learn more about the photosensitive seizure warning");
        Named<Button>(view, "PrimaryButton").Focus();
        var reached = new HashSet<object>();
        for (var i = 0; i < 150 && !reached.Contains(learnMore); i++)
        {
            await Press(s, Avalonia.Input.Key.Tab);
            if (Focused(s) is { } focused) reached.Add(focused);
        }
        Assert.Contains(trailers[0], reached);
        Assert.Contains(toggle, reached);
        Assert.Contains(learnMore, reached);

        // A trailer plays in the browser, as a stream it can play.
        trailers[0].Focus();
        await Press(s, Avalonia.Input.Key.Enter);
        var trailer = Assert.Single(opened);
        Assert.StartsWith("https://", trailer);
        Assert.EndsWith(".m3u8", trailer);

        learnMore.Focus();
        await Press(s, Avalonia.Input.Key.Enter);
        Assert.Equal("https://support.xbox.com/xbox-one/console/photosensitive-seizure-warning", opened[^1]);

        // Languages fold after five, and open in place.
        var languages = Named<TextBlock>(view, "LanguagesText");
        Assert.EndsWith(" and 13 more", languages.Text);
        toggle.Focus();
        await Press(s, Avalonia.Input.Key.Enter);
        Assert.DoesNotContain("more", languages.Text);
        Assert.EndsWith($" and {page.Languages[^1]}", languages.Text);
        Assert.Equal("Show fewer languages", NameOf(toggle));
        Assert.Same(toggle, Focused(s));
    }

    [AvaloniaFact]
    public async Task A_PC_short_of_the_recommended_memory_is_told_so_at_the_top_of_the_card()
    {
        using var s = Open();
        CatchLinks(s);
        ((SimulatedPlatform)s.Services.Platform).InstalledMemory = 8L << 30;
        var (page, view) = await OpenPage(s, Listing(Halo));
        Assert.Equal("This PC may not run it well: needs 16 GB of memory", Named<TextBlock>(view, "RequirementsSummary").Text);
        Assert.True(page.Requirements!.FallsShort);
        Assert.Contains(page.Requirements.Recommended, r => r is { Name: "Memory", IsNotMet: true, AccessibleName: "Memory: 16 GB. This PC falls short" });
        Assert.Contains(page.Requirements.Minimum, r => r is { Name: "Memory", IsMet: true });
    }

    [AvaloniaFact]
    public async Task The_chips_say_what_else_it_costs()
    {
        using var s = Open();
        CatchLinks(s);

        // Spotify: sold through its own checkout. The Store marks it as having a trial, which means nothing for a free app.
        var (spotify, view) = await OpenPage(s, Listing("sf-product-spotify.json"));
        Assert.True(spotify.HasInAppPurchases);
        Assert.False(spotify.HasFreeTrial);
        Assert.True(Shows(view, "Offers in-app purchases"));
        Assert.False(Shows(view, "Free trial"));
        Assert.Equal("Afrikaans, Amharic, Arabic, Arabic (Egypt), Arabic (Morocco) and 67 more", spotify.LanguagesText);

        // Paint.NET: paid, with a free trial; nothing to buy inside it.
        var (paint, paintView) = await OpenPage(s, Listing("sf-product-paintnet.json"));
        Assert.True(Shows(paintView, "Free trial"));
        Assert.False(Shows(paintView, "Offers in-app purchases"));
        Assert.Equal("Get it in the Microsoft Store", paint.PrimaryText);
        Assert.False(paint.IsStoreOnly);
    }
}
