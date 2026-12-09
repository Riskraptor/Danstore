using System.Collections.Concurrent;
using System.Net;
using System.Reflection;
using System.Text;
using DanStore.Core.Platform;
using DanStore.Core.Serialization;
using DanStore.Core.Store;

namespace DanStore.Tests;

/// <summary>The saved-answers cache, suggestions and the quick lookups Home and search use.</summary>
public sealed class BrowsingTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "danstore-browse-" + Guid.NewGuid().ToString("N"));
    private DateTime _now = new(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (DirectoryNotFoundException) { }
    }

    private static string Fixture(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));

    private ResponseCache Cache(long maxBytes = 12 * 1024 * 1024) =>
        new(_dir, TimeSpan.FromHours(3), TimeSpan.FromDays(21), maxBytes, () => _now);

    private static AppCollection Sample(string id = "TopFree", int count = 3) =>
        new(id, "Top free apps", Enumerable.Range(1, count).Select(i => new AppCard(
            $"9NAPP{i:0000000}", $"App {i}", "Contoso", $"https://img.example/{i}.png", 4.5, "1K", "Free", 0m,
            i % 2 == 0 ? ProductKind.Game : ProductKind.App, "Utilities", null, i == 3)).ToList());

    // ── ResponseCache ──

    [Fact]
    public void Cache_round_trips_a_chart_exactly()
    {
        var cache = Cache();
        var chart = Sample();
        cache.Write("chart", chart, CacheJson.Default.AppCollection);

        var read = cache.Read("chart", CacheJson.Default.AppCollection);

        Assert.NotNull(read);
        Assert.True(read.IsFresh);
        Assert.Equal(_now, read.SavedUtc);
        Assert.Equal(chart.Id, read.Value.Id);
        Assert.Equal(chart.Title, read.Value.Title);
        Assert.Equal(chart.Apps, read.Value.Apps);
    }

    [Fact]
    public void Cache_round_trips_summaries()
    {
        var cache = Cache();
        List<ProductSummary> list = [new("9WZDNCRFJ3TJ", "Netflix", "Netflix, Inc.", "https://i/1", null, ProductKind.App, "Entertainment", false),
            new("XP8BT8DW290MPQ", "Discord", null, null, "https://h/2", ProductKind.Game, null, true)];
        cache.Write("s", list, CacheJson.Default.ListProductSummary);

        Assert.Equal(list, cache.Read("s", CacheJson.Default.ListProductSummary)?.Value);
    }

    [Fact]
    public void Cache_entries_go_stale_then_expire()
    {
        var cache = Cache();
        cache.Write("chart", Sample(), CacheJson.Default.AppCollection);

        _now += TimeSpan.FromHours(2);
        Assert.True(cache.Read("chart", CacheJson.Default.AppCollection)?.IsFresh);

        _now += TimeSpan.FromHours(2);
        var stale = cache.Read("chart", CacheJson.Default.AppCollection);
        Assert.NotNull(stale);
        Assert.False(stale.IsFresh);

        _now += TimeSpan.FromDays(22);
        Assert.Null(cache.Read("chart", CacheJson.Default.AppCollection));
        Assert.False(File.Exists(cache.PathFor("chart")));
    }

    [Fact]
    public void Cache_saved_in_the_future_reads_as_stale()
    {
        var cache = Cache();
        cache.Write("chart", Sample(), CacheJson.Default.AppCollection);
        _now -= TimeSpan.FromHours(1);

        Assert.False(cache.Read("chart", CacheJson.Default.AppCollection)?.IsFresh);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("{\"key\":\"chart\",\"savedUtc\":\"2026-12-01T12:00:00Z\",\"value\":{\"id\":5")]
    [InlineData("{\"key\":\"chart\",\"value\":{\"id\":\"x\",\"title\":\"t\",\"apps\":[]}}")]
    [InlineData("[1,2,3]")]
    public void Cache_drops_files_it_cant_read(string content)
    {
        var cache = Cache();
        Directory.CreateDirectory(_dir);
        File.WriteAllText(cache.PathFor("chart"), content);

        Assert.Null(cache.Read("chart", CacheJson.Default.AppCollection));
        Assert.False(File.Exists(cache.PathFor("chart")));
    }

    [Fact]
    public void Cache_ignores_an_entry_saved_under_another_key()
    {
        var cache = Cache();
        cache.Write("other", Sample(), CacheJson.Default.AppCollection);
        File.Move(cache.PathFor("other"), cache.PathFor("chart"));

        Assert.Null(cache.Read("chart", CacheJson.Default.AppCollection));
    }

    [Fact]
    public void Cache_overwrites_and_leaves_no_temporary_files()
    {
        var cache = Cache();
        cache.Write("chart", Sample(count: 2), CacheJson.Default.AppCollection);
        cache.Write("chart", Sample(count: 5), CacheJson.Default.AppCollection);

        Assert.Equal(5, cache.Read("chart", CacheJson.Default.AppCollection)?.Value.Apps.Count);
        Assert.Single(Directory.GetFiles(_dir));
    }

    [Fact]
    public void Cache_trim_keeps_the_newest_entries_under_the_size_cap()
    {
        var probe = Cache();
        probe.Write("probe", Sample(count: 10), CacheJson.Default.AppCollection);
        var entrySize = new FileInfo(probe.PathFor("probe")).Length;
        probe.Clear();

        var cache = Cache(maxBytes: entrySize * 3 + entrySize / 2);
        for (var i = 0; i < 6; i++)
        {
            cache.Write($"chart{i}", Sample(count: 10), CacheJson.Default.AppCollection);
            _now += TimeSpan.FromMinutes(1);
        }
        cache.Trim();

        Assert.Equal(3, Directory.GetFiles(_dir).Length);
        Assert.Null(cache.Read("chart0", CacheJson.Default.AppCollection));
        Assert.Null(cache.Read("chart2", CacheJson.Default.AppCollection));
        Assert.NotNull(cache.Read("chart3", CacheJson.Default.AppCollection));
        Assert.NotNull(cache.Read("chart5", CacheJson.Default.AppCollection));
    }

    [Fact]
    public void Cache_trim_drops_expired_entries_and_old_leftovers()
    {
        var cache = Cache();
        cache.Write("old", Sample(), CacheJson.Default.AppCollection);
        var leftover = cache.PathFor("x") + ".abc.tmp";
        File.WriteAllText(leftover, "partial");
        File.SetLastWriteTimeUtc(leftover, _now - TimeSpan.FromHours(2));
        _now += TimeSpan.FromDays(30);
        cache.Write("new", Sample(), CacheJson.Default.AppCollection);

        cache.Trim();

        Assert.Equal([cache.PathFor("new")], Directory.GetFiles(_dir));
    }

    [Fact]
    public void Cache_clear_reports_bytes_freed()
    {
        var cache = Cache();
        cache.Write("a", Sample(), CacheJson.Default.AppCollection);
        cache.Write("b", Sample(), CacheJson.Default.AppCollection);
        var size = Directory.GetFiles(_dir).Sum(f => new FileInfo(f).Length);

        Assert.Equal(size, cache.Clear());
        Assert.Empty(Directory.GetFiles(_dir));
        Assert.Null(cache.Read("a", CacheJson.Default.AppCollection));
    }

    [Fact]
    public void Cache_never_throws_when_the_folder_cant_be_made()
    {
        var blocker = Path.Combine(Path.GetTempPath(), "danstore-blocker-" + Guid.NewGuid().ToString("N"));
        File.WriteAllText(blocker, "a file where the folder should be");
        try
        {
            var cache = new ResponseCache(Path.Combine(blocker, "Cache"));
            cache.Write("chart", Sample(), CacheJson.Default.AppCollection);
            Assert.Null(cache.Read("chart", CacheJson.Default.AppCollection));
            Assert.Equal(0, cache.Clear());
        }
        finally
        {
            File.Delete(blocker);
        }
    }

    // ── Parsing ──

    [Fact]
    public void Suggestions_read_apps_and_search_terms()
    {
        var suggestions = StorefrontClient.ParseSuggestions(Fixture("sf-autosuggest.json"));

        Assert.Equal(["spotify", "spot", "spotify for podcasters"], suggestions.Terms);
        Assert.Equal(5, suggestions.Apps.Count);
        var spotify = Assert.Single(suggestions.Apps, a => a.ProductId == "9NCBCSZSJRSB");
        Assert.Equal("Spotify - Music and Podcasts", spotify.Title);
        Assert.Equal("App", spotify.Subtitle);
        Assert.Equal(ProductKind.App, spotify.Kind);
        Assert.Equal(ProductKind.Game, suggestions.Apps[0].Kind);
        Assert.All(suggestions.Apps, a => Assert.StartsWith("https://", a.IconUrl));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("{\"Payload\":{}}")]
    [InlineData("{\"Payload\":{\"AssetSuggestions\":[{\"Title\":\"no id\"}],\"SearchSuggestions\":[]}}")]
    public void Suggestions_tolerate_empty_answers(string? json) =>
        Assert.True(StorefrontClient.ParseSuggestions(json).IsEmpty);

    [Fact]
    public void Product_page_keeps_screenshot_sizes()
    {
        var details = StorefrontClient.ParseProduct(Fixture("sf-product.json"));

        Assert.NotNull(details);
        Assert.NotEmpty(details.ScreenshotImages);
        Assert.Equal(details.Screenshots, details.ScreenshotImages.Select(i => i.Url));
        Assert.All(details.ScreenshotImages, i =>
        {
            Assert.Equal(1732, i.Width);
            Assert.Equal(980, i.Height);
        });
    }

    // ── StoreService ──

    [Fact]
    public async Task Charts_are_saved_and_read_back_for_the_next_start()
    {
        var server = new FakeStore();
        server.Routes["/recommendations/collections/"] = _ => (HttpStatusCode.OK, Fixture("sf-topfree.json"));
        var store = Store(server);

        var fresh = await store.GetCollectionAsync("TopFree", ProductKind.App, 24, CancellationToken.None);
        var cached = await store.CachedCollectionAsync("TopFree", ProductKind.App, 24);

        Assert.NotNull(cached);
        Assert.True(cached.IsFresh);
        Assert.Equal(fresh.Apps, cached.Value.Apps);
        Assert.Null(await store.CachedCollectionAsync("TopFree", ProductKind.Game, 24));
        Assert.Null(await store.CachedCollectionAsync("TopFree", ProductKind.App, 60));
    }

    [Fact]
    public async Task Summaries_ask_the_catalog_once_and_desktop_apps_in_parallel()
    {
        var server = new FakeStore { Delay = TimeSpan.FromMilliseconds(150) };
        server.Routes["displaycatalog.mp.microsoft.com/v7.0/products?"] = _ => (HttpStatusCode.OK, Fixture("dcat-pfn.json"));
        server.Routes["/v9.0/products/XP"] = DesktopProduct;
        var store = Store(server);
        string[] ids = ["9N0DX20HK701", "XP89DCGQ3K6VLD", "XPDC2RH70K22MN", "XP8BT8DW290MPQ", "XPFFTQ037JWMHS"];

        var summaries = await store.GetSummariesAsync(ids, CancellationToken.None);

        Assert.Equal(ids, summaries.Select(s => s.ProductId));
        Assert.Equal("Windows Terminal", summaries[0].Title);
        Assert.Equal(1, server.Count("displaycatalog"));
        Assert.Equal(4, server.Count("/v9.0/products/XP"));
        Assert.True(server.MaxInFlight >= 4, $"desktop lookups ran {server.MaxInFlight} at a time");

        var cached = await store.CachedSummariesAsync(ids);
        Assert.Equal(summaries, cached?.Value);
    }

    [Fact]
    public async Task Summaries_keep_last_times_answer_for_apps_that_dont_answer_now()
    {
        var server = new FakeStore();
        server.Routes["displaycatalog"] = _ => (HttpStatusCode.OK, Fixture("dcat-pfn.json"));
        server.Routes["/v9.0/products/XP"] = DesktopProduct;
        var store = Store(server);
        string[] ids = ["9N0DX20HK701", "XP89DCGQ3K6VLD"];
        await store.GetSummariesAsync(ids, CancellationToken.None);

        server.Routes["/v9.0/products/XP"] = _ => (HttpStatusCode.Forbidden, "");
        var second = await store.GetSummariesAsync(ids, CancellationToken.None);

        Assert.Equal(ids, second.Select(s => s.ProductId));
    }

    [Fact]
    public async Task Summaries_fail_only_when_nothing_answers()
    {
        var server = new FakeStore();
        server.Routes["displaycatalog"] = _ => (HttpStatusCode.Forbidden, "");
        server.Routes["/v9.0/products/XP"] = _ => (HttpStatusCode.Forbidden, "");
        var store = Store(server);

        await Assert.ThrowsAsync<StoreServiceException>(() => store.GetSummariesAsync(["9N0DX20HK701", "XP89DCGQ3K6VLD"], CancellationToken.None));
    }

    [Fact]
    public async Task Suggestions_come_from_the_store()
    {
        var server = new FakeStore();
        server.Routes["/autosuggest?"] = _ => (HttpStatusCode.OK, Fixture("sf-autosuggest.json"));
        var store = Store(server);

        var suggestions = await store.SuggestAsync("  spot ", CancellationToken.None);

        Assert.Equal(5, suggestions.Apps.Count);
        Assert.Contains("prefix=spot&", server.Requests.Single() + "&");
        Assert.Equal(0, server.Count("/search?"));
    }

    [Fact]
    public async Task Suggestions_fall_back_to_the_first_search_results()
    {
        var server = new FakeStore();
        server.Routes["/autosuggest?"] = _ => (HttpStatusCode.OK, "{\"Payload\":{\"AssetSuggestions\":[],\"SearchSuggestions\":[\"notepad\"]}}");
        server.Routes["/search?"] = _ => (HttpStatusCode.OK, Fixture("sf-topfree.json").Replace("\"Cards\"", "\"SearchResults\""));
        var store = Store(server);

        var suggestions = await store.SuggestAsync("note", CancellationToken.None);

        Assert.Equal(5, suggestions.Apps.Count);
        Assert.Equal(["notepad"], suggestions.Terms);
    }

    [Fact]
    public async Task Results_fetched_ahead_are_shown_without_asking_again()
    {
        var server = new FakeStore();
        server.Routes["/search?"] = _ => (HttpStatusCode.OK, Fixture("sf-topfree.json").Replace("\"Cards\"", "\"SearchResults\""));
        var store = Store(server);

        var ahead = store.SearchAhead("netflix");
        Assert.Same(ahead, store.SearchAhead(" NETFLIX "));
        Assert.Null(store.SearchAhead("   "));
        var page = await store.SearchAsync(" Netflix ", null, CancellationToken.None);
        // The suggestions' own look at the results uses it too.
        await store.SuggestAsync("netflix", CancellationToken.None);

        Assert.NotEmpty(page.Results);
        Assert.Equal(1, server.Count("/search?"));
        // Later pages, and other words, are asked for as usual.
        await store.SearchAsync("netflix", "cursor-2", CancellationToken.None);
        await store.SearchAsync("spotify", null, CancellationToken.None);
        Assert.Equal(3, server.Count("/search?"));
    }

    [Fact]
    public async Task A_search_ahead_that_failed_is_asked_again()
    {
        var server = new FakeStore();
        var answers = 0;
        server.Routes["/search?"] = _ => Interlocked.Increment(ref answers) == 1
            ? (HttpStatusCode.Forbidden, "")
            : (HttpStatusCode.OK, Fixture("sf-topfree.json").Replace("\"Cards\"", "\"SearchResults\""));
        var store = Store(server);

        _ = store.SearchAhead("netflix");
        var page = await store.SearchAsync("netflix", null, CancellationToken.None);

        Assert.NotEmpty(page.Results);
        Assert.True(server.Count("/search?") >= 2);
    }

    [Fact]
    public async Task Waiting_for_a_search_ahead_can_be_cancelled()
    {
        var server = new FakeStore { Delay = TimeSpan.FromSeconds(30) };
        server.Routes["/search?"] = _ => (HttpStatusCode.OK, Fixture("sf-topfree.json").Replace("\"Cards\"", "\"SearchResults\""));
        var store = Store(server);
        _ = store.SearchAhead("netflix");
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.SearchAsync("netflix", null, cts.Token));
    }

    [Fact]
    public async Task Suggestions_for_nothing_ask_nothing()
    {
        var server = new FakeStore();
        Assert.True((await Store(server).SuggestAsync("   ", CancellationToken.None)).IsEmpty);
        Assert.Empty(server.Requests);
    }

    [Fact]
    public async Task Suggestions_stop_when_cancelled()
    {
        var server = new FakeStore { Delay = TimeSpan.FromSeconds(30) };
        server.Routes["/autosuggest?"] = _ => (HttpStatusCode.OK, Fixture("sf-autosuggest.json"));
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Store(server).SuggestAsync("spot", cts.Token));
    }

    private (HttpStatusCode, string) DesktopProduct(Uri uri)
    {
        var id = uri.AbsolutePath[(uri.AbsolutePath.LastIndexOf('/') + 1)..];
        return (HttpStatusCode.OK, Fixture("sf-product.json").Replace("9N0DX20HK701", id).Replace("Windows Terminal", "App " + id));
    }

    private StoreService Store(FakeStore server) =>
        new(new StoreHttp(server), NoPlatform.Create(), () => StoreMarket.UnitedStates) { Cache = Cache() };

    /// <summary>Answers by the first route whose text the URL contains; anything else is 404.</summary>
    private sealed class FakeStore : HttpMessageHandler
    {
        private int _inFlight;
        public Dictionary<string, Func<Uri, (HttpStatusCode, string)>> Routes { get; } = [];
        public ConcurrentQueue<string> Requests { get; } = new();
        public TimeSpan Delay { get; init; }
        public int MaxInFlight;

        public int Count(string part) => Requests.Count(r => r.Contains(part, StringComparison.Ordinal));

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var url = request.RequestUri!.ToString();
            Requests.Enqueue(url);
            var now = Interlocked.Increment(ref _inFlight);
            InterlockedMax(ref MaxInFlight, now);
            try
            {
                if (Delay > TimeSpan.Zero) await Task.Delay(Delay, ct);
                var route = Routes.FirstOrDefault(r => url.Contains(r.Key, StringComparison.Ordinal));
                var (status, body) = route.Value?.Invoke(request.RequestUri) ?? (HttpStatusCode.NotFound, "");
                return new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
            }
            finally
            {
                Interlocked.Decrement(ref _inFlight);
            }
        }

        private static void InterlockedMax(ref int target, int value)
        {
            int seen;
            while ((seen = Volatile.Read(ref target)) < value && Interlocked.CompareExchange(ref target, value, seen) != seen) { }
        }
    }

    /// <summary>A platform that is never asked anything: browsing doesn't touch Windows.</summary>
    public class NoPlatform : DispatchProxy
    {
        public static IPlatform Create() => DispatchProxy.Create<IPlatform, NoPlatform>();

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
            throw new NotSupportedException($"Browsing shouldn't call IPlatform.{targetMethod?.Name}.");
    }
}
