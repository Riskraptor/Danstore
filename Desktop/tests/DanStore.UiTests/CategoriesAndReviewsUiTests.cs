using System.Globalization;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;
using DanStore.App.Controls;
using DanStore.App.ViewModels;
using DanStore.App.Views;
using DanStore.Core.Settings;
using DanStore.Core.Store;
using static DanStore.UiTests.AccessibilityTests;

namespace DanStore.UiTests;

/// <summary>
/// Browsing like the Microsoft Store: categories on Apps and Games and on an
/// app's page, charts that keep going as they're scrolled, and the ratings
/// breakdown and reviews on an app's page. Against a pretend Store.
/// </summary>
public sealed class CategoriesAndReviewsUiTests
{
    private const string Terminal = "9N0DX20HK701";

    private static string Fixture(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));

    private static Func<CancellationToken, Task<string>> Answer(string body) => _ => Task.FromResult(body);

    /// <summary>A page of a chart <paramref name="total"/> long: apps <paramref name="from"/> onwards.</summary>
    private static string Page(int from, int count, int total) => new JsonObject
    {
        ["Payload"] = new JsonObject
        {
            ["Title"] = "Top free apps",
            ["TotalItems"] = total,
            ["Cards"] = new JsonArray([.. Enumerable.Range(from, count).Select(i => (JsonNode)new JsonObject
            {
                ["ProductId"] = $"9PAGE{i:0000000}",
                ["Title"] = $"App {i}",
                ["PublisherName"] = "Contoso",
                ["DisplayPrice"] = "Free",
                ["Price"] = 0,
            })]),
        },
    }.ToJsonString();

    private sealed class UsEnglish : IDisposable
    {
        private readonly CultureInfo _previous = CultureInfo.CurrentCulture;
        public UsEnglish() => CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
        public void Dispose() => CultureInfo.CurrentCulture = _previous;
    }

    private static Session Open(BrowsingUiTests.FakeStore store, double width = 1280)
    {
        var root = BrowsingUiTests.TempRoot();
        var services = BrowsingUiTests.Services(root, store);
        services.Settings.Theme = ThemeChoice.Light;
        DanStore.App.App.ApplyTheme(ThemeChoice.Light);
        var vm = new MainViewModel(services);
        var window = new MainWindow { DataContext = vm, Width = width, Height = 820 };
        window.Show();
        if (OperatingSystem.IsWindows()) window.FontFamily = new FontFamily("Segoe UI");
        return new Session(window, vm, services, root);
    }

    private static int Count(BrowsingUiTests.FakeStore store, string part) => store.Requests.Count(r => r.Contains(part, StringComparison.Ordinal));

    /// <summary>Whether the Store was asked for a URL with all these parts (compared unescaped).</summary>
    private static bool Asked(BrowsingUiTests.FakeStore store, params string[] parts) =>
        store.Requests.Select(Uri.UnescapeDataString).Any(r => parts.All(p => r.Contains(p, StringComparison.Ordinal)));

    private static int HeadingLevel(TextBlock text) => ControlAutomationPeer.CreatePeerForElement(text).GetHeadingLevel();

    private static async Task ScrollToEnd(ScrollViewer scroller)
    {
        await Settle(100);
        scroller.Offset = new Vector(0, Math.Max(0, scroller.Extent.Height - scroller.Viewport.Height));
        await Settle(100);
    }

    // ── Charts that keep going ──

    [AvaloniaFact]
    public async Task A_chart_asks_for_its_next_page_near_the_end_until_the_Store_has_no_more()
    {
        var second = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var store = new BrowsingUiTests.FakeStore
        {
            // Tried in order: the later pages first.
            Routes =
            {
                ["skipItems=60"] = _ => second.Task,
                ["skipItems=120"] = Answer(Page(116, 50, 170)),
                ["/recommendations/collections/"] = Answer(Page(1, 60, 170)),
            },
        };
        using var s = Open(store);
        s.Vm.Navigate(NavItem.Apps);
        var apps = s.Vm.Apps;
        await Until(() => apps.Items.Count == 60 && apps.CanLoadMore && ViewOf(s) is BrowseView);
        var view = (BrowseView)ViewOf(s);
        var scroller = view.FindControl<ScrollViewer>("Scroller")!;
        var loading = view.FindControl<StackPanel>("LoadingMore")!;
        await Settle(200);
        // At the top, nothing more is asked for.
        Assert.Equal(0, Count(store, "skipItems="));
        Assert.Contains(store.Requests, r => r.Contains("/collections/TopFree?") && r.Contains("pageSize=60"));

        // Near the end: the next page, with a loading row while it comes.
        await ScrollToEnd(scroller);
        await Until(() => apps.IsLoadingMore && loading.IsEffectivelyVisible);
        Assert.Equal("Loading more apps…", loading.GetVisualDescendants().OfType<TextBlock>().Single().Text);
        // Fewer than asked for come (apps that don't suit this PC are left out).
        second.SetResult(Page(61, 55, 170));
        await Until(() => apps.Items.Count == 115 && !apps.IsLoadingMore);
        Assert.False(loading.IsEffectivelyVisible);
        Assert.Equal("App 1", apps.Items[0].Title);
        Assert.Equal("App 115", apps.Items[^1].Title);

        // The next page starts where the last one was asked from, and the chart ends at its length.
        await ScrollToEnd(scroller);
        await Until(() => apps.Items.Count == 165);
        Assert.False(apps.CanLoadMore);
        Assert.Contains(store.Requests, r => r.Contains("pageSize=60&cardsEnabled=true&skipItems=120"));
        await ScrollToEnd(scroller);
        await Settle(300);
        Assert.Equal(2, Count(store, "skipItems="));
    }

    [AvaloniaFact]
    public async Task A_chart_the_Store_sends_nothing_for_says_so_with_Try_again_not_nothing_in_this_chart()
    {
        // Games > Best rated during a network drop: blank answers, never a page saying the chart is empty.
        var failing = true;
        var store = new BrowsingUiTests.FakeStore
        {
            Routes = { ["/recommendations/collections/"] = _ => Task.FromResult(failing ? "" : Page(1, 20, 20)) },
        };
        using var s = Open(store);
        s.Vm.Navigate(NavItem.Games);
        var games = s.Vm.Games;
        await Until(() => !games.IsLoading && games.Error is not null);

        Assert.Equal("The Store didn't send this chart. Try again in a moment.", games.Error);
        Assert.False(games.IsEmpty);
        // Asked twice, a moment apart, before giving up.
        Assert.Equal(2, store.Requests.Count(r => r.Contains("mediaType=Games", StringComparison.Ordinal) && r.Contains("pageSize=60&", StringComparison.Ordinal)));
        await Settle(100);
        var view = (BrowseView)ViewOf(s);
        Assert.False(view.FindControl<EmptyState>("Empty")!.IsEffectivelyVisible, "\"Nothing in this chart\" for a chart that never came");

        failing = false;
        games.TryAgainCommand.Execute(null);
        await Until(() => games.Items.Count == 20);
        Assert.Null(games.Error);
        Assert.False(games.IsEmpty);
    }

    [AvaloniaFact]
    public async Task A_chart_the_Store_answers_with_an_error_says_so_in_plain_words()
    {
        var store = new BrowsingUiTests.FakeStore();
        store.Answers["/recommendations/collections/"] = (System.Net.HttpStatusCode.ServiceUnavailable, "");
        using var s = Open(store);
        s.Vm.Navigate(NavItem.Games);
        var games = s.Vm.Games;
        await Until(() => !games.IsLoading && games.Error is not null, 30);

        // Not "storeedgefd.dsx.mp.microsoft.com answered HTTP 503."
        Assert.Equal("The Store didn't answer. Try again in a moment.", games.Error);
        await Settle(100);
        var view = (BrowseView)ViewOf(s);
        var shown = view.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text).ToList();
        Assert.Contains("The Store didn't answer. Try again in a moment.", shown);
        Assert.DoesNotContain(shown, t => t?.Contains("HTTP") == true);
    }

    [Fact]
    public void A_failure_DanStore_didnt_expect_is_said_in_plain_words_not_the_systems()
    {
        // DanStore's own words pass through; a system's message ("Sequence contains no elements") doesn't.
        Assert.Equal("The Store didn't send the reviews. Try again in a moment.",
            DanStore.App.ViewModels.PageViewModel.Describe(new DanStore.Core.Store.StoreServiceException("The Store didn't send the reviews. Try again in a moment.")));
        var unexpected = DanStore.App.ViewModels.PageViewModel.Describe(new InvalidOperationException("Sequence contains no elements"));
        Assert.Equal("Something unexpected went wrong. Try again in a moment.", unexpected);
        Assert.Equal("Something unexpected went wrong. Try again in a moment.", DanStore.Core.FailureText.For(new UnauthorizedAccessException("Access to the path 'C:\\x' is denied.")));
        Assert.Equal("Windows couldn't start the app.", DanStore.Core.FailureText.For(new DanStore.Core.Platform.InstallFailedException("Windows couldn't start the app.")));
    }

    [AvaloniaFact]
    public async Task A_chart_that_is_really_empty_says_so_after_one_request()
    {
        var store = new BrowsingUiTests.FakeStore
        {
            Routes = { ["/recommendations/collections/"] = Answer("""{"Payload":{"Title":"Best rated","Cards":[],"TotalItems":0}}""") },
        };
        using var s = Open(store);
        s.Vm.Navigate(NavItem.Games);
        var games = s.Vm.Games;
        await Until(() => !games.IsLoading && games.IsEmpty);

        Assert.Null(games.Error);
        Assert.Equal("Nothing in this chart right now", games.EmptyTitle);
        Assert.Equal(1, store.Requests.Count(r => r.Contains("mediaType=Games", StringComparison.Ordinal) && r.Contains("pageSize=60&", StringComparison.Ordinal)));
    }

    [AvaloniaFact]
    public async Task A_page_that_doesnt_come_says_so_with_Try_again_and_isnt_asked_for_again_on_its_own()
    {
        var failing = true;
        var store = new BrowsingUiTests.FakeStore
        {
            Routes =
            {
                // An empty answer, like the Store's "no content" when asked too often.
                ["skipItems=60"] = _ => Task.FromResult(failing ? "" : Page(61, 40, 100)),
                ["/recommendations/collections/"] = Answer(Page(1, 60, 100)),
            },
        };
        using var s = Open(store);
        s.Vm.Navigate(NavItem.Apps);
        var apps = s.Vm.Apps;
        await Until(() => apps.Items.Count == 60 && ViewOf(s) is BrowseView);
        var view = (BrowseView)ViewOf(s);
        var scroller = view.FindControl<ScrollViewer>("Scroller")!;

        await ScrollToEnd(scroller);
        await Until(() => apps.MoreError is not null);
        Assert.Equal("The Store didn't send the next page. Try again in a moment.", apps.MoreError);
        var failed = view.FindControl<Border>("MoreFailed")!;
        await Settle(100);
        Assert.True(failed.IsEffectivelyVisible);
        var tryAgain = failed.GetVisualDescendants().OfType<Button>().Single();
        Assert.Equal("Try again", NameOf(tryAgain));
        Assert.Equal(60, apps.Items.Count);

        // Scrolling about doesn't keep asking: Try again does.
        var asked = Count(store, "skipItems=");
        scroller.Offset = default;
        await ScrollToEnd(scroller);
        await Settle(200);
        Assert.Equal(asked, Count(store, "skipItems="));

        failing = false;
        tryAgain.Command!.Execute(null);
        await Until(() => apps.Items.Count == 100);
        Assert.Null(apps.MoreError);
        Assert.False(apps.CanLoadMore);
        await Settle(100);
        Assert.False(failed.IsEffectivelyVisible);
    }

    // ── Categories ──

    [AvaloniaFact]
    public async Task Genres_the_Store_lists_but_never_fills_are_not_shown()
    {
        // Seen on the live Store: Games lists Companion, Social and Video, and their charts are always empty.
        const string empty = """{"Payload":{"Title":"Top free","Cards":[],"TotalItems":0}}""";
        var store = new BrowsingUiTests.FakeStore
        {
            Routes =
            {
                ["/api/Reco/GetCollectionFiltersList?listName=TopFree&mediaType=Games"] = Answer(Fixture("web-categories-games.json")),
                ["category=Companion"] = Answer(empty),
                ["category=Social"] = Answer(empty),
                ["category=Video"] = Answer(empty),
                // A genre whose check came back blank stays.
                ["category=Music"] = Answer(""),
                ["category="] = Answer(Fixture("sf-chart-category.json")),
                ["/recommendations/collections/"] = Answer(Fixture("sf-topfree.json")),
            },
        };
        using var s = Open(store);
        s.Vm.Navigate(NavItem.Games);
        var games = s.Vm.Games;
        await Until(() => games.HasCategories && games.Categories.Count == 20);

        Assert.DoesNotContain(games.Categories, c => c.Id is "Companion" or "Social" or "Video");
        Assert.Contains(games.Categories, c => c.Id == "Music");
        Assert.True(Asked(store, "/collections/TopFree?", "mediaType=Games", "pageSize=1&", "&category=Companion"));
        await Settle(300);
        var row = ViewOf(s).FindControl<ItemsControl>("CategoryRow")!;
        Assert.DoesNotContain(row.GetVisualDescendants().OfType<Button>(), b => NameOf(b) is "Companion" or "Social" or "Video");
    }

    [AvaloniaFact]
    public async Task Apps_lists_the_categories_and_each_opens_its_top_free_top_paid_and_best_rated()
    {
        var store = new BrowsingUiTests.FakeStore
        {
            Routes =
            {
                ["/api/Reco/GetCollectionFiltersList?listName=TopFree&mediaType=Apps"] = Answer(Fixture("web-categories-apps.json")),
                ["category="] = Answer(Fixture("sf-chart-category.json")),
                ["/recommendations/collections/"] = Answer(Fixture("sf-topfree.json")),
            },
        };
        using var s = Open(store);
        s.Vm.Navigate(NavItem.Apps);
        await Until(() => s.Vm.Apps.HasCategories && s.Vm.Apps.Items.Count > 0 && ViewOf(s) is BrowseView);
        await Settle(300);
        var view = ViewOf(s);
        Assert.Equal(26, s.Vm.Apps.Categories.Count);
        var heading = view.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == "Categories");
        Assert.Equal(2, HeadingLevel(heading));
        var row = view.FindControl<ItemsControl>("CategoryRow")!;
        Assert.Equal("Categories", NameOf(row));
        var chips = row.GetVisualDescendants().OfType<Button>().ToList();
        var photo = chips.Single(b => NameOf(b) == "Photo & video");

        // The row is one Tab stop; the arrow keys move along it.
        photo.Focus(NavigationMethod.Tab);
        await Press(s, Key.Right);
        Assert.Equal("Productivity", NameOf(Assert.IsAssignableFrom<Control>(Focused(s))));
        await Press(s, Key.Left);
        Assert.Same(photo, Focused(s));

        await Press(s, Key.Enter);
        await Until(() => s.Vm.CurrentPage is BrowseViewModel { Category: not null, Items.Count: 4 });
        var page = (BrowseViewModel)s.Vm.CurrentPage;
        Assert.Equal("Photo & video", page.Title);
        Assert.Equal(["Top free", "Top paid", "Best rated"], page.Charts.Select(c => c.Title));
        Assert.False(page.HasCategories);
        Assert.True(s.Vm.IsApps, "a category's page is still under Apps on the rail");
        Assert.True(Asked(store, "/collections/TopFree?", "&category=Photo & video"));
        // It goes on past its first page like any chart.
        Assert.True(page.CanLoadMore);

        page.Select("TopPaid");
        await Until(() => Asked(store, "/collections/TopPaid?", "&category=Photo & video"));
        page.Select("BestRated");
        await Until(() => Asked(store, "/collections/BestRated?", "&category=Photo & video"));
        await Until(() => Headings(ViewOf(s)).Contains((1, "Photo & video")));

        s.Vm.GoBack();
        Assert.Same(s.Vm.Apps, s.Vm.CurrentPage);
    }

    [AvaloniaFact]
    public async Task A_category_chip_on_an_apps_page_opens_that_categorys_charts()
    {
        var store = new BrowsingUiTests.FakeStore
        {
            Routes =
            {
                ["/api/Reco/GetCollectionFiltersList?listName=TopFree&mediaType=Apps"] = Answer(Fixture("web-categories-apps.json")),
                ["dsx.mp.microsoft.com/v9.0/products/"] = Answer(Fixture("sf-product.json")),
                ["/ratings/summary/"] = Answer(Fixture("sf-rating-summary-none.json")),
                ["/ratings/product/"] = Answer(Fixture("sf-reviews-none.json")),
                ["category="] = Answer(Fixture("sf-chart-category.json")),
                ["/recommendations/collections/"] = Answer(Fixture("sf-topfree.json")),
            },
        };
        using var s = Open(store);
        s.Vm.OpenApp(Terminal);
        Button? chip = null;
        await Until(() => (chip = ViewOf(s).FindControl<ItemsControl>("CategoryChips")?.GetVisualDescendants().OfType<Button>().FirstOrDefault()) is { IsEffectivelyVisible: true });
        Assert.Equal("Developer tools, see more in this category", NameOf(chip!));
        Assert.Equal("See more in this category", ToolTip.GetTip(chip!));

        chip!.Command!.Execute(chip.CommandParameter);
        await Until(() => s.Vm.CurrentPage is BrowseViewModel { Category.Id: "Developer tools", Items.Count: 4 });
        var page = (BrowseViewModel)s.Vm.CurrentPage;
        Assert.Equal("Developer tools", page.Title);
        Assert.True(Asked(store, "/collections/TopFree?", "mediaType=Apps", "&category=Developer tools"));
        s.Vm.GoBack();
        Assert.IsType<AppDetailsViewModel>(s.Vm.CurrentPage);
    }

    // ── Ratings and reviews ──

    private static BrowsingUiTests.FakeStore ReviewsStore() => new()
    {
        Routes =
        {
            ["dsx.mp.microsoft.com/v9.0/products/"] = Answer(Fixture("sf-product.json")),
            ["/ratings/summary/"] = Answer(Fixture("sf-rating-summary.json")),
            // Tried in order: the next page, then newest first, then most helpful.
            ["skipItems=6"] = Answer(Fixture("sf-reviews-newest.json")),
            ["orderBy=MostRecent"] = Answer(Fixture("sf-reviews-newest.json")),
            ["/ratings/product/"] = Answer(Fixture("sf-reviews.json")),
        },
    };

    private static async Task<(AppDetailsViewModel Page, RatingsView View)> OpenReviews(Session s)
    {
        s.Vm.OpenApp(Terminal);
        var page = (AppDetailsViewModel)s.Vm.CurrentPage;
        RatingsView? view = null;
        await Until(() => page.Reviews.Items.Count > 0 && page.Reviews.HasSummary
            && (view = s.Window.GetVisualDescendants().OfType<RatingsView>().FirstOrDefault(v => v.DataContext == page.Reviews)) is { Bounds.Width: > 0 });
        await Settle(300);
        return (page, view!);
    }

    [AvaloniaFact]
    public async Task The_app_page_shows_the_breakdown_by_stars_and_the_most_helpful_reviews_after_the_page_itself()
    {
        using var _ = new UsEnglish();
        var store = ReviewsStore();
        using var s = Open(store);
        var (page, view) = await OpenReviews(s);
        var reviews = page.Reviews;

        // The page first, then its reviews.
        var asked = store.Requests.ToList();
        Assert.True(asked.FindIndex(r => r.Contains("/v9.0/products/")) < asked.FindIndex(r => r.Contains("/ratings/")));
        Assert.Contains(asked, r => r.Contains($"/v8.0/ratings/product/{Terminal}?") && r.Contains("orderBy=MostHelpful") && r.Contains("pageSize=6"));

        Assert.Equal("4.6", reviews.AverageText);
        Assert.Equal("322,427 ratings", reviews.RatingsCountText);
        Assert.Equal([5, 4, 3, 2, 1], reviews.Bars.Select(b => b.Stars));
        Assert.Equal(["75%", "13%", "5%", "2%", "5%"], reviews.Bars.Select(b => b.PercentText));
        Assert.True(reviews.IsMostHelpful);
        Assert.Equal("Worst update they have pushed", reviews.Items[0].Title);
        // The date is in this PC's time zone: 20 December in most of the world, the 19th in the Americas.
        Assert.Matches(@"^Reviewer 1 · (19|20) Dec 2025$", reviews.Items[0].Byline);
        Assert.Equal("45 people found this helpful", reviews.Items[0].HelpfulText);

        // On screen, and what a screen reader says.
        var heading = view.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == "Ratings and reviews");
        Assert.Equal(2, HeadingLevel(heading));
        var stars = view.GetVisualDescendants().OfType<StarRating>().Where(r => r.IsEffectivelyVisible).Select(NameOf).ToList();
        Assert.Equal("Average rating 4.6 out of 5", stars[0]);
        Assert.Equal(["5 stars, 75% of ratings", "4 stars, 13% of ratings", "3 stars, 5% of ratings", "2 stars, 2% of ratings", "1 star, 5% of ratings"],
            view.GetVisualDescendants().OfType<ShareBar>().Select(NameOf));
        // The big number and the percents are said by the stars and bars beside them, not twice.
        Assert.False(ControlAutomationPeer.CreatePeerForElement(view.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == "4.6")).IsControlElement());
        Assert.Contains("Rated 1 out of 5", stars);
        Assert.Contains("Rated 2 out of 5", stars);
        var order = view.GetVisualDescendants().OfType<RadioButton>().Select(NameOf).ToList();
        Assert.Equal(["Most helpful reviews first", "Newest reviews first"], order);
    }

    [AvaloniaFact]
    public async Task Reviews_sort_newest_first_page_on_with_Show_more_and_long_ones_unfold()
    {
        using var _ = new UsEnglish();
        var store = ReviewsStore();
        using var s = Open(store);
        var (page, view) = await OpenReviews(s);
        var reviews = page.Reviews;

        // A long review is folded, ending in "…", until Show more.
        var first = reviews.Items[0];
        Assert.True(first.IsLong);
        Assert.EndsWith("…", first.Text);
        var toggle = view.GetVisualDescendants().OfType<Button>().First(b => b.DataContext == first && b.IsEffectivelyVisible);
        Assert.Equal("Show more of Reviewer 1's review", NameOf(toggle));
        toggle.Command!.Execute(null);
        Assert.Equal(first.Review.Text, first.Text);
        Assert.Equal("Show less of Reviewer 1's review", NameOf(toggle));
        Assert.False(reviews.Items[2].IsLong);

        // Show more reviews: the next page, after the ones showing.
        var more = view.GetVisualDescendants().OfType<Button>().Single(b => NameOf(b) == "Show more reviews");
        Assert.True(more.IsEffectivelyVisible);
        more.Command!.Execute(null);
        await Until(() => reviews.Items.Count == 8);
        Assert.Contains(store.Requests, r => r.Contains("orderBy=MostHelpful&skipItems=6"));
        Assert.Same(first, reviews.Items[0]);

        // Newest first: the list starts again in that order.
        view.GetVisualDescendants().OfType<RadioButton>().Single(r => NameOf(r) == "Newest reviews first").IsChecked = true;
        await Until(() => reviews.Items.Count == 4 && !reviews.IsLoading);
        Assert.True(reviews.IsNewest);
        Assert.Equal("Very functional and easy to use", reviews.Items[0].Title);
        Assert.Contains(store.Requests, r => r.Contains("orderBy=MostRecent") && !r.Contains("skipItems"));
        Assert.Equal(reviews.Items.OrderByDescending(r => r.Review.SubmittedUtc), reviews.Items);
    }

    [AvaloniaFact]
    public async Task Reviews_that_dont_come_say_so_and_Try_again_brings_them()
    {
        var failing = true;
        var store = new BrowsingUiTests.FakeStore
        {
            Routes =
            {
                ["dsx.mp.microsoft.com/v9.0/products/"] = Answer(Fixture("sf-product.json")),
                ["/ratings/summary/"] = Answer(Fixture("sf-rating-summary.json")),
                ["/ratings/product/"] = _ => Task.FromResult(failing ? "" : Fixture("sf-reviews.json")),
            },
        };
        using var s = Open(store);
        s.Vm.OpenApp(Terminal);
        var page = (AppDetailsViewModel)s.Vm.CurrentPage;
        await Until(() => page.Reviews.Error is not null);
        Assert.Equal("The Store didn't send the reviews. Try again in a moment.", page.Reviews.Error);
        Assert.False(page.Reviews.CanShowMore);

        failing = false;
        page.Reviews.RetryCommand.Execute(null);
        await Until(() => page.Reviews.Items.Count == 4);
        Assert.Null(page.Reviews.Error);
    }

    [AvaloniaFact]
    public async Task An_app_nobody_rated_says_so_without_an_empty_breakdown()
    {
        var store = new BrowsingUiTests.FakeStore
        {
            Routes =
            {
                ["dsx.mp.microsoft.com/v9.0/products/"] = Answer(Fixture("sf-product.json")),
                ["/ratings/summary/"] = Answer(Fixture("sf-rating-summary-none.json")),
                ["/ratings/product/"] = Answer(Fixture("sf-reviews-none.json")),
            },
        };
        using var s = Open(store);
        s.Vm.OpenApp(Terminal);
        var reviews = ((AppDetailsViewModel)s.Vm.CurrentPage).Reviews;
        await Until(() => reviews.IsEmpty && !reviews.SummaryLoading);

        Assert.Equal("No ratings or reviews yet.", reviews.EmptyText);
        Assert.False(reviews.ShowBreakdown);
        Assert.False(reviews.HasReviews);
        Assert.False(reviews.ShowMoreVisible);
        await Settle(200);
        var view = s.Window.GetVisualDescendants().OfType<RatingsView>().Single(v => v.DataContext == reviews);
        Assert.Contains(view.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "No ratings or reviews yet." && t.IsEffectivelyVisible);
        Assert.DoesNotContain(view.GetVisualDescendants().OfType<RadioButton>(), r => r.IsEffectivelyVisible);
    }

    [AvaloniaFact]
    public async Task In_the_narrowest_window_the_breakdown_sits_above_the_reviews_and_nothing_runs_off_the_edge()
    {
        using var _ = new UsEnglish();
        var store = ReviewsStore();
        using var s = Open(store);
        s.Window.Width = s.Window.MinWidth;
        var (_, view) = await OpenReviews(s);
        var body = view.FindControl<Grid>("Body")!;
        var breakdown = view.FindControl<StackPanel>("Breakdown")!;
        var list = view.FindControl<StackPanel>("ReviewList")!;

        Assert.Contains("narrow", body.Classes);
        Assert.True(list.Bounds.Top >= breakdown.Bounds.Bottom, "the reviews should come under the breakdown");
        foreach (var part in view.GetVisualDescendants().OfType<Control>().Where(c => c.IsEffectivelyVisible && c is TextBlock or Button or StarRating or ShareBar))
        {
            var right = part.TranslatePoint(new Point(part.Bounds.Width, 0), view)!.Value.X;
            Assert.True(right <= view.Bounds.Width + 0.5, $"{part.GetType().Name} '{(part as TextBlock)?.Text}' runs to {right:0}, past {view.Bounds.Width:0}");
        }

        // Wide again: side by side.
        s.Window.Width = 1280;
        await Settle(300);
        Assert.DoesNotContain("narrow", body.Classes);
        Assert.True(list.Bounds.Left >= breakdown.Bounds.Right);
    }

    [AvaloniaFact]
    public async Task Categories_paging_and_reviews_have_plain_names_for_every_button()
    {
        var store = ReviewsStore();
        store.Routes["/api/Reco/GetCollectionFiltersList?listName=TopFree&mediaType=Apps"] = Answer(Fixture("web-categories-apps.json"));
        store.Routes["category="] = Answer(Fixture("sf-chart-category.json"));
        store.Routes["/recommendations/collections/"] = Answer(Page(1, 60, 500));
        using var s = Open(store);
        var problems = new List<string>();

        s.Vm.Navigate(NavItem.Apps);
        await Until(() => s.Vm.Apps.HasCategories && s.Vm.Apps.Items.Count > 0);
        await Settle(300);
        problems.AddRange(Unnamed(s.Window).Select(p => $"Apps: {p}"));

        s.Vm.OpenCategory(ProductKind.App, s.Vm.Apps.Categories[0]);
        await Until(() => s.Vm.CurrentPage is BrowseViewModel { Items.Count: > 0 });
        await Settle(300);
        problems.AddRange(Unnamed(s.Window).Select(p => $"Category: {p}"));

        await OpenReviews(s);
        problems.AddRange(Unnamed(s.Window).Select(p => $"App page: {p}"));

        Assert.True(problems.Count == 0, "Read without a proper name:\n" + string.Join("\n", problems.Distinct()));
    }

    private static List<(int Level, string Text)> Headings(Control view) =>
        view.GetVisualDescendants().OfType<TextBlock>()
            .Where(t => t.IsEffectivelyVisible)
            .Select(t => (HeadingLevel(t), t.Text ?? ""))
            .Where(h => h.Item1 > 0)
            .ToList();

    [Fact]
    public void A_few_ratings_among_many_show_as_under_one_percent_not_none()
    {
        var tiny = new RatingBar(2, 3, 3 / 1000.0);

        Assert.Equal("<1%", tiny.PercentText);
        Assert.Equal("2 stars, less than 1% of ratings", tiny.AccessibleName);
        Assert.Equal("0%", new RatingBar(1, 0, 0).PercentText);
        Assert.Equal("1 star, 0% of ratings", new RatingBar(1, 0, 0).AccessibleName);
    }

    // ── Folding a long review ──

    [Fact]
    public void A_short_review_shows_whole()
    {
        Assert.Null(ReviewItemViewModel.Fold("Works well."));
        Assert.Null(ReviewItemViewModel.Fold(new string('a', ReviewItemViewModel.FoldAbove)));
        Assert.Null(ReviewItemViewModel.Fold(null));
    }

    [Fact]
    public void A_long_review_is_cut_at_a_word_and_ends_in_an_ellipsis()
    {
        var text = string.Join(' ', Enumerable.Repeat("lovely", 80));
        var folded = ReviewItemViewModel.Fold(text)!;

        Assert.EndsWith("lovely…", folded);
        Assert.True(folded.Length <= ReviewItemViewModel.FoldTo + 1);
        Assert.StartsWith(folded[..^1], text);
    }

    [Fact]
    public void A_review_of_many_short_lines_shows_its_first_few()
    {
        var text = string.Join('\n', Enumerable.Range(1, 9).Select(i => $"Line {i}."));
        var folded = ReviewItemViewModel.Fold(text)!;

        Assert.Equal("Line 1.\nLine 2.\nLine 3.\nLine 4.\nLine 5…", folded);
    }
}
