using System.Collections.Concurrent;
using System.Net;
using System.Text;
using DanStore.Core.Store;

namespace DanStore.Tests;

/// <summary>Categories, charts that go on past their first page, and ratings and reviews: read from real answers.</summary>
public sealed class CategoriesAndReviewsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "danstore-categories-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (DirectoryNotFoundException) { }
    }

    private static string Fixture(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));

    // ── Categories ──

    [Fact]
    public void Categories_are_the_ones_the_storefront_knows_by_name()
    {
        var apps = StorefrontClient.ParseCategories(Fixture("web-categories-apps.json"));

        Assert.Equal(26, apps.Count);
        Assert.Contains(new StoreCategory("Photo & video", "Photo & video"), apps);
        Assert.Contains(new StoreCategory("Developer tools", "Developer tools"), apps);
        // The id the charts take, with the name shown.
        Assert.Contains(new StoreCategory("Personal Finance", "Personal finance"), apps);
        // Not "all", and not the website's own run-together keys, which the charts don't know.
        Assert.DoesNotContain(apps, c => c.Id is "all" or "ProductivityAndBusiness");
    }

    [Fact]
    public void Game_genres_skip_the_websites_extras_and_the_other_filters()
    {
        var games = StorefrontClient.ParseCategories(Fixture("web-categories-games.json"));

        Assert.Equal(23, games.Count);
        Assert.Equal("Multi-player Online Battle Arena", Assert.Single(games, c => c.Title == "Multi-Player Online Battle Arena").Id);
        Assert.Contains(games, c => c.Id == "Strategy");
        Assert.DoesNotContain(games, c => c.Id is "StrategyAndSimulation" or "MultiPlayerOnlineBattleArena");
        // Players and subscriptions are filters too, but not categories.
        Assert.DoesNotContain(games, c => c.Id is "SinglePlayer" or "gamepass" or "topFree");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("[]")]
    [InlineData("{\"filterId\":\"listName\",\"choices\":[{\"choiceId\":\"topFree\",\"title\":\"Top free\"}]}")]
    public void No_category_filter_means_no_categories(string? json) => Assert.Empty(StorefrontClient.ParseCategories(json));

    [Fact]
    public void An_apps_category_is_found_by_its_shown_name_or_its_id_whatever_the_case()
    {
        List<StoreCategory> known = [new("Personal Finance", "Personal finance"), new("Photo & video", "Fotos & Videos")];

        Assert.Equal("Personal Finance", StoreCategory.Find(known, "personal finance")?.Id);
        Assert.Equal("Photo & video", StoreCategory.Find(known, "Fotos & Videos")?.Id);
        Assert.Equal("Photo & video", StoreCategory.Find(known, " photo & VIDEO ")?.Id);
        Assert.Null(StoreCategory.Find(known, "Medical"));
        Assert.Null(StoreCategory.Find(known, "  "));
        Assert.Null(StoreCategory.Find(null, "Medical"));
    }

    // ── Charts, a page at a time ──

    [Fact]
    public void A_chart_page_says_how_long_the_whole_chart_is()
    {
        var page = StorefrontClient.ParseCollection("TopPaid", Fixture("sf-chart-category.json"));
        Assert.Equal(491, page.Total);
        Assert.Equal(4, page.Apps.Count);
        Assert.Contains(page.Apps, a => a.Title == "PhotoPad");

        Assert.Equal(500, StorefrontClient.ParseCollection("TopFree", Fixture("sf-topfree.json")).Total);
        // No page at all (the Store answering with nothing) isn't an empty chart.
        Assert.Null(StorefrontClient.ParseCollection("TopFree", "").Total);
    }

    [Fact]
    public void A_category_and_a_starting_point_go_in_the_chart_address()
    {
        var us = StoreMarket.UnitedStates;
        var plain = StorefrontClient.CollectionUrl("TopFree", ProductKind.App, us, 60, null, 0);
        Assert.DoesNotContain("category=", plain);
        Assert.DoesNotContain("skipItems=", plain);
        Assert.Contains("pageSize=60", plain);

        var narrowed = new Uri(StorefrontClient.CollectionUrl("TopPaid", ProductKind.Game, us, 60, "Puzzle & trivia", 120));
        Assert.EndsWith("/v9.0/recommendations/collections/TopPaid", narrowed.AbsolutePath);
        Assert.Contains("mediaType=Games", narrowed.Query);
        Assert.Contains("&category=Puzzle%20%26%20trivia", narrowed.Query);
        Assert.Contains("&skipItems=120", narrowed.Query);
    }

    [Fact]
    public async Task Only_a_charts_first_page_is_saved_and_a_categorys_under_its_own_name()
    {
        var server = new FakeStore();
        server.Routes["/recommendations/collections/"] = _ => (HttpStatusCode.OK, Fixture("sf-chart-category.json"));
        var store = Store(server);

        await store.GetCollectionAsync("TopPaid", ProductKind.App, 60, "Photo & video", 0, CancellationToken.None);
        await store.GetCollectionAsync("TopPaid", ProductKind.App, 60, "Medical", 60, CancellationToken.None);

        var saved = await store.CachedCollectionAsync("TopPaid", ProductKind.App, 60, "Photo & video");
        Assert.NotNull(saved);
        Assert.Equal(491, saved.Value.Total);
        // A later page isn't a first page to show next time.
        Assert.Null(await store.CachedCollectionAsync("TopPaid", ProductKind.App, 60, "Medical"));
        // Nor is a category's chart the whole chart.
        Assert.Null(await store.CachedCollectionAsync("TopPaid", ProductKind.App, 60));
        Assert.Contains(server.Requests, r => r.Contains("category=Medical&skipItems=60", StringComparison.Ordinal));
    }

    [Fact]
    public void The_whole_charts_saved_copy_keeps_its_old_name()
    {
        var us = StoreMarket.UnitedStates;
        Assert.Equal("collection|en-US|App|topfree|60", StoreService.CollectionKey("TopFree", ProductKind.App, 60, us));
        Assert.Equal("collection|en-US|Game|toppaid|60|racing & flying", StoreService.CollectionKey("TopPaid", ProductKind.Game, 60, us, "Racing & flying"));
    }

    [Fact]
    public async Task Categories_are_saved_for_next_time_and_an_apps_page_finds_its_own()
    {
        var server = new FakeStore();
        server.Routes["/api/Reco/GetCollectionFiltersList?listName=TopFree&mediaType=Games"] = _ => (HttpStatusCode.OK, Fixture("web-categories-games.json"));
        var store = Store(server);

        var games = await store.GetCategoriesAsync(ProductKind.Game, CancellationToken.None);
        Assert.Equal(23, games.Count);
        Assert.StartsWith("https://apps.microsoft.com/api/Reco/GetCollectionFiltersList?", Assert.Single(server.Requests));
        Assert.Equal(games, (await store.CachedCategoriesAsync(ProductKind.Game))?.Value);
        Assert.Null(await store.CachedCategoriesAsync(ProductKind.App));

        // From the saved list: nothing more is asked.
        Assert.Equal(new StoreCategory("Multi-player Online Battle Arena", "Multi-Player Online Battle Arena"),
            await store.FindCategoryAsync(ProductKind.Game, "Multi-Player Online Battle Arena", CancellationToken.None));
        Assert.Single(server.Requests);

        // A name nobody lists is tried as it is: the storefront knows its categories by their English names.
        Assert.Equal(new StoreCategory("Board games", "Board games"), await store.FindCategoryAsync(ProductKind.Game, "Board games ", CancellationToken.None));
    }

    // ── Categories the Store lists but never fills ──

    /// <summary>Whether the check asked for the top free chart of <paramref name="category"/>, one app's worth.</summary>
    private static bool Asked(FakeStore server, string category) =>
        server.Requests.Select(Uri.UnescapeDataString).Any(r => r.Contains("/collections/TopFree?", StringComparison.Ordinal)
            && r.EndsWith("&pageSize=1&cardsEnabled=true&category=" + category, StringComparison.Ordinal));

    /// <summary>A store whose games genres all have apps, except as <paramref name="answer"/> says.</summary>
    private (FakeStore Server, StoreService Store) GenreChecks(Func<string, (HttpStatusCode, string)?> answer, Func<DateTime>? clock = null)
    {
        var server = new FakeStore { Delay = TimeSpan.FromMilliseconds(20) };
        server.Routes["/collections/TopFree?"] = uri =>
        {
            var category = System.Web.HttpUtility.ParseQueryString(uri.Query)["category"] ?? "";
            return answer(category) ?? (HttpStatusCode.OK, Fixture("sf-chart-category.json"));
        };
        var store = new StoreService(new StoreHttp(server), BrowsingTests.NoPlatform.Create(), () => StoreMarket.UnitedStates)
        {
            Cache = new ResponseCache(_dir, TimeSpan.FromHours(3), TimeSpan.FromDays(21), 12 * 1024 * 1024, clock ?? (() => DateTime.UtcNow)),
        };
        return (server, store);
    }

    [Fact]
    public async Task Categories_the_Store_lists_but_never_fills_are_left_out_and_nothing_else()
    {
        var genres = StorefrontClient.ParseCategories(Fixture("web-categories-games.json"));
        var (server, store) = GenreChecks(category => category switch
        {
            "Companion" or "Social" or "Video" => (HttpStatusCode.OK, EmptyChart),
            // Nothing at all, a failure and a 404 say nothing about the genre: it stays.
            "Music" => (HttpStatusCode.OK, ""),
            "Sports" => (HttpStatusCode.ServiceUnavailable, ""),
            "Word" => (HttpStatusCode.NotFound, ""),
            _ => null,
        });

        var shown = await store.WithoutEmptyCategoriesAsync(ProductKind.Game, genres, CancellationToken.None);

        Assert.Equal(genres.Where(g => g.Id is not ("Companion" or "Social" or "Video")), shown);
        Assert.Contains(shown, g => g.Id == "Music");
        // Each genre's top free chart, one app's worth, at most 4 at a time.
        foreach (var genre in genres) Assert.True(Asked(server, genre.Id), genre.Id);
        Assert.Equal(genres.Count, server.Requests.Count);
        Assert.All(server.Requests.Where(r => r.Contains("pageSize=1&", StringComparison.Ordinal)), r => Assert.Contains("mediaType=Games", r));
        Assert.InRange(server.MaxInFlight, 2, 4);
        // Without asking, what is known so far.
        Assert.Equal(shown, await store.WithoutKnownEmptyCategoriesAsync(ProductKind.Game, genres));
    }

    [Fact]
    public async Task What_the_check_found_is_kept_for_7_days_and_a_genre_it_couldnt_check_is_asked_again()
    {
        var now = new DateTime(2026, 12, 10, 9, 0, 0, DateTimeKind.Utc);
        var genres = StorefrontClient.ParseCategories(Fixture("web-categories-games.json"));
        var musicFails = true;
        var (server, store) = GenreChecks(category => category switch
        {
            "Companion" => (HttpStatusCode.OK, EmptyChart),
            "Music" when musicFails => (HttpStatusCode.OK, ""),
            _ => null,
        }, () => now);
        await store.WithoutEmptyCategoriesAsync(ProductKind.Game, genres, CancellationToken.None);
        server.Requests.Clear();

        // A day later: only the genre that came back blank is asked about again.
        now = now.AddDays(1);
        musicFails = false;
        var shown = await store.WithoutEmptyCategoriesAsync(ProductKind.Game, genres, CancellationToken.None);
        Assert.Single(server.Requests);
        Assert.True(Asked(server, "Music"));
        Assert.DoesNotContain(shown, g => g.Id == "Companion");
        server.Requests.Clear();

        // Still within 7 days of the first check: nothing is asked.
        now = now.AddDays(5.9);
        Assert.DoesNotContain(await store.WithoutEmptyCategoriesAsync(ProductKind.Game, genres, CancellationToken.None), g => g.Id == "Companion");
        Assert.Empty(server.Requests);

        // After 7 days every genre is checked again, and one that has apps now comes back.
        now = now.AddDays(0.2);
        server.Requests.Clear();
        server.Routes["/collections/TopFree?"] = _ => (HttpStatusCode.OK, Fixture("sf-chart-category.json"));
        shown = await store.WithoutEmptyCategoriesAsync(ProductKind.Game, genres, CancellationToken.None);
        Assert.Equal(genres.Count, server.Requests.Count);
        Assert.Contains(shown, g => g.Id == "Companion");
    }

    [Fact]
    public async Task A_category_answered_with_a_page_that_isnt_a_chart_doesnt_stop_the_others()
    {
        // A sign-in page from the Wi-Fi, say: "200 OK" with a web page where the chart should be.
        var genres = StorefrontClient.ParseCategories(Fixture("web-categories-games.json"));
        var (server, store) = GenreChecks(category => category switch
        {
            "Companion" => (HttpStatusCode.OK, EmptyChart),
            "Music" => (HttpStatusCode.OK, "<!DOCTYPE html><html><body>Sign in to the Wi-Fi</body></html>"),
            _ => null,
        });

        var shown = await store.WithoutEmptyCategoriesAsync(ProductKind.Game, genres, CancellationToken.None);

        // Every other genre still has its answer, and what was found is kept.
        Assert.Equal(genres.Where(g => g.Id != "Companion"), shown);
        foreach (var genre in genres) Assert.True(Asked(server, genre.Id), genre.Id);
        Assert.Equal(shown, await store.WithoutKnownEmptyCategoriesAsync(ProductKind.Game, genres));
        // Next time only the genre that sent the page is asked about again.
        server.Requests.Clear();
        await store.WithoutEmptyCategoriesAsync(ProductKind.Game, genres, CancellationToken.None);
        Assert.Single(server.Requests);
        Assert.True(Asked(server, "Music"));
    }

    [Fact]
    public async Task Without_a_check_nothing_is_left_out()
    {
        var genres = StorefrontClient.ParseCategories(Fixture("web-categories-games.json"));
        var (server, store) = GenreChecks(_ => (HttpStatusCode.OK, EmptyChart));
        Assert.Equal(genres, await store.WithoutKnownEmptyCategoriesAsync(ProductKind.Game, genres));
        Assert.Empty(server.Requests);
        // And a check of another market's or kind's categories says nothing about these.
        await store.WithoutEmptyCategoriesAsync(ProductKind.App, [new("Medical", "Medical")], CancellationToken.None);
        Assert.Equal(genres, await store.WithoutKnownEmptyCategoriesAsync(ProductKind.Game, genres));
    }

    [Fact]
    public async Task Finding_a_category_without_the_list_still_opens_it_by_name()
    {
        var server = new FakeStore { Status = HttpStatusCode.Forbidden };
        var store = Store(server);

        Assert.Equal(new StoreCategory("Medical", "Medical"), await store.FindCategoryAsync(ProductKind.App, "Medical", CancellationToken.None));
    }

    // ── Ratings and reviews ──

    [Fact]
    public void Rating_summary_counts_each_number_of_stars()
    {
        var summary = StorefrontClient.ParseRatingSummary(Fixture("sf-rating-summary.json"));

        Assert.NotNull(summary);
        Assert.Equal(4.6, summary.Average);
        Assert.Equal(241330, summary.CountFor(5));
        Assert.Equal(17413, summary.CountFor(1));
        Assert.Equal(0, summary.CountFor(6));
        Assert.Equal(17413 + 5191 + 17134 + 41359 + 241330, summary.Total);
        Assert.Equal(241330.0 / summary.Total, summary.ShareOf(5), 6);
        Assert.Equal(1.0, Enumerable.Range(1, 5).Sum(summary.ShareOf), 6);
    }

    [Fact]
    public void An_app_nobody_rated_has_no_summary()
    {
        // The Store sends -1 for each count.
        Assert.Null(StorefrontClient.ParseRatingSummary(Fixture("sf-rating-summary-none.json")));
        Assert.Null(StorefrontClient.ParseRatingSummary(""));
    }

    [Fact]
    public void Reviews_read_stars_title_text_name_date_and_votes()
    {
        var page = StorefrontClient.ParseReviews(Fixture("sf-reviews.json"), 0, 4);

        Assert.NotNull(page);
        Assert.Equal(4, page.Reviews.Count);
        Assert.Equal(62074, page.Total);
        Assert.Equal(4, page.NextSkip);
        Assert.True(page.HasMore);
        var first = page.Reviews[0];
        Assert.Equal("18c0f371-0092-1d76-80d6-88fcd008ad56", first.Id);
        Assert.Equal("Reviewer 1", first.Author);
        Assert.Equal(1, first.Rating);
        Assert.Equal("Worst update they have pushed", first.Title);
        Assert.Equal(new DateTime(2025, 12, 20), first.SubmittedUtc?.Date);
        Assert.Equal(DateTimeKind.Utc, first.SubmittedUtc?.Kind);
        Assert.Equal(45, first.HelpfulYes);
        Assert.Equal(0, first.HelpfulNo);
        // Old Mac line ends become paragraphs; trailing spaces go.
        Assert.Contains("any more.\n\nTo the Developers", first.Text);
        Assert.Equal("THIS VERSION IS HEADACHE, PLS WORK ON IT", page.Reviews[3].Text);
        // Most helpful first.
        Assert.Equal(page.Reviews.OrderByDescending(r => r.HelpfulYes).Select(r => r.Id), page.Reviews.Select(r => r.Id));
    }

    [Fact]
    public void Newest_reviews_come_newest_first()
    {
        var page = StorefrontClient.ParseReviews(Fixture("sf-reviews-newest.json"), 8, 4);

        Assert.NotNull(page);
        Assert.Equal(12, page.NextSkip);
        Assert.Equal(page.Reviews.OrderByDescending(r => r.SubmittedUtc).Select(r => r.Id), page.Reviews.Select(r => r.Id));
    }

    [Fact]
    public void An_app_without_reviews_has_an_empty_last_page_but_no_page_is_not_that()
    {
        var none = StorefrontClient.ParseReviews(Fixture("sf-reviews-none.json"), 0, 6);
        Assert.NotNull(none);
        Assert.Empty(none.Reviews);
        Assert.Equal(0, none.Total);
        Assert.False(none.HasMore);

        Assert.Null(StorefrontClient.ParseReviews("", 0, 6));
    }

    [Fact]
    public void Reviews_that_were_taken_down_unpublished_or_unrated_are_left_out()
    {
        const string json = """
            {"Payload":{"Reviews":[
              {"ReviewId":"a","Rating":5,"ReviewText":"Fine"},
              {"ReviewId":"a","Rating":5,"ReviewText":"Fine again"},
              {"ReviewId":"b","Rating":4,"IsTakenDown":true},
              {"ReviewId":"c","Rating":4,"IsPublished":false},
              {"ReviewId":"d","Rating":0},
              {"Rating":3},
              {"ReviewId":"e","Rating":3,"ReviewerName":"  ","Title":"","ReviewText":"  "}
            ],"TotalItems":7}}
            """;
        var page = StorefrontClient.ParseReviews(json, 0, 10);

        Assert.Equal(new[] { "a", "e" }, page!.Reviews.Select(r => r.Id));
        var e = page.Reviews[1];
        Assert.Null(e.Author);
        Assert.Null(e.Title);
        Assert.Null(e.Text);
    }

    [Fact]
    public void The_order_and_the_starting_point_go_in_the_reviews_address()
    {
        var us = StoreMarket.UnitedStates;
        var helpful = new Uri(StorefrontClient.ReviewsUrl("9NKSQGP7F2NH", us, ReviewOrder.MostHelpful, 0, 6));
        Assert.Equal("/v8.0/ratings/product/9NKSQGP7F2NH", helpful.AbsolutePath);
        Assert.Contains("orderBy=MostHelpful", helpful.Query);
        Assert.Contains("pageSize=6", helpful.Query);
        Assert.DoesNotContain("skipItems", helpful.Query);

        var newest = new Uri(StorefrontClient.ReviewsUrl("9NKSQGP7F2NH", us, ReviewOrder.Newest, 12, 500));
        Assert.Contains("orderBy=MostRecent", newest.Query);
        Assert.Contains("skipItems=12", newest.Query);
        Assert.Contains("pageSize=50", newest.Query);
    }

    [Fact]
    public async Task No_answer_from_the_Store_is_a_failure_to_try_again_not_an_app_without_reviews()
    {
        var server = new FakeStore();
        server.Routes["/ratings/product/"] = _ => (HttpStatusCode.NoContent, "");
        var store = Store(server);

        await Assert.ThrowsAsync<StoreServiceException>(() => store.GetReviewsAsync("9NKSQGP7F2NH", ReviewOrder.MostHelpful, 0, 6, CancellationToken.None));
        // Asked twice: the service often answers properly a moment later.
        Assert.Equal(2, server.Requests.Count);
    }

    [Fact]
    public async Task A_later_page_the_Store_answers_with_no_content_is_asked_for_again()
    {
        var server = new FakeStore();
        var calls = 0;
        server.Routes["skipItems=60"] = _ => ++calls == 1 ? (HttpStatusCode.NoContent, "") : (HttpStatusCode.OK, Fixture("sf-chart-category.json"));
        var store = Store(server);

        var page = await store.GetCollectionAsync("TopPaid", ProductKind.App, 60, "Photo & video", 60, CancellationToken.None);

        Assert.Equal(491, page.Total);
        Assert.Equal(2, calls);
    }

    /// <summary>What the Store sends for a chart that really has nothing in it: a page saying so.</summary>
    private const string EmptyChart = """{"Payload":{"Title":"Best rated","Cards":[],"TotalItems":0}}""";

    // A first page of nothing at all: a blank answer, "no content", or a 404 during a network drop.
    [Theory]
    [InlineData(HttpStatusCode.OK)]
    [InlineData(HttpStatusCode.NoContent)]
    [InlineData(HttpStatusCode.NotFound)]
    public async Task A_first_page_the_Store_answers_with_nothing_is_asked_for_again(HttpStatusCode nothing)
    {
        var server = new FakeStore();
        var calls = 0;
        server.Routes["/recommendations/collections/"] = _ => ++calls == 1 ? (nothing, "") : (HttpStatusCode.OK, Fixture("sf-chart-category.json"));
        var store = Store(server);

        var page = await store.GetCollectionAsync("BestRated", ProductKind.Game, 60, "Music", 0, CancellationToken.None);

        Assert.Equal(491, page.Total);
        Assert.Equal(4, page.Apps.Count);
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task A_chart_the_Store_twice_sends_nothing_for_is_an_error_not_an_empty_chart()
    {
        var server = new FakeStore();
        server.Routes["/recommendations/collections/"] = _ => (HttpStatusCode.OK, "");
        var store = Store(server);

        var error = await Assert.ThrowsAsync<StoreServiceException>(() =>
            store.GetCollectionAsync("BestRated", ProductKind.Game, 60, "Music", 0, CancellationToken.None));

        Assert.Equal("The Store didn't send this chart. Try again in a moment.", error.Message);
        Assert.Equal(2, server.Requests.Count);
        // Nothing is saved to show next time either.
        Assert.Null(await store.CachedCollectionAsync("BestRated", ProductKind.Game, 60, "Music"));
    }

    [Fact]
    public async Task A_chart_that_is_really_empty_is_asked_for_once_and_not_saved()
    {
        var server = new FakeStore();
        server.Routes["/recommendations/collections/"] = _ => (HttpStatusCode.OK, EmptyChart);
        var store = Store(server);

        var page = await store.GetCollectionAsync("BestRated", ProductKind.Game, 60, "Music", 0, CancellationToken.None);

        Assert.Equal(0, page.Total);
        Assert.Empty(page.Apps);
        Assert.Single(server.Requests);
        Assert.Null(await store.CachedCollectionAsync("BestRated", ProductKind.Game, 60, "Music"));
    }

    [Fact]
    public async Task A_summary_the_Store_answers_with_no_content_is_asked_for_again()
    {
        var server = new FakeStore();
        var calls = 0;
        server.Routes["/ratings/summary/"] = _ => ++calls == 1 ? (HttpStatusCode.NoContent, "") : (HttpStatusCode.OK, Fixture("sf-rating-summary-none.json"));
        var store = Store(server);

        // The second answer: an app nobody rated.
        Assert.Null(await store.GetRatingSummaryAsync("9MZGKM5Z86T2", CancellationToken.None));
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task Ratings_and_reviews_are_asked_of_the_storefront_for_the_app()
    {
        var server = new FakeStore();
        server.Routes["/v8.0/ratings/summary/product/9NKSQGP7F2NH?"] = _ => (HttpStatusCode.OK, Fixture("sf-rating-summary.json"));
        server.Routes["/v8.0/ratings/product/9NKSQGP7F2NH?"] = _ => (HttpStatusCode.OK, Fixture("sf-reviews-newest.json"));
        var store = Store(server);

        Assert.Equal(4.6, (await store.GetRatingSummaryAsync("9NKSQGP7F2NH", CancellationToken.None))?.Average);
        var page = await store.GetReviewsAsync("9NKSQGP7F2NH", ReviewOrder.Newest, 4, 4, CancellationToken.None);
        Assert.Equal(4, page.Reviews.Count);
        Assert.Equal(8, page.NextSkip);
        Assert.Contains(server.Requests, r => r.Contains("orderBy=MostRecent&skipItems=4", StringComparison.Ordinal));
    }

    private StoreService Store(FakeStore server) =>
        new(new StoreHttp(server), BrowsingTests.NoPlatform.Create(), () => StoreMarket.UnitedStates)
        {
            Cache = new ResponseCache(_dir, TimeSpan.FromHours(3), TimeSpan.FromDays(21), 12 * 1024 * 1024, () => DateTime.UtcNow),
        };

    /// <summary>Answers by the first route whose text the URL contains; anything else with <see cref="Status"/>.</summary>
    private sealed class FakeStore : HttpMessageHandler
    {
        private int _inFlight;
        public Dictionary<string, Func<Uri, (HttpStatusCode, string)>> Routes { get; } = [];
        public ConcurrentQueue<string> Requests { get; } = new();
        public HttpStatusCode Status { get; init; } = HttpStatusCode.NotFound;
        /// <summary>How long each answer takes, so requests overlap.</summary>
        public TimeSpan Delay { get; init; }
        /// <summary>The most requests that were waiting for an answer at once.</summary>
        public int MaxInFlight;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var url = request.RequestUri!.ToString();
            Requests.Enqueue(url);
            var now = Interlocked.Increment(ref _inFlight);
            int seen;
            while ((seen = Volatile.Read(ref MaxInFlight)) < now && Interlocked.CompareExchange(ref MaxInFlight, now, seen) != seen) { }
            try
            {
                if (Delay > TimeSpan.Zero) await Task.Delay(Delay, ct);
                var route = Routes.FirstOrDefault(r => url.Contains(r.Key, StringComparison.Ordinal));
                var (status, body) = route.Value?.Invoke(request.RequestUri) ?? (Status, "");
                return new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
            }
            finally
            {
                Interlocked.Decrement(ref _inFlight);
            }
        }
    }
}
