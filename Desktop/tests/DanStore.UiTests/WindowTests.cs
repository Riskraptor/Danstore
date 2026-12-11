using Avalonia.Controls;
using Avalonia.Headless;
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
/// Drives the real window: every page opens, live Store data arrives, and the
/// main flows (search, app page, install queue) work. Set DANSTORE_SHOTS to a
/// folder to also save a screenshot of each page.
/// </summary>
public sealed class WindowTests
{
    private static readonly string? ShotsFolder = Environment.GetEnvironmentVariable("DANSTORE_SHOTS");

    private static (MainWindow Window, MainViewModel Vm, AppServices Services) Open(string theme = "Light", StoreHttp? http = null)
    {
        var root = Path.Combine(Path.GetTempPath(), "danstore-ui-" + Guid.NewGuid().ToString("N")[..8]);
        var services = new AppServices(new AppPaths(root), new SimulatedPlatform(), http: http);
        services.Settings.Theme = theme == "Dark" ? ThemeChoice.Dark : ThemeChoice.Light;
        // These pages are about what's shown: updates found for the simulated apps are listed, not downloaded.
        services.Settings.InstallUpdatesAutomatically = false;
        DanStore.App.App.ApplyTheme(services.Settings.Theme);
        var vm = new MainViewModel(services);
        var window = new MainWindow { DataContext = vm, Width = 1280, Height = 820 };
        window.Show();
        return (window, vm, services);
    }

    private static async Task Until(Func<bool> condition, int seconds = 45,
        [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(condition))] string what = "")
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException($"Still waiting after {seconds} s for: {what}");
            await Task.Delay(100);
            Dispatcher.UIThread.RunJobs();
        }
    }

    [AvaloniaFact]
    public async Task Check_this_pc_finds_and_fixes_a_turned_off_firewall()
    {
        var root = Path.Combine(Path.GetTempPath(), "danstore-ui-" + Guid.NewGuid().ToString("N")[..8]);
        var platform = new SimulatedPlatform();
        platform.TurnedOff.Add(DanStore.Core.Platform.WindowsFix.Firewall);
        var services = new AppServices(new AppPaths(root), platform);
        var vm = new MainViewModel(services);
        var window = new MainWindow { DataContext = vm, Width = 1280, Height = 820 };
        window.Show();
        vm.Navigate(NavItem.Settings);
        vm.OpenSettings(SettingsSection.Troubleshooting);
        var settings = vm.Settings;

        await settings.RunCheckCommand.ExecuteAsync(null);
        await Until(() => !settings.IsChecking);
        Assert.Contains(settings.CheckItems, r => r.IsProblem && r.Title == "Windows Firewall service");
        Assert.True(settings.CanRepair);
        await Shot(window, "settings-check", 800);

        await settings.RepairCommand.ExecuteAsync(null);
        await Until(() => !settings.IsRepairing && !settings.IsChecking);
        Assert.DoesNotContain(settings.CheckItems, r => r.Title == "Windows Firewall service" && !r.IsOk);
        Assert.Empty(platform.TurnedOff);
        window.Close();
    }

    /// <summary>Lets images arrive and animations settle, then saves a frame.</summary>
    private static async Task Shot(Window window, string name, int settleMs = 2500)
    {
        var end = DateTime.UtcNow.AddMilliseconds(settleMs);
        while (DateTime.UtcNow < end)
        {
            await Task.Delay(100);
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        }
        if (ShotsFolder is null) return;
        Directory.CreateDirectory(ShotsFolder);
        window.CaptureRenderedFrame()?.Save(Path.Combine(ShotsFolder, name + ".png"));
    }

    /// <summary>
    /// Every Store request a window makes: when it started, and how and when
    /// it ended. A page that is slow to fill can then say which request held it up.
    /// </summary>
    private sealed class RequestLog() : DelegatingHandler(StoreHttp.CreateHandler())
    {
        private sealed class Entry(string url)
        {
            public string Url { get; } = url;
            public DateTime Started { get; } = DateTime.UtcNow;
            public DateTime? Ended { get; set; }
            public string Outcome { get; set; } = "";
        }

        private readonly List<Entry> _entries = [];

        /// <summary>When the last page was ready (or the log began): a slow page's requests are the ones after it.</summary>
        public DateTime Mark { get; set; } = DateTime.UtcNow;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var entry = new Entry(request.RequestUri?.ToString() ?? "?");
            lock (_entries) _entries.Add(entry);
            try
            {
                var response = await base.SendAsync(request, ct);
                entry.Outcome = $"HTTP {(int)response.StatusCode}";
                return response;
            }
            catch (Exception ex)
            {
                entry.Outcome = ex is TaskCanceledException ? "gave up (timed out or cancelled)" : $"{ex.GetType().Name}: {ex.Message}";
                throw;
            }
            finally
            {
                entry.Ended = DateTime.UtcNow;
            }
        }

        /// <summary>
        /// The requests since <see cref="Mark"/>, including any that went out (or failed)
        /// before the wait began, as a page's first requests do: those still waiting,
        /// those that failed, and the slowest that finished.
        /// </summary>
        public string Describe()
        {
            Entry[] all;
            lock (_entries) all = [.. _entries.Where(e => e.Started >= Mark || e.Ended is null || e.Ended >= Mark)];
            var now = DateTime.UtcNow;
            static string List(string title, IEnumerable<string> lines) =>
                lines.Any() ? $"{Environment.NewLine}{title}:{Environment.NewLine}{string.Join(Environment.NewLine, lines)}" : "";
            var waiting = all.Where(e => e.Ended is null).OrderBy(e => e.Started)
                .Select(e => $"  still waiting after {(now - e.Started).TotalSeconds:0} s: {e.Url}");
            var failed = all.Where(e => e.Ended is not null && !e.Outcome.StartsWith("HTTP 2", StringComparison.Ordinal)).OrderBy(e => e.Started)
                .Select(e => $"  after {(e.Ended!.Value - e.Started).TotalSeconds:0.0} s, {e.Outcome}: {e.Url}");
            var slowest = all.Where(e => e.Ended is not null).OrderByDescending(e => e.Ended - e.Started).Take(5)
                .Select(e => $"  {(e.Ended!.Value - e.Started).TotalSeconds:0.0} s, {e.Outcome}: {e.Url}");
            return $"{all.Length} Store requests since the last page was ready ({(now - Mark).TotalSeconds:0} s ago)."
                + (waiting.Any() ? List("Waiting", waiting) : " None still waiting.")
                + List("Failed", failed)
                + List("Slowest that finished", slowest);
        }
    }

    /// <summary>
    /// How long each page may take to fill from the live Store. One request
    /// may wait the Store client's full 45 s and then be asked again (StoreHttp),
    /// so a page gets room for that, on its own: time another page took
    /// doesn't count against it.
    /// </summary>
    private const int PageBudget = 100;

    /// <summary>
    /// Waits for <paramref name="page"/> to be <paramref name="ready"/>; if it
    /// isn't in time, the failure names the page, says what it shows and
    /// lists the requests that were slow or still waiting.
    /// </summary>
    private static async Task OnPage(string page, Func<bool> ready, Func<string> shows, RequestLog log,
        [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(ready))] string what = "")
    {
        try
        {
            await Until(ready, PageBudget, what);
        }
        catch (TimeoutException)
        {
            throw new TimeoutException($"The {page} page wasn't ready after {PageBudget} s (waiting for: {what}). It shows: {shows()}."
                + Environment.NewLine + log.Describe());
        }
        log.Mark = DateTime.UtcNow;
    }

    private static string State(PageViewModel page) => $"loading {page.IsLoading}, error \"{page.Error}\"";

    [AvaloniaFact]
    public async Task Every_page_opens_with_live_data()
    {
        var log = new RequestLog();
        var (window, vm, services) = Open(http: new StoreHttp(log));
        await vm.StartAsync([]);

        await OnPage("Home", () => vm.Home.Rows.Count >= 3 && vm.Home.HasHero,
            () => $"{vm.Home.Rows.Count} rows, hero {vm.Home.HasHero}, {State(vm.Home)}", log);
        await Shot(window, "01-home");

        vm.Navigate(NavItem.Apps);
        await OnPage("Apps", () => vm.Apps.Items.Count > 10, () => $"{vm.Apps.Items.Count} apps, {State(vm.Apps)}", log);
        await Shot(window, "02-apps");

        vm.Navigate(NavItem.Games);
        await OnPage("Games", () => vm.Games.Items.Count > 10, () => $"{vm.Games.Items.Count} games, {State(vm.Games)}", log);
        await Shot(window, "03-games");

        vm.SearchText = "whatsapp";
        vm.SearchCommand.Execute(null);
        var search = Assert.IsType<SearchViewModel>(vm.CurrentPage);
        await OnPage("Search", () => search.Results.Count > 0, () => $"{search.Results.Count} results, {State(search)}", log);
        Assert.Contains(search.Results, r => r.ProductId == "9NKSQGP7F2NH");
        await Shot(window, "04-search");

        vm.OpenApp("9NCBCSZSJRSB");
        var details = Assert.IsType<AppDetailsViewModel>(vm.CurrentPage);
        await OnPage("Spotify", () => details.HasDetails, () => State(details), log);
        Assert.True(details.IsInstalled, "Spotify is on the simulated PC, so the page should say so.");
        await Shot(window, "05-app-installed", 4000);

        vm.OpenApp("9N0DX20HK701");
        var terminal = Assert.IsType<AppDetailsViewModel>(vm.CurrentPage);
        await OnPage("Windows Terminal", () => terminal.HasDetails, () => State(terminal), log);
        await Shot(window, "06-app-terminal", 4000);

        vm.Navigate(NavItem.Library);
        await OnPage("Library", () => vm.Library.Items.Count > 5, () => $"{vm.Library.Items.Count} apps, {State(vm.Library)}", log);
        await Shot(window, "07-library");

        vm.Navigate(NavItem.Updates);
        await OnPage("Updates", () => !services.State.IsCheckingUpdates && services.State.LastChecked is not null,
            () => $"checking {services.State.IsCheckingUpdates}, last checked {services.State.LastChecked?.ToString() ?? "never"}", log);
        await Shot(window, "08-updates");

        vm.Navigate(NavItem.Settings);
        await Shot(window, "09-settings", 800);

        vm.NavigateTo(new PackViewModel(vm, HomeViewModel.Packs[0]));
        var pack = Assert.IsType<PackViewModel>(vm.CurrentPage);
        await OnPage("Starter pack", () => pack.Apps.Count >= 4, () => $"{pack.Apps.Count} apps, {State(pack)}", log);
        await Shot(window, "10-pack");

        // Back walks the trail of pages.
        vm.GoBack();
        Assert.Same(vm.Settings, vm.CurrentPage);
        window.Close();
    }

    /// <summary>
    /// The app page in its other layouts: a narrow window (one column, then the
    /// compact bar once scrolled), the foot of a wide page, and the panel tinted
    /// with an app's colour in both themes. The live listings' colour is plain
    /// white, so the tint is simulated: WhatsApp's green, set on the loaded page.
    /// </summary>
    [AvaloniaFact]
    public async Task App_page_narrow_scrolled_and_tinted()
    {
        var log = new RequestLog();
        var (window, vm, _) = Open(http: new StoreHttp(log));
        try
        {
            await vm.StartAsync([]);

            vm.OpenApp("9NKSQGP7F2NH");
            var page = Assert.IsType<AppDetailsViewModel>(vm.CurrentPage);
            await OnPage("WhatsApp", () => page.HasDetails, () => State(page), log);
            var view = window.GetVisualDescendants().OfType<AppDetailsView>().First(v => ReferenceEquals(v.DataContext, page));
            var scroller = view.FindControl<ScrollViewer>("PageScroller")!;

            // Wide (the window's usual 1280): the panel pinned at the left; then the foot of the page.
            await OnPage("WhatsApp (related apps)", () => page.IsPanelPinned && page.HasRelated, () => State(page), log);
            await Shot(window, "15-app-wide", 3000);
            scroller.Offset = new Avalonia.Vector(0, scroller.Extent.Height);
            await Shot(window, "16-app-wide-foot", 2500);
            scroller.Offset = default;

            // Narrow: one column, the panel at its head.
            window.Width = 900;
            await Until(() => !page.IsPanelPinned);
            await Shot(window, "17-app-narrow", 3000);
            scroller.Offset = new Avalonia.Vector(0, 1100);
            await Until(() => page.ShowCompactBar);
            await Shot(window, "18-app-narrow-scrolled", 1500);
            scroller.Offset = default;

            // Tinted (simulated): the listing given WhatsApp's green.
            window.Width = 1280;
            var listing = page.Details!;
            page.Details = listing with { BackgroundColor = "#25D366" };
            await Until(() => page.IsPanelPinned && page.UsesTint);
            await Shot(window, "19-app-tinted-simulated", 2000);

            DanStore.App.App.ApplyTheme(ThemeChoice.Dark);
            await Shot(window, "20-app-tinted-dark-simulated", 2000);

            page.Details = listing;
            await Until(() => !page.UsesTint);
            await Shot(window, "21-app-dark", 3000);
        }
        finally
        {
            // Back to the light theme even when a step fails, so the tests after this one aren't left dark.
            DanStore.App.App.ApplyTheme(ThemeChoice.Light);
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task Installing_an_app_downloads_verifies_and_records_it()
    {
        var log = new RequestLog();
        var (window, vm, services) = Open("Dark", new StoreHttp(log));
        try
        {
            await vm.StartAsync([]);

            // A small, real Store package: VP9 Video Extensions is a couple of MB.
            vm.OpenApp("9N4D0MSMP0PT");
            var details = Assert.IsType<AppDetailsViewModel>(vm.CurrentPage);
            await OnPage("VP9 Video Extensions", () => details.HasDetails, () => State(details), log);
            Assert.False(details.IsInstalled);

            details.PrimaryCommand.Execute(null);
            // Held here: the page lets go of the job once it finishes, which on a
            // fast connection can be before the screenshots below are taken.
            var job = details.Job;
            Assert.NotNull(job);
            await Shot(window, "11-installing-dark", 2500);

            vm.Navigate(NavItem.Downloads);
            await Shot(window, "12-downloads-dark", 1500);

            await Until(() => job.IsFinished, 240);
            Assert.True(job.IsCompleted, job.Error);
            Assert.NotNull(services.Library.Find("9N4D0MSMP0PT"));
            await Until(() => services.State.FindProduct("9N4D0MSMP0PT") is not null);
            await Shot(window, "13-downloads-done-dark", 1200);

            vm.Navigate(NavItem.Home);
            await OnPage("Home", () => vm.Home.Rows.Count >= 3, () => $"{vm.Home.Rows.Count} rows, {State(vm.Home)}", log);
            await Shot(window, "14-home-dark");
        }
        finally
        {
            // It opened dark: back to light even when a step fails, so the tests after this one aren't left dark.
            DanStore.App.App.ApplyTheme(ThemeChoice.Light);
            window.Close();
        }
    }
}
