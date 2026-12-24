using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.VisualTree;
using DanStore.App.Controls;
using DanStore.App.Platform;
using DanStore.App.Services;
using DanStore.App.ViewModels;
using DanStore.App.Views;
using DanStore.Core.Jobs;
using DanStore.Core.Library;
using DanStore.Core.Platform;
using DanStore.Core.Settings;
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

    private const string TrustLine = "Comes straight from Microsoft · checked before it installs · no sign-in needed";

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
        const string reason = "Only the Microsoft Store can install this. It's a bundle or an add-on rather than an app of its own.";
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

    // ── Installed, with nothing to open ─────────────────────────────────

    [AvaloniaFact]
    public async Task An_app_with_nothing_to_open_says_Installed_instead_of_offering_Open()
    {
        using var s = Open();
        CatchLinks(s);
        var (page, view) = await OpenPage(s, Listing("sf-product-minecraft.json"));
        var button = Named<Button>(view, "PrimaryButton");
        InstalledApp Copy(bool opens) => new() { Id = "Contoso.Codec_8wekyb3d8bbwe", Name = "Contoso Codec", Version = "1.0.0.0", Kind = InstalledKind.Package, CanLaunch = opens };

        // A codec, or Acrobat's helper for Explorer: there's nothing for a click to do.
        page.Installed = Copy(opens: false);
        await Settle(50);
        Assert.Equal("Installed", button.Content);
        Assert.False(button.IsEffectivelyEnabled);
        Assert.False(page.ShowOpenSecondary);

        page.Installed = Copy(opens: true);
        await Settle(50);
        Assert.Equal("Open", button.Content);
        Assert.True(button.IsEffectivelyEnabled);

        // An update is still offered, without an Open beside it.
        page.Installed = Copy(opens: false);
        page.Update = new AppUpdate(page.ProductId, "Contoso Codec", null, null, "1.0.0.0", "2.0.0.0", 0, false, page.Installed);
        await Settle(50);
        Assert.Equal("Update", button.Content);
        Assert.True(button.IsEffectivelyEnabled);
        Assert.False(page.ShowOpenSecondary);
    }

    [AvaloniaFact]
    public async Task A_card_knows_an_app_the_Microsoft_Store_installed_and_whether_it_opens()
    {
        using var s = Open();
        await s.Services.State.RefreshAsync();
        // Not installed by DanStore: known only by its package family, from the update check.
        var spotify = s.Services.State.Apps.First(a => a.Kind == InstalledKind.Package && a.CanLaunch);
        var framework = s.Services.State.Apps.First(a => a.Kind == InstalledKind.Package && !a.CanLaunch);
        s.Services.Library.SetProductsForFamilies([new(spotify.Id, "9NCBCSZSJRSB"), new(framework.Id, "9N00000000XX")]);

        AppCardViewModel Card(string id)
        {
            var card = new AppCardViewModel(new AppCard(id, "Contoso", null, null, null, null, "Free", 0, ProductKind.App, null, null, false));
            card.Sync(s.Services);
            return card;
        }
        // It used to say Open and then "Couldn't find it on this PC".
        Assert.Same(spotify, s.Services.State.FindProduct("9NCBCSZSJRSB"));
        var opens = Card("9NCBCSZSJRSB");
        Assert.Equal(("Open", true, "Open Contoso"), (opens.ActionText, opens.CanAct, opens.ActionName));
        var nothing = Card("9N00000000XX");
        Assert.Equal(("Installed", false, "Contoso is installed"), (nothing.ActionText, nothing.CanAct, nothing.ActionName));
        var missing = Card("9N00000000YY");
        Assert.Equal(("Get", true), (missing.ActionText, missing.CanAct));

        // Just updated, before this PC's apps are read again: still nothing to open. A new app is taken to open.
        InstallJob Done(string family) => new(new JobRequest { Title = "Contoso", ProductId = "9N00000000XX", Kind = JobKind.Update }) { InstalledFamilyName = family };
        s.Services.State.MarkInstalled(Done(framework.Id));
        Assert.False(s.Services.State.CanOpen("9N00000000XX"));
        s.Services.State.MarkInstalled(Done(spotify.Id));
        Assert.True(s.Services.State.CanOpen("9NCBCSZSJRSB"));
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

        foreach (var name in (string[])["OfferChips", "Gallery", "RequirementsCard", "AgeRatingCard", "LanguagesCard", "WarningsCard", "AdditionalInfo", "ReportLink"])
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
        // The age rating's details are on its card, not repeated as a line of their own.
        Assert.True(Shows(view, "Blood, Mild Language, Violence"));
        Assert.IsType<AgeRatingGroup>(Assert.Single(page.AdditionalInfo, g => g.Heading == "Age rating"));

        // Tab reaches the trailers, the languages toggle and the warning's link.
        var trailers = view.GetVisualDescendants().OfType<Button>().Where(b => NameOf(b)?.StartsWith("Play the trailer", StringComparison.Ordinal) == true).ToList();
        Assert.Equal(["Play the trailer \"Halo Infinite - Campaign\" in your browser", "Play the trailer \"Operation Infinite\" in your browser"], trailers.Select(NameOf));
        var toggle = Named<Button>(view, "LanguagesToggle");
        Assert.Equal("Show all 18 languages", NameOf(toggle));
        var learnMore = view.GetVisualDescendants().OfType<Button>().Single(b => NameOf(b) == "Learn more about the photosensitive seizure warning");
        Named<Button>(view, "PrimaryButton").Focus();
        var reached = new HashSet<object>();
        for (var i = 0; i < 150 && !(reached.Contains(learnMore) && reached.Contains(toggle)); i++)
        {
            await Press(s, Avalonia.Input.Key.Tab);
            if (Focused(s) is { } focused) reached.Add(focused);
        }
        Assert.Contains(trailers[0], reached);
        Assert.Contains(toggle, reached);
        Assert.Contains(learnMore, reached);

        // A trailer plays in the browser, on DanStore's trailer page.
        trailers[0].Focus();
        await Press(s, Avalonia.Input.Key.Enter);
        var trailer = Assert.Single(opened);
        Assert.Equal("https://danstore.kavangi.co.ke/watch/9PP5G1F0C2B6/1", trailer);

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

    // ── The Microsoft Store's layout ────────────────────────────────────

    private static double Top(Control c, Visual of) => c.TranslatePoint(default, of)!.Value.Y;

    /// <summary>A page whose own Store is given, to see what it was asked.</summary>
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

    [AvaloniaFact]
    public async Task Wide_page_pins_the_info_panel_outside_the_scroller()
    {
        using var s = Open(width: 1400);
        CatchLinks(s);
        var (page, view) = await OpenPage(s, Listing(Halo));
        await Until(() => page.HasRelated);
        await Settle(200);
        var scroller = Named<ScrollViewer>(view, "PageScroller");
        var panel = Named<Control>(view, "InfoPanel");
        Assert.True(page.IsPanelPinned);
        Assert.DoesNotContain(panel, scroller.GetVisualDescendants());

        // The panel on the left, the page to its right, in the Microsoft Store's order.
        var gallery = Named<Control>(view, "Gallery");
        Assert.True(gallery.TranslatePoint(default, view)!.Value.X >= panel.TranslatePoint(default, view)!.Value.X + panel.Bounds.Width,
            "the screenshots should be to the right of the panel");
        var order = new[] { "Gallery", "DescriptionText", "RequirementsCard", "Ratings", "RelatedRow", "AdditionalInfo", "ReportLink" }
            .Select(n => (Name: n, Top: Top(Named<Control>(view, n), view))).ToList();
        for (var i = 1; i < order.Count; i++)
            Assert.True(order[i].Top > order[i - 1].Top, $"{order[i].Name} ({order[i].Top:0}) should come after {order[i - 1].Name} ({order[i - 1].Top:0})");

        // Scrolling the page leaves the panel, and its button, where they are.
        var button = Named<Button>(view, "PrimaryButton");
        var before = button.TranslatePoint(default, s.Window)!.Value;
        scroller.Offset = new Vector(0, 2000);
        await Settle(300);
        Assert.True(scroller.Offset.Y > 500, $"the page only scrolled to {scroller.Offset.Y:0}");
        Assert.Equal(before, button.TranslatePoint(default, s.Window)!.Value);
        // With the button always in sight there's no bar to repeat it.
        Assert.False(page.ShowCompactBar);
        Assert.False(Named<Control>(view, "CompactBar").IsEffectivelyVisible);
    }

    [AvaloniaFact]
    public async Task Narrow_page_shows_compact_bar_after_scrolling_past_header()
    {
        using var s = Open(width: 900);
        CatchLinks(s);
        var (page, view) = await OpenPage(s, Listing(Halo));
        var scroller = Named<ScrollViewer>(view, "PageScroller");
        var panel = Named<Control>(view, "InfoPanel");
        var bar = Named<Control>(view, "CompactBar");
        // One column: the panel scrolls with the page, and starts at its top.
        Assert.False(page.IsPanelPinned);
        Assert.Contains(panel, scroller.GetVisualDescendants());
        Assert.False(bar.IsEffectivelyVisible);
        Assert.False(page.ShowCompactBar);

        // Past the header, a bar at the top keeps the name and the button in reach.
        scroller.Offset = new Vector(0, 2000);
        await Until(() => page.ShowCompactBar && bar.IsEffectivelyVisible);
        await Settle(300);
        Assert.Equal(0, Top(bar, view), 1);
        // Across the page, ending where the page's scroll bar begins, so the bar never covers it.
        var scrollBar = scroller.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.ScrollBar>()
            .Single(b => b.Orientation == Avalonia.Layout.Orientation.Vertical && ReferenceEquals(b.TemplatedParent, scroller));
        Assert.True(scrollBar.IsEffectivelyVisible && scrollBar.Bounds.Width > 0, "the page should have a scroll bar here");
        var barRight = bar.TranslatePoint(new Point(bar.Bounds.Width, 0), view)!.Value.X;
        var scrollBarLeft = scrollBar.TranslatePoint(default, view)!.Value.X;
        Assert.Equal(scrollBarLeft, barRight, 1);
        Assert.Equal(view.Bounds.Width - scrollBar.Bounds.Width, bar.Bounds.Width, 1);
        // So the top of the scroll bar is the scroll bar's, not the bar's.
        var top = new Point(scrollBarLeft + scrollBar.Bounds.Width / 2, bar.Bounds.Height / 2);
        Assert.Contains(scrollBar, Avalonia.Input.InputExtensions.GetInputElementsAt(view, top).OfType<Visual>().SelectMany(v => v.GetSelfAndVisualAncestors()));
        var mirror = Named<Button>(view, "CompactPrimary");
        Assert.Equal(page.PrimaryText, mirror.Content);
        Assert.Same(page.PrimaryCommand, mirror.Command);
        Assert.True(Shows(bar, page.DisplayTitle));
        Assert.Empty(Unnamed(bar));

        // Back at the top it goes again.
        scroller.Offset = default;
        await Until(() => !page.ShowCompactBar && !bar.IsEffectivelyVisible);
    }

    /// <summary>The solid colour behind <paramref name="text"/>: the panel's, under whatever lies between.</summary>
    private static Color Behind(Control text, Control panel, Color panelColor)
    {
        var behind = panelColor;
        foreach (var layer in text.GetVisualAncestors().TakeWhile(a => !ReferenceEquals(a, panel)).Reverse())
        {
            var brush = layer switch
            {
                Border b => b.Background,
                Panel p => p.Background,
                ContentPresenter c => c.Background,
                _ => null,
            };
            if (brush is ISolidColorBrush solid) behind = Contrast.Over(Contrast.WithAlpha(solid.Color, (byte)(solid.Color.A * solid.Opacity)), behind);
        }
        return behind;
    }

    [AvaloniaTheory]
    [InlineData(ThemeChoice.Light)]
    [InlineData(ThemeChoice.Dark)]
    public async Task App_colour_tints_the_panel_and_text_stays_readable(ThemeChoice theme)
    {
        using var s = Open(theme);
        CatchLinks(s);
        // WhatsApp's green, behind dark text in either theme.
        var (page, view) = await OpenPage(s, Listing("sf-product-spotify.json") with { BackgroundColor = "#25D366" });
        Assert.True(page.UsesTint);
        var panel = Named<Border>(view, "InfoPanel");
        var tint = Assert.IsAssignableFrom<ISolidColorBrush>(panel.Background).Color;
        Assert.Equal(Color.Parse("#25D366"), tint);

        // Every text on the colour (the icon's stand-in letter sits on a tile of its own).
        var texts = panel.GetVisualDescendants().OfType<TextBlock>()
            .Where(t => t.IsEffectivelyVisible && !string.IsNullOrWhiteSpace(t.Text) && t.FindAncestorOfType<AppIcon>() is null).ToList();
        Assert.Contains(texts, t => t.Text == page.DisplayTitle);
        Assert.Contains(texts, t => t.Text == "Spotify AB");
        foreach (var text in texts)
        {
            var behind = Behind(text, panel, tint);
            var ratio = Contrast.Ratio(Contrast.Over(Assert.IsAssignableFrom<ISolidColorBrush>(text.Foreground).Color, behind), behind);
            Assert.True(ratio >= Contrast.Text, $"\"{text.Text}\" is {ratio:0.00}:1 on the app's colour");
        }

        // The white the Store gives nearly every app is no colour at all: the page keeps its own look.
        var (plain, plainView) = await OpenPage(s, Listing("sf-product-spotify.json"));
        Assert.False(plain.UsesTint);
        Assert.Null(plain.HeroTint);
        var plainPanel = Named<Border>(plainView, "InfoPanel");
        Assert.True(plainPanel.TryFindResource("CardBrush", plainPanel.ActualThemeVariant, out var card));
        Assert.Same(card, plainPanel.Background);
        Assert.Equal(s.Window.ActualThemeVariant, plainPanel.ActualThemeVariant);
    }

    [AvaloniaFact]
    public async Task Additional_information_lists_license_and_copyright()
    {
        using var s = Open();
        var opened = CatchLinks(s);
        var (page, view) = await OpenPage(s, Listing("sf-product-spotify.json"));
        var info = Named<Control>(view, "AdditionalInfo");
        Assert.True(info.IsEffectivelyVisible);
        Assert.True(Shows(view, "Additional information"));

        // What the Microsoft Store lists there, in plain words.
        var headings = page.AdditionalInfo.Select(g => g.Heading).ToList();
        foreach (var heading in (string[])["Published by", "Release date", "Last updated", "Size", "Category", "Type", "Languages", "Publisher info", "Privacy and licence", "Copyright", "Product ID"])
            Assert.Contains(heading, headings);
        foreach (var old in (string[])["Installs as", "This app can", "Additional terms"])
            Assert.DoesNotContain(old, headings);
        Assert.All(headings.Where(h => h.StartsWith("This app can", StringComparison.Ordinal)), h => Assert.Equal("This app can use", h));
        Assert.Equal("Spotify ®", Assert.Single(page.AdditionalInfo.Single(g => g.Heading == "Copyright").Rows).Text);
        Assert.True(Shows(info, "Spotify ®"));
        Assert.True(Shows(info, "9NCBCSZSJRSB"));

        // The licence is a link, like the privacy policy beside it; each opens in the browser.
        var links = info.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible).ToList();
        var license = links.Single(b => NameOf(b) == "License terms");
        license.Command!.Execute(license.CommandParameter);
        Assert.Equal("https://www.spotify.com/legal/end-user-agreement/", opened[^1]);
        Assert.Contains(links, b => NameOf(b) == "Privacy policy");

        // Three columns side by side in a wide window, none running past the page.
        var cells = info.GetVisualDescendants().OfType<ContentPresenter>().Where(c => c.GetVisualParent() is InfoColumns && c.IsEffectivelyVisible && c.Bounds.Height > 0).ToList();
        Assert.True(cells.Select(c => Math.Round(c.Bounds.Left)).Distinct().Count() == 3,
            $"cells start at {string.Join(", ", cells.Select(c => Math.Round(c.Bounds.Left)).Distinct())} in {info.Bounds.Width:0}");
        Assert.All(cells, c => Assert.True(c.Bounds.Right <= info.Bounds.Width + 0.5, $"a cell runs to {c.Bounds.Right:0} in {info.Bounds.Width:0}"));

        // Last of all: Report this app, which opens the feedback form about this app.
        var report = Named<Button>(view, "ReportLink");
        Assert.Equal("Report this app", NameOf(report));
        Assert.True(Top(report, view) > Top(info, view) + info.Bounds.Height - 1);
        Assert.Same(page.ReportCommand, report.Command);
        page.ReportCommand.Execute(null);
    }

    [AvaloniaFact]
    public async Task Related_falls_back_to_category_chart_without_this_app()
    {
        // The Store's website has nothing for it: the top free apps in its first category, without it.
        var store = BrowsingUiTests.ChartsStore();
        using var s = OpenWith(store);
        CatchLinks(s);
        var spotify = Listing("sf-product-spotify.json");
        var (page, view) = await OpenPage(s, spotify);
        await Until(() => page.HasRelated);
        Assert.Contains(store.Requests, u => u.Contains("/api/Reco/GetRelatedProductsList/9NCBCSZSJRSB", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(store.Requests, u => u.Contains("/recommendations/collections/TopFree") && u.Contains("category=Music"));
        Assert.Equal(9, page.Related.Count);
        Assert.DoesNotContain(page.Related, c => c.ProductId == spotify.ProductId);
        Assert.Equal("9NKSQGP7F2NH", page.Related[0].ProductId);

        // Said for what it is: the category's chart, not apps people like alongside this one.
        Assert.Equal("Popular in Music", page.RelatedTitle);
        await Settle(200);
        var row = Named<Control>(view, "RelatedRow");
        Assert.True(row.IsEffectivelyVisible);
        Assert.True(Shows(row, "Popular in Music"));
        Assert.False(Shows(row, "People also like"));
        var tiles = row.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("tile")).ToList();
        Assert.NotEmpty(tiles);
        // A tile opens that app's page.
        tiles[0].Command!.Execute(null);
        await Until(() => s.Vm.CurrentPage is AppDetailsViewModel { ProductId: "9NKSQGP7F2NH" });

        // With the website's own list, that is what shows, still without the app itself.
        var web = BrowsingUiTests.ChartsStore();
        web.Routes["/api/Reco/GetRelatedProductsList/"] = _ => Task.FromResult(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "web-related-whatsapp.json")));
        using var s2 = OpenWith(web);
        CatchLinks(s2);
        var (whatsApp, whatsAppView) = await OpenPage(s2, spotify with { ProductId = "9NKSQGP7F2NH", Title = "WhatsApp", Categories = ["Social"] });
        await Until(() => whatsApp.HasRelated);
        Assert.Equal(["9NBDXK71NK08", "9NBLGGH5L9XT", "9WZDNCRFJ2WL", "9NZTWSQNTD0S", "9NH2GPH4JZS4"], whatsApp.Related.Select(c => c.ProductId));
        Assert.DoesNotContain(web.Requests, u => u.Contains("/recommendations/collections/"));
        Assert.Equal("People also like", whatsApp.RelatedTitle);
        await Settle(200);
        Assert.True(Shows(Named<Control>(whatsAppView, "RelatedRow"), "People also like"));
    }

    [AvaloniaFact]
    public async Task Without_the_websites_list_or_a_category_the_related_row_stays_hidden()
    {
        var store = BrowsingUiTests.ChartsStore();
        using var s = OpenWith(store);
        CatchLinks(s);
        var (page, view) = await OpenPage(s, Listing("sf-product-spotify.json") with { Categories = [] });
        await Until(() => store.Requests.Any(u => u.Contains("/api/Reco/GetRelatedProductsList/9NCBCSZSJRSB", StringComparison.OrdinalIgnoreCase)));
        await Settle(600);

        // Not the whole Store's top free list dressed up as "People also like": nothing.
        Assert.False(page.HasRelated);
        Assert.DoesNotContain(store.Requests, u => u.Contains("/recommendations/collections/TopFree"));
        Assert.False(Named<Control>(view, "RelatedRow").IsEffectivelyVisible);
    }

    [AvaloniaFact]
    public async Task Related_apps_that_failed_are_asked_for_again_when_the_page_is_back_later()
    {
        var clock = new PretendClock();
        var store = BrowsingUiTests.ChartsStore();
        // Neither the website's list nor the category's chart can be had at first.
        const string chart = "/recommendations/collections/TopFree";
        store.Answers[chart] = (System.Net.HttpStatusCode.Forbidden, "");
        var root = BrowsingUiTests.TempRoot();
        var services = new AppServices(new AppPaths(root), new SimulatedPlatform(), http: new DanStore.Core.Store.StoreHttp(store), time: clock);
        services.Settings.Theme = ThemeChoice.Light;
        DanStore.App.App.ApplyTheme(ThemeChoice.Light);
        var vm = new MainViewModel(services);
        var window = new MainWindow { DataContext = vm, Width = 1280, Height = 820 };
        window.Show();
        using var s = new Session(window, vm, services, root);
        CatchLinks(s);
        var spotify = Listing("sf-product-spotify.json");
        var (page, _) = await OpenPage(s, spotify);
        // Another app's page to step away to, with no category of its own to ask about.
        var elsewhere = spotify with { ProductId = "9NKSQGP7F2NH", Title = "WhatsApp", Categories = [] };
        bool ChartAsked() => store.Requests.Any(u => u.Contains("/recommendations/collections/TopFree") && u.Contains("category=Music"));
        await Until(ChartAsked);
        await Settle(500);
        Assert.False(page.HasRelated);

        // Back within 30 seconds: not asked again yet.
        store.Requests.Clear();
        store.Answers.TryRemove(chart, out _);
        s.Vm.NavigateTo(new AppDetailsViewModel(s.Vm, "9NKSQGP7F2NH", null) { Details = elsewhere });
        await Settle(300);
        clock.Now += TimeSpan.FromSeconds(20);
        s.Vm.GoBack();
        await Settle(600);
        Assert.False(ChartAsked());
        Assert.False(page.HasRelated);

        // Back after that: asked again, and the row comes.
        s.Vm.NavigateTo(new AppDetailsViewModel(s.Vm, "9NKSQGP7F2NH", null) { Details = elsewhere });
        await Settle(300);
        clock.Now += TimeSpan.FromSeconds(15);
        s.Vm.GoBack();
        await Until(() => page.HasRelated);
        Assert.Equal("Popular in Music", page.RelatedTitle);
    }

    [AvaloniaFact]
    public async Task Related_apps_from_the_website_are_asked_for_again_when_it_failed_and_there_is_no_category()
    {
        var clock = new PretendClock();
        var store = BrowsingUiTests.ChartsStore();
        var related = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "web-related-whatsapp.json"));
        store.Routes["/GetRelatedProductsList/"] = _ => Task.FromResult(related);
        // The website's list fails at first, and there's no category to fall back to.
        const string website = "/GetRelatedProductsList/";
        store.Answers[website] = (System.Net.HttpStatusCode.Forbidden, "");
        var root = BrowsingUiTests.TempRoot();
        var services = new AppServices(new AppPaths(root), new SimulatedPlatform(), http: new DanStore.Core.Store.StoreHttp(store), time: clock);
        services.Settings.Theme = ThemeChoice.Light;
        DanStore.App.App.ApplyTheme(ThemeChoice.Light);
        var vm = new MainViewModel(services);
        var window = new MainWindow { DataContext = vm, Width = 1280, Height = 820 };
        window.Show();
        using var s = new Session(window, vm, services, root);
        CatchLinks(s);
        var spotify = Listing("sf-product-spotify.json") with { Categories = [] };
        var (page, view) = await OpenPage(s, spotify);
        bool WebsiteAsked() => store.Requests.Any(u => u.Contains("/GetRelatedProductsList/9NCBCSZSJRSB", StringComparison.OrdinalIgnoreCase));
        await Until(WebsiteAsked);
        await Settle(500);
        // A failure, not "nothing to show": hidden for now.
        Assert.False(page.HasRelated);
        Assert.False(Named<Control>(view, "RelatedRow").IsEffectivelyVisible);

        // The website answers again; the page is shown again after more than 30 seconds: asked again, and the row comes.
        store.Answers.TryRemove(website, out _);
        store.Requests.Clear();
        s.Vm.NavigateTo(new AppDetailsViewModel(s.Vm, "9NKSQGP7F2NH", null) { Details = spotify with { ProductId = "9NKSQGP7F2NH", Title = "WhatsApp" } });
        await Settle(300);
        clock.Now += TimeSpan.FromSeconds(35);
        s.Vm.GoBack();
        await Until(() => page.HasRelated);
        Assert.True(WebsiteAsked());
        Assert.Equal("People also like", page.RelatedTitle);
    }

    [AvaloniaFact]
    public async Task Share_copies_the_website_link()
    {
        using var s = Open();
        CatchLinks(s);
        var (page, view) = await OpenPage(s, Listing("sf-product-spotify.json"));
        var share = Named<Button>(view, "ShareButton");
        Assert.True(share.IsEffectivelyVisible);
        Assert.Equal("Share Spotify - Music and Podcasts", NameOf(share));
        Assert.Same(page.ShareCommand, share.Command);

        await page.ShareCommand.ExecuteAsync(null);
        // DanStore's own page for it, which opens in DanStore or offers it to people without it.
        Assert.Equal("https://danstore.kavangi.co.ke/product/9NCBCSZSJRSB", await Avalonia.Input.Platform.ClipboardExtensions.TryGetTextAsync(s.Window.Clipboard!));
        // Said on the button itself for a moment, and to screen readers: no note pops up for it.
        Assert.True(Named<Control>(view, "LinkCopiedMark").IsEffectivelyVisible);
        Assert.Equal("Link copied", s.Vm.PoliteAnnouncement.TrimEnd('\u200B'));
        Assert.Empty(s.Vm.Toasts);
        await Until(() => !page.LinkCopied.IsShown);
        Assert.False(Named<Control>(view, "LinkCopiedMark").IsEffectivelyVisible);
    }

    [AvaloniaFact]
    public async Task Share_and_Copy_product_ID_say_so_when_the_clipboard_refuses()
    {
        using var s = Open();
        CatchLinks(s);
        var (page, view) = await OpenPage(s, Listing("sf-product-spotify.json"));
        // Windows refuses when another app has the clipboard open.
        s.Vm.CopyText = _ => Task.FromException(new System.Runtime.InteropServices.ExternalException("OpenClipboard failed (test)"));

        await page.ShareCommand.ExecuteAsync(null);
        var toast = Assert.Single(s.Vm.Toasts);
        Assert.Equal(ToastKind.Error, toast.Kind);
        Assert.Equal("Couldn't copy the link", toast.Title);
        Assert.False(page.LinkCopied.IsShown);

        // The "…" menu's Copy Product ID does the same.
        var more = view.GetVisualDescendants().OfType<Button>().Single(b => b.Flyout is MenuFlyout && NameOf(b)!.StartsWith("More options"));
        var menu = (MenuFlyout)more.Flyout!;
        menu.ShowAt(more);
        await Settle(100);
        var copyId = menu.Items.OfType<MenuItem>().Single(m => m.Header as string == "Copy Product ID");
        // "Product ID" as the row under Additional information and the site write it; the files in plain words.
        Assert.Contains(menu.Items.OfType<MenuItem>(), m => m.Header as string == "Download the app's files…");
        Assert.DoesNotContain(menu.Items.OfType<MenuItem>(), m => m.Header is string h && h.Contains("installer", StringComparison.OrdinalIgnoreCase));
        Assert.Same(page.CopyProductIdCommand, copyId.Command);
        menu.Hide();
        await page.CopyProductIdCommand.ExecuteAsync(null);
        Assert.Contains(s.Vm.Toasts, t => t is { Kind: ToastKind.Error, Title: "Couldn't copy the Product ID" });
        Assert.DoesNotContain(s.Vm.Toasts, t => t.Kind == ToastKind.Success);

        // And when the clipboard takes it, it says so.
        s.Vm.CopyText = _ => Task.CompletedTask;
        await page.CopyProductIdCommand.ExecuteAsync(null);
        // The menu has closed, so a short note says it. Again and again it's still one note.
        await page.CopyProductIdCommand.ExecuteAsync(null);
        await page.CopyProductIdCommand.ExecuteAsync(null);
        Assert.Single(s.Vm.Toasts, t => t is { Kind: ToastKind.Success, Title: "Product ID copied", HasMessage: false });
    }

    [AvaloniaFact]
    public async Task Additional_information_values_can_be_selected_to_copy()
    {
        using var s = Open();
        CatchLinks(s);
        var (page, view) = await OpenPage(s, Listing("sf-product-spotify.json"));
        var info = Named<Control>(view, "AdditionalInfo");
        await Settle(200);

        var values = info.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).ToList();
        string[] wanted = ["9NCBCSZSJRSB", "Spotify ®", .. page.SizeInfo is { Length: > 0 } size ? [size] : Array.Empty<string>()];
        foreach (var text in wanted)
        {
            var value = Assert.IsType<SelectableTextBlock>(values.Single(t => t.Text == text));
            // Still the quieter colour of a value under its label.
            Assert.True(value.TryFindResource("TextSecondaryBrush", value.ActualThemeVariant, out var secondary));
            Assert.Same(secondary, value.Foreground);
        }
        // Labels stay plain text; links stay links.
        Assert.IsNotType<SelectableTextBlock>(values.First(t => t.Text == "Product ID"));
    }

    [AvaloniaFact]
    public async Task A_licence_link_with_spaces_round_it_is_a_link_and_a_blank_one_is_left_out()
    {
        using var s = Open();
        var opened = CatchLinks(s);
        var spotify = Listing("sf-product-spotify.json");
        var (page, view) = await OpenPage(s, spotify with { LicenseTerms = "  https://example.com/terms \r\n", Website = "   " });

        var terms = page.AdditionalInfo.Single(g => g.Heading == "Privacy and licence").Rows;
        var license = Assert.Single(terms, r => r.Text == "License terms");
        Assert.Equal("https://example.com/terms", license.Url);
        page.OpenLinkCommand.Execute(license);
        Assert.Equal("https://example.com/terms", opened[^1]);
        // A web address that is only spaces is no link at all.
        Assert.DoesNotContain(page.AdditionalInfo.SelectMany(g => g.Rows), r => r.Text == "Publisher website");

        using var s2 = Open();
        CatchLinks(s2);
        var (blank, _) = await OpenPage(s2, spotify with { LicenseTerms = " \n " });
        Assert.DoesNotContain(blank.AdditionalInfo.SelectMany(g => g.Rows), r => r.Text == "License terms");
        Assert.DoesNotContain(blank.AdditionalInfo, g => g.Heading == "License terms");
    }
}
