using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DanStore.App.Platform;
using DanStore.App.Services;
using DanStore.App.ViewModels;
using DanStore.App.Views;
using DanStore.Core.Settings;
using DanStore.Core.Store;

namespace DanStore.UiTests;

/// <summary>
/// DanStore standing in for the Microsoft Store: Store links from Windows,
/// browsers and other apps land on the right page, and Settings says whether
/// DanStore is the app that opens them. Against a pretend Store and desktop,
/// so nothing touches this PC's settings or the network.
/// </summary>
public sealed class StoreLinkUiTests
{
    private const string TerminalFamily = "Microsoft.WindowsTerminal_8wekyb3d8bbwe";
    private const string FamilyLookup = "/products/lookup?alternateId=PackageFamilyName&value=";

    private sealed record Session(MainViewModel Vm, AppServices Services, SimulatedDesktop Desktop, BrowsingUiTests.FakeStore Store) : IDisposable
    {
        public int Activations;
        public void Dispose() => Services.Dispose();
    }

    private static Session Open(BrowsingUiTests.FakeStore? store = null)
    {
        store ??= new BrowsingUiTests.FakeStore();
        var desktop = new SimulatedDesktop();
        var services = new AppServices(new AppPaths(BrowsingUiTests.TempRoot()), new SimulatedPlatform(), desktop, new StoreHttp(store));
        var session = new Session(new MainViewModel(services), services, desktop, store);
        session.Vm.ActivateRequested += () => session.Activations++;
        return session;
    }

    private static async Task Until(Func<bool> condition, int seconds = 30,
        [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(condition))] string what = "")
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException($"Still waiting after {seconds} s for: {what}");
            await Task.Delay(20);
            Dispatcher.UIThread.RunJobs();
        }
    }

    private static string? AppShown(Session s) => (s.Vm.CurrentPage as AppDetailsViewModel)?.ProductId;
    private static string? SearchShown(Session s) => (s.Vm.CurrentPage as SearchViewModel)?.Query;

    [AvaloniaTheory]
    [InlineData("ms-windows-store://pdp/?productid=9WZDNCRFJ3TJ&ocid=Apps_O_WOL&cid=msft_web&referrer=storeforweb&mode=mini", "9WZDNCRFJ3TJ")]
    [InlineData("ms-windows-store://PDP/?ProductId=9wzdncrfj3tj", "9WZDNCRFJ3TJ")]
    [InlineData("ms-windows-store://review/?ProductId=9NKSQGP7F2NH", "9NKSQGP7F2NH")]
    [InlineData("https://apps.microsoft.com/detail/9nksqgp7f2nh?hl=en-US&gl=US", "9NKSQGP7F2NH")]
    [InlineData("https://apps.microsoft.com/store/detail/whatsapp/9NKSQGP7F2NH", "9NKSQGP7F2NH")]
    [InlineData("https://www.microsoft.com/store/apps/9nksqgp7f2nh", "9NKSQGP7F2NH")]
    [InlineData("https://www.microsoft.com/en-us/p/whatsapp/9nksqgp7f2nh", "9NKSQGP7F2NH")]
    // What worked before still does: a bare product ID, or any text carrying one.
    [InlineData("9NKSQGP7F2NH", "9NKSQGP7F2NH")]
    [InlineData("\"https://example.com/share?app=9NKSQGP7F2NH\"", "9NKSQGP7F2NH")]
    // Memberships such as Microsoft 365 Personal.
    [InlineData("ms-windows-store://pdp/?productid=CFQ7TTC0K5BF", "CFQ7TTC0K5BF")]
    [InlineData("https://apps.microsoft.com/detail/cfq7ttc0k5bf?hl=en-US&gl=KE", "CFQ7TTC0K5BF")]
    public void An_app_link_opens_that_apps_page(string link, string productId)
    {
        using var s = Open();
        s.Vm.HandleActivation([link]);
        Assert.Equal(productId, AppShown(s));
        Assert.Equal(1, s.Activations);
    }

    [AvaloniaTheory]
    [InlineData("ms-windows-store://search/?query=photo%20editor", "photo editor")]
    [InlineData("ms-windows-store://publisher/?name=Spotify+AB&ocid=x", "Spotify AB")]
    [InlineData("ms-windows-store://assoc/?Ext=.epub", "epub")]
    [InlineData("ms-windows-store://assoc/?FileExt=.HEIC", "heic")]
    [InlineData("danstore://search/whatsapp", "whatsapp")]
    public void Search_publisher_and_file_type_links_search_the_store(string link, string words)
    {
        using var s = Open();
        s.Vm.HandleActivation([link]);
        Assert.Equal(words, SearchShown(s));
        Assert.Equal(words, s.Vm.SearchText);
    }

    [AvaloniaTheory]
    [InlineData("ms-windows-store://downloadsandupdates", NavItem.Updates)]
    [InlineData("ms-windows-store://updates", NavItem.Updates)]
    [InlineData("ms-windows-store://library", NavItem.Library)]
    [InlineData("ms-windows-store://home", NavItem.Home)]
    [InlineData("ms-windows-store:", NavItem.Home)]
    [InlineData("ms-windows-store://settings", NavItem.Home)]
    [InlineData("ms-windows-store://pdp/?productid=nonsense", NavItem.Home)]
    [InlineData("ms-windows-store:%%%???///", NavItem.Home)]
    public void Page_links_open_that_page_and_any_other_store_link_opens_home(string link, NavItem page)
    {
        using var s = Open();
        // From somewhere else, so landing on Home is seen.
        s.Vm.Navigate(NavItem.Settings);
        s.Vm.HandleActivation([link]);
        Assert.Equal(page, s.Vm.CurrentPage.Nav);
        Assert.Equal(1, s.Activations);
        Assert.Empty(s.Vm.Toasts);
    }

    // The site's "Open in DanStore" and the update toast send these, with or without the
    // trailing slash browsers like to add, in any case.
    [AvaloniaTheory]
    [InlineData("danstore://downloads/", NavItem.Downloads)]
    [InlineData("danstore://downloads", NavItem.Downloads)]
    [InlineData("DANSTORE://Downloads/", NavItem.Downloads)]
    [InlineData("danstore://downloads//", NavItem.Downloads)]
    [InlineData("danstore:downloads", NavItem.Downloads)]
    [InlineData("danstore:/downloads/", NavItem.Downloads)]
    [InlineData("danstore://updates/", NavItem.Updates)]
    [InlineData("danstore://Library/", NavItem.Library)]
    public void Downloads_link_with_trailing_slash_opens_downloads(string link, NavItem page)
    {
        using var s = Open();
        s.Vm.Navigate(NavItem.Settings);
        s.Vm.HandleActivation([link]);
        Assert.Equal(page, s.Vm.CurrentPage.Nav);
        Assert.Equal(1, s.Activations);
    }

    [AvaloniaTheory]
    [InlineData("danstore://app/9NKSQGP7F2NH/", "9NKSQGP7F2NH")]
    [InlineData("DANSTORE://APP/9nksqgp7f2nh", "9NKSQGP7F2NH")]
    [InlineData("danstore:app/9NKSQGP7F2NH", "9NKSQGP7F2NH")]
    // "Open in DanStore" on the website's page for Microsoft 365 Personal.
    [InlineData("danstore://app/CFQ7TTC0K5BF", "CFQ7TTC0K5BF")]
    public void App_links_open_the_app_with_any_slashes_or_case(string link, string productId)
    {
        using var s = Open();
        s.Vm.HandleActivation([link]);
        Assert.Equal(productId, AppShown(s));
    }

    [AvaloniaTheory]
    [InlineData("https://danstore.kavangi.co.ke/product/CFQ7TTC0K5BF", "CFQ7TTC0K5BF")]
    [InlineData("https://apps.microsoft.com/detail/9nksqgp7f2nh", "9NKSQGP7F2NH")]
    [InlineData("CFQ7TTC0KHS0", "CFQ7TTC0KHS0")]
    public void A_link_pasted_into_Install_on_Downloads_opens_the_apps_page(string link, string productId)
    {
        using var s = Open();
        s.Vm.Navigate(NavItem.Downloads);
        s.Vm.Downloads.LinkText = link;
        s.Vm.Downloads.InstallFromLinkCommand.Execute(null);
        Assert.Equal(productId, AppShown(s));
        Assert.Empty(s.Vm.Toasts);
    }

    [AvaloniaFact]
    public async Task A_package_family_link_opens_the_app_the_store_lists_for_it()
    {
        var store = new BrowsingUiTests.FakeStore
        {
            Routes = { [FamilyLookup + TerminalFamily] = _ => Task.FromResult("""{"Products":[{"ProductId":"9N0DX20HK701","LocalizedProperties":[{"ProductTitle":"Windows Terminal"}]}]}""") },
        };
        using var s = Open(store);
        s.Vm.HandleActivation([$"ms-windows-store://pdp/?PFN={TerminalFamily}&ocid=x"]);
        await Until(() => AppShown(s) == "9N0DX20HK701");
        Assert.Contains(store.Requests, r => r.Contains(FamilyLookup + TerminalFamily, StringComparison.Ordinal));
    }

    [AvaloniaFact]
    public void A_package_family_the_update_check_already_matched_opens_without_asking_the_store()
    {
        using var s = Open();
        s.Services.Library.SetProductsForFamilies([new("SpotifyAB.SpotifyMusic_zpdnekdrzrea0", "9NCBCSZSJRSB")]);
        s.Vm.HandleActivation(["ms-windows-store://review/?PFN=SpotifyAB.SpotifyMusic_zpdnekdrzrea0"]);
        Assert.Equal("9NCBCSZSJRSB", AppShown(s));
        Assert.DoesNotContain(s.Store.Requests, r => r.Contains(FamilyLookup, StringComparison.Ordinal));
    }

    [AvaloniaFact]
    public async Task A_package_family_without_a_listing_or_while_offline_searches_for_the_apps_name()
    {
        // The pretend Store has no listing for it.
        using (var s = Open())
        {
            s.Vm.HandleActivation(["ms-windows-store://pdp/?PFN=4DF9E0F8.Netflix_mcm4njqhnhss8"]);
            await Until(() => SearchShown(s) == "Netflix");
        }

        using (var s = Open(new BrowsingUiTests.FakeStore { Online = false }))
        {
            s.Vm.HandleActivation([$"ms-windows-store://pdp/?PFN={TerminalFamily}"]);
            await Until(() => SearchShown(s) == "Microsoft WindowsTerminal");
            Assert.DoesNotContain(s.Vm.Toasts, t => t.Kind == ToastKind.Error);
        }
    }

    // ── Settings ────────────────────────────────────────────────────────

    private static (MainWindow Window, Session Session) OpenSettings()
    {
        var s = Open();
        s.Services.Settings.Theme = ThemeChoice.Light;
        DanStore.App.App.ApplyTheme(ThemeChoice.Light);
        var window = new MainWindow { DataContext = s.Vm, Width = 1280, Height = 820 };
        window.Show();
        s.Vm.Navigate(NavItem.Settings);
        s.Vm.OpenSettings(SettingsSection.Appearance);
        Dispatcher.UIThread.RunJobs();
        return (window, s);
    }

    private static T? Visible<T>(Window window, Func<T, bool> match) where T : Control =>
        window.GetVisualDescendants().OfType<T>().FirstOrDefault(c => c.IsEffectivelyVisible && match(c));

    private const string Offer = "Make links to the Microsoft Store open here. Choose DanStore for them once, in Windows Settings.";
    private const string Chosen = "DanStore opens Microsoft Store links.";

    [AvaloniaFact]
    public async Task Settings_offers_to_choose_danstore_for_store_links_until_windows_says_it_is_chosen()
    {
        var (window, s) = OpenSettings();
        try
        {
            await Until(() => Visible<TextBlock>(window, t => t.Text == "Microsoft Store links") is not null);
            Assert.NotNull(Visible<TextBlock>(window, t => t.Text == Offer));
            var choose = Visible<Button>(window, b => b.Content as string == "Choose in Windows Settings");
            Assert.NotNull(choose);
            Assert.Equal("Choose DanStore for Microsoft Store links in Windows Settings", AccessibilityTests.NameOf(choose));

            choose.Command!.Execute(choose.CommandParameter);
            Assert.Equal(1, s.Desktop.SettingsOpened);
            Assert.Empty(s.Vm.Toasts);

            // Chosen in Windows Settings; coming back to DanStore reads it again.
            s.Desktop.OpensStoreLinks = true;
            s.Vm.SetWindowAway(true);
            s.Vm.SetWindowAway(false);
            await Until(() => Visible<TextBlock>(window, t => t.Text == Chosen) is not null);
            Assert.Null(Visible<TextBlock>(window, t => t.Text == Offer));
            Assert.Null(Visible<Button>(window, b => b.Content as string == "Choose in Windows Settings"));

            // Changed back to the Microsoft Store: Settings offers it again next time its page opens.
            s.Desktop.OpensStoreLinks = false;
            s.Vm.Navigate(NavItem.Home);
            s.Vm.Navigate(NavItem.Settings);
            s.Vm.OpenSettings(SettingsSection.Appearance);
            await Until(() => Visible<TextBlock>(window, t => t.Text == Offer) is not null);
            Assert.NotNull(Visible<Button>(window, b => b.Content as string == "Choose in Windows Settings"));
        }
        finally
        {
            window.Close();
            s.Dispose();
        }
    }

    [AvaloniaFact]
    public void When_windows_settings_wont_open_a_note_says_where_to_choose()
    {
        using var s = Open();
        s.Desktop.CanOpenSettings = false;
        s.Vm.Navigate(NavItem.Settings);
        s.Vm.OpenSettings(SettingsSection.Appearance);
        s.Vm.Settings.ChooseStoreLinkAppCommand.Execute(null);
        var note = Assert.Single(s.Vm.Toasts);
        Assert.Equal(ToastKind.Error, note.Kind);
        Assert.Equal("Couldn't open Windows Settings", note.Title);
        Assert.Contains("Default apps", note.Message);
    }
}
