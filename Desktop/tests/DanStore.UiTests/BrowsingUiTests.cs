using System.Net;
using System.Text;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DanStore.App.Controls;
using DanStore.App.Platform;
using DanStore.App.Services;
using DanStore.App.ViewModels;
using DanStore.App.Views;
using DanStore.Core.Settings;
using DanStore.Core.Store;

namespace DanStore.UiTests;

/// <summary>
/// Fast, smooth browsing against a pretend Store (no network needed): the
/// saved copy offline, cancelling, fetching ahead, placeholders, and the
/// Windows "Animation effects" switch.
/// </summary>
public sealed class BrowsingUiTests
{
    private static readonly string TopFree = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "sf-topfree.json"));

    /// <summary>A pretend Store: answers by URL, can be taken offline, and counts cancelled requests.</summary>
    internal sealed class FakeStore : HttpMessageHandler
    {
        private int _cancelled;
        public volatile bool Online = true;
        public TimeSpan OfflineDelay { get; init; }
        public Dictionary<string, Func<CancellationToken, Task<string>>> Routes { get; } = [];

        /// <summary>Answers other than "200 OK", by URL (the site turning a report down, say).</summary>
        public System.Collections.Concurrent.ConcurrentDictionary<string, (HttpStatusCode Status, string Body)> Answers { get; } = new();
        public System.Collections.Concurrent.ConcurrentQueue<string> Requests { get; } = new();

        /// <summary>What reached it by post (reports from the feedback form), in order.</summary>
        public System.Collections.Concurrent.ConcurrentQueue<string> Posted { get; } = new();
        public int Cancelled => Volatile.Read(ref _cancelled);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var url = request.RequestUri!.ToString();
            Requests.Enqueue(url);
            if (!Online)
            {
                // Like a dropped connection: a moment, then a failure.
                if (OfflineDelay > TimeSpan.Zero) await Task.Delay(OfflineDelay, ct);
                throw new HttpRequestException("No network (test)");
            }
            if (request.Method == HttpMethod.Post && request.Content is not null) Posted.Enqueue(await request.Content.ReadAsStringAsync(ct));
            var answer = Answers.FirstOrDefault(a => url.Contains(a.Key, StringComparison.Ordinal));
            if (answer.Key is not null)
                return new HttpResponseMessage(answer.Value.Status) { Content = new StringContent(answer.Value.Body, Encoding.UTF8, "application/json") };
            var route = Routes.FirstOrDefault(r => url.Contains(r.Key, StringComparison.Ordinal));
            if (route.Value is null) return new HttpResponseMessage(HttpStatusCode.NotFound);
            try
            {
                var body = await route.Value(ct);
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
            }
            catch (OperationCanceledException)
            {
                Interlocked.Increment(ref _cancelled);
                throw;
            }
        }
    }

    internal static FakeStore ChartsStore(bool online = true) => new()
    {
        Online = online,
        OfflineDelay = TimeSpan.FromMilliseconds(300),
        Routes = { ["/recommendations/collections/"] = _ => Task.FromResult(TopFree) },
    };

    internal static string TempRoot() => Path.Combine(Path.GetTempPath(), "danstore-ui-" + Guid.NewGuid().ToString("N")[..8]);

    internal static AppServices Services(string root, FakeStore store) =>
        new(new AppPaths(root), new SimulatedPlatform(), http: new StoreHttp(store));

    private static (MainWindow Window, MainViewModel Vm) Open(AppServices services)
    {
        services.Settings.Theme = ThemeChoice.Light;
        DanStore.App.App.ApplyTheme(services.Settings.Theme);
        var vm = new MainViewModel(services);
        var window = new MainWindow { DataContext = vm, Width = 1280, Height = 820 };
        window.Show();
        return (window, vm);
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

    private static async Task Settle(TimeSpan time)
    {
        var end = DateTime.UtcNow + time;
        while (DateTime.UtcNow < end)
        {
            await Task.Delay(20);
            Dispatcher.UIThread.RunJobs();
        }
    }

    private static HeroItem Hero(string id) =>
        new(new AppCardViewModel(new AppCard(id, "App " + id, "Publisher", null, null, null, "Free", 0, ProductKind.App, null, null, false)), "https://example.invalid/" + id + ".jpg", "Tagline");

    [AvaloniaFact]
    public async Task Home_and_charts_show_the_saved_copy_offline_then_refresh_in_place_when_back_online()
    {
        var root = TempRoot();

        // A first run, online: Home and the Apps charts fill, and are saved.
        using (var first = Services(root, ChartsStore()))
        {
            var vm = new MainViewModel(first);
            vm.Home.OnActivated();
            await Until(() => !vm.Home.IsLoading && vm.Home.Rows.Count == HomeFeed.Rows.Length);
            vm.Navigate(NavItem.Apps);
            await Until(() => !vm.Apps.IsLoading && vm.Apps.Items.Count >= 5);
        }

        // The next start, offline: the saved copy shows straight away, with no placeholders.
        var store = ChartsStore(online: false);
        var services = Services(root, store);
        services.StartHomeFeed();
        var (window, main) = Open(services);
        var home = main.Home;
        home.OnActivated();
        await Until(() => home.Rows.Count == HomeFeed.Rows.Length, 5);
        Assert.True(home.IsLoading, "The saved copy should show while the Store is still being tried.");
        Assert.False(home.ShowRowsSkeleton);

        await Until(() => !home.IsLoading);
        Assert.Null(home.Error);
        Assert.Equal(PageViewModel.OfflineNote, home.StaleNote);
        Assert.Equal(HomeFeed.Rows.Length, home.Rows.Count);

        // Back online: the page asks again and updates in place (same rows, same tiles).
        var row = home.Rows[0];
        var tile = row.Apps[0];
        store.Online = true;
        home.OnNetworkRestored();
        await Until(() => !home.IsLoading && home.StaleNote is null);
        Assert.Same(row, home.Rows[0]);
        Assert.Same(tile, home.Rows[0].Apps[0]);

        // The Apps page works the same way.
        store.Online = false;
        main.Navigate(NavItem.Apps);
        var apps = main.Apps;
        await Until(() => apps.Items.Count >= 5, 5);
        Assert.False(apps.ShowSkeleton);
        await Until(() => !apps.IsLoading);
        Assert.Equal(PageViewModel.OfflineNote, apps.StaleNote);
        store.Online = true;
        apps.TryAgainCommand.Execute(null);
        await Until(() => !apps.IsLoading && apps.StaleNote is null);
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_slow_Home_row_holds_up_none_of_the_others()
    {
        var slow = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var store = new FakeStore
        {
            // Routes are tried in order: the slow row first.
            Routes =
            {
                ["/collections/BestRated?"] = ct => slow.Task.WaitAsync(ct),
                ["/recommendations/collections/"] = _ => Task.FromResult(TopFree),
            },
        };
        using var services = Services(TempRoot(), store);
        var home = new MainViewModel(services).Home;
        home.OnActivated();

        var others = HomeFeed.Rows.Count(r => r.Id != "BestRated");
        await Until(() => home.Rows.Count == others, 10);
        Assert.True(home.IsLoading);
        Assert.DoesNotContain(home.Rows, r => r.CollectionId == "BestRated");

        // When it does come, it takes its own place, not the end.
        slow.SetResult(TopFree);
        await Until(() => home.Rows.Count == HomeFeed.Rows.Length, 10);
        Assert.Equal(HomeFeed.Rows.Select(r => r.Title), home.Rows.Select(r => r.Title));
    }

    [AvaloniaFact]
    public async Task Home_makes_the_rows_in_view_first_and_the_rest_as_they_scroll_in()
    {
        using var services = Services(TempRoot(), ChartsStore());
        var (window, vm) = Open(services);
        var home = vm.Home;
        home.OnActivated();
        await Until(() => home.Rows.Count == HomeFeed.Rows.Length);
        window.UpdateLayout();

        var view = window.GetVisualDescendants().OfType<HomeView>().Single();
        var rows = view.GetVisualDescendants().OfType<ItemsControl>().Single(i => ReferenceEquals(i.ItemsSource, home.Rows));
        Assert.True(rows.GetRealizedContainers().Count() < home.Rows.Count, "Rows below the fold should wait until they scroll in.");

        ((ScrollViewer)view.Content!).ScrollToEnd();
        await Until(() =>
        {
            window.UpdateLayout();
            return rows.ContainerFromIndex(home.Rows.Count - 1) is not null;
        }, 5);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Leaving_a_search_cancels_its_request()
    {
        var store = new FakeStore { Routes = { ["/search?"] = async ct => { await Task.Delay(Timeout.Infinite, ct); return ""; } } };
        var (window, vm) = Open(Services(TempRoot(), store));

        vm.SearchText = "notepad";
        vm.SearchCommand.Execute(null);
        var search = Assert.IsType<SearchViewModel>(vm.CurrentPage);
        await Until(() => store.Requests.Any(r => r.Contains("/search?")));

        vm.Navigate(NavItem.Library);
        await Until(() => store.Cancelled == 1);
        await Until(() => !search.IsLoading);
        Assert.Null(search.Error); // a search given up on isn't an error
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Results_are_fetched_while_the_suggestions_show_but_not_on_a_metered_connection(bool metered)
    {
        var store = ChartsStore();
        store.Routes["/autosuggest?"] = _ => Task.FromResult(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "sf-autosuggest.json")));
        store.Routes["/search?"] = _ => Task.FromResult(TopFree.Replace("\"Cards\"", "\"SearchResults\""));
        var desktop = new SimulatedDesktop { IsMetered = metered };
        var (window, vm) = Open(new AppServices(new AppPaths(TempRoot()), new SimulatedPlatform(), desktop, new StoreHttp(store)));
        int Searches() => store.Requests.Count(r => r.Contains("/search?", StringComparison.Ordinal));
        try
        {
            vm.SearchText = "netflix";
            vm.Suggestions.TextChanged("netflix");
            await Until(() => vm.Suggestions.IsOpen);
            if (!metered) await Until(() => Searches() == 1);
            else
            {
                await Settle(TimeSpan.FromMilliseconds(200));
                Assert.Equal(0, Searches());
            }

            vm.SearchCommand.Execute(null);
            var search = Assert.IsType<SearchViewModel>(vm.CurrentPage);
            await Until(() => search.Results.Count > 0);
            // Asked once either way: Enter used the answer already on its way.
            Assert.Equal(1, Searches());
        }
        finally
        {
            window.Close();
        }
    }

    [Theory]
    [InlineData(ResultsLayout.Tiles)]
    [InlineData(ResultsLayout.List)]
    public void The_first_results_icons_are_fetched_ahead_for_the_view_they_will_show_in(ResultsLayout layout)
    {
        AppCard Card(int i, string? icon) => new($"9N{i:D10}", $"App {i}", null, icon, null, null, "Free", 0, ProductKind.App, null, null, false);
        var page = new SearchPage(
            [Card(0, "https://x/0.png"), Card(1, null), Card(2, ""), .. Enumerable.Range(3, 20).Select(i => Card(i, $"https://x/{i}.png"))],
            null);

        var icons = SearchViewModel.IconsToFetchAhead(page, layout).ToList();

        Assert.Equal(SearchViewModel.IconsAhead(layout), icons.Count);
        Assert.Equal("https://x/0.png", icons[0]);
        Assert.Equal("https://x/3.png", icons[1]);
    }

    [AvaloniaTheory]
    [InlineData("AppTile", ResultsLayout.Tiles)]
    [InlineData("AppListItem", ResultsLayout.List)]
    public void Result_tiles_and_rows_ask_for_icons_at_the_size_fetched_ahead(string template, ResultsLayout layout)
    {
        var card = new AppCardViewModel(new AppCard("9NBLGGH5L9XT", "Instagram", null, "https://x/i.png", null, null, "Free", 0, ProductKind.App, null, null, false));
        Assert.True(Avalonia.Application.Current!.TryFindResource(template, out var found));
        var row = ((Avalonia.Controls.Templates.IDataTemplate)found!).Build(card)!;
        row.DataContext = card;
        var window = new Window { Content = row, Width = 800, Height = 300 };
        window.Show();
        try
        {
            var icon = row.GetVisualDescendants().OfType<AppIcon>().Single();
            Assert.Equal(SearchViewModel.IconWidth(layout), icon.DecodeWidth);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task Resting_on_a_tile_fetches_its_page_ahead_but_passing_over_does_not()
    {
        var fetched = new List<string>();
        var before = Prefetch.Handler;
        Prefetch.Handler = fetched.Add;
        var a = new Button { Content = "A" };
        var b = new Button { Content = "B" };
        Prefetch.SetProductId(a, "9AAAAAAAAAAA");
        Prefetch.SetProductId(b, "9BBBBBBBBBBB");
        var window = new Window { Width = 400, Height = 300, Content = new StackPanel { Children = { a, b } } };
        try
        {
            window.Show();
            a.Focus();
            b.Focus(); // moved on before the pause ended
            await Settle(Prefetch.HoverDelay + TimeSpan.FromMilliseconds(200));
            Assert.Equal(["9BBBBBBBBBBB"], fetched);
        }
        finally
        {
            Prefetch.Handler = before;
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task Icons_shimmer_while_loading_and_fall_back_to_a_plain_app_tile()
    {
        using var services = Services(TempRoot(), new FakeStore { Online = false });
        var loading = new AppIcon { Width = 40, Height = 40, Title = "Paint", Source = "https://example.invalid/icon.png" };
        var noIcon = new AppIcon { Width = 40, Height = 40, Title = "Paint" };
        var nothing = new AppIcon { Width = 40, Height = 40 };
        var window = new Window { Width = 300, Height = 200, Content = new StackPanel { Children = { loading, noIcon, nothing } } };
        window.Show();

        Assert.True(loading.ShowsPlaceholder);
        Assert.False(loading.ShowsInitial);
        Assert.True(noIcon.ShowsInitial);
        Assert.False(noIcon.ShowsPlaceholder);
        Assert.True(nothing.ShowsGlyph);

        await Until(() => loading.State == ImageState.Failed);
        Assert.True(loading.ShowsGlyph);
        Assert.False(loading.ShowsPlaceholder);
        Assert.False(loading.ShowsInitial);
        window.Close();
    }

    [AvaloniaFact]
    public void Reduced_motion_stills_the_shimmer_transitions_and_banners()
    {
        var services = Services(TempRoot(), new FakeStore { Online = false });
        var (window, vm) = Open(services);
        Motion.Attach(window);
        try
        {
            Motion.Set(false);
            var skeleton = new Skeleton { Width = 120, Height = 20 };
            ((Panel)window.Content!).Children.Add(skeleton);
            Dispatcher.UIThread.RunJobs();
            var pages = window.GetVisualDescendants().OfType<PageHost>().Single();
            var home = vm.Home;
            home.Heroes.Add(Hero("9AAAAAAAAAAA"));
            home.Heroes.Add(Hero("9BBBBBBBBBBB"));
            home.OnActivated();

            Assert.True(skeleton.IsAnimated);
            Assert.True(skeleton.IsTicking);
            Assert.True(pages.Animates);
            Assert.True(home.IsRotating);

            Motion.Set(true);
            Assert.Contains(Motion.ReduceMotionClass, window.Classes);
            Assert.False(skeleton.IsAnimated);
            Assert.False(skeleton.IsTicking);
            Assert.False(pages.Animates);
            Assert.False(home.IsRotating);

            Motion.Set(false);
            Assert.DoesNotContain(Motion.ReduceMotionClass, window.Classes);
            Assert.True(skeleton.IsAnimated);
            Assert.True(skeleton.IsTicking);
            Assert.True(pages.Animates);
            Assert.True(home.IsRotating);
        }
        finally
        {
            Motion.Set(false);
            window.Close();
        }
    }

    [AvaloniaFact]
    public void The_banner_holds_still_while_focus_is_inside_it()
    {
        var services = Services(TempRoot(), new FakeStore { Online = false });
        var (window, vm) = Open(services);
        var home = vm.Home;
        home.Heroes.Add(Hero("9AAAAAAAAAAA"));
        home.Heroes.Add(Hero("9BBBBBBBBBBB"));
        home.HeroIndex = 1;
        home.HeroIndex = 0;
        home.OnActivated();
        Dispatcher.UIThread.RunJobs();
        Assert.True(home.IsRotating);

        var view = window.GetVisualDescendants().OfType<HomeView>().Single();
        var banner = view.FindControl<Panel>("HeroArea")!;
        var next = banner.GetVisualDescendants().OfType<Button>().First(b => b.Command == home.NextHeroCommand);
        Assert.True(next.Focus());
        Dispatcher.UIThread.RunJobs();
        Assert.False(home.IsRotating);

        // Using it doesn't take it away: the focused button stays, and still nothing turns by itself.
        next.Command!.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.True(next.IsFocused);
        Assert.False(home.IsRotating);

        window.FindControl<TextBox>("SearchBox")!.Focus();
        Dispatcher.UIThread.RunJobs();
        Assert.True(home.IsRotating);
        window.Close();
    }

    [Theory]
    [InlineData(1.0, 1.0)]
    [InlineData(1.25, 1.25)]
    [InlineData(1.3, 1.5)]
    [InlineData(1.5, 1.5)]
    [InlineData(1.75, 1.75)]
    [InlineData(2.0, 2.0)]
    [InlineData(0.5, 1.0)]
    [InlineData(4.0, 3.0)]
    [InlineData(double.NaN, 1.0)]
    public void Images_are_decoded_for_the_screen_scaling_in_quarter_steps(double scaling, double expected) =>
        Assert.Equal(expected, ImageLoader.QuantizeScale(scaling));

    [Theory]
    [InlineData(64, 1.0, 64)]
    [InlineData(64, 1.5, 96)]
    [InlineData(60, 1.25, 75)]
    [InlineData(388, 2.0, 776)]
    public void Pixel_widths_follow_the_scaling(int width, double scale, int expected) =>
        Assert.Equal(expected, ImageLoader.PixelWidth(width, scale));
}
