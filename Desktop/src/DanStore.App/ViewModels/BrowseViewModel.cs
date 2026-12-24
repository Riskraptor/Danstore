using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DanStore.Core;
using DanStore.Core.Store;

namespace DanStore.App.ViewModels;

public sealed partial class ChartChoice(string id, string title) : ObservableObject
{
    public string Id { get; } = id;
    public string Title { get; } = title;
    [ObservableProperty] private bool _isSelected;
}

/// <summary>
/// Apps or Games: the Store's charts, as a grid that keeps going as it's
/// scrolled, and the categories (or genres) to narrow them to. A category's
/// page is one of these too, with that category's charts.
/// </summary>
public sealed partial class BrowseViewModel : PageViewModel
{
    /// <summary>The first page of a chart: as many as ever, so it comes as fast (and from the same saved copy).</summary>
    internal const int ChartSize = 60;

    /// <summary>Each page after the first.</summary>
    internal const int PageSize = 60;

    // Pages that add nothing to see (apps this PC can't run, or paid ones with Free only on)
    // are skipped past, but only a few at a time: the next scroll asks for more.
    private const int MaxQuietPages = 4;

    private readonly ProductKind _kind;
    private readonly string _noun;
    private readonly Dictionary<string, Chart> _charts = new(StringComparer.OrdinalIgnoreCase);
    private StoreCategory? _category;
    private bool _categoryFound;
    private Chart? _shown;
    private int _version;
    private bool _answered;
    private bool _hiddenByFreeOnly;
    private bool _loadingCategories;

    /// <summary>A chart as far as it has been scrolled, and where its next page starts.</summary>
    private sealed class Chart
    {
        public List<AppCardViewModel> Cards { get; set; } = [];
        public HashSet<string> Seen { get; } = new(StringComparer.OrdinalIgnoreCase);
        public int NextSkip { get; set; }
        public int? Total { get; set; }
        public bool Loading { get; set; }
        public string? Error { get; set; }
        public bool HasMore => Total is { } total && NextSkip < total;
    }

    public BrowseViewModel(MainViewModel main, ProductKind kind) : this(main, kind, null, false)
    {
    }

    /// <param name="category">The category whose charts to show; null for Apps or Games themselves.</param>
    /// <param name="found">
    /// Whether <paramref name="category"/> came from the Store's list. One named on
    /// an app's page is looked up there first (its name may be in another language).
    /// </param>
    public BrowseViewModel(MainViewModel main, ProductKind kind, StoreCategory? category, bool found = true) : base(main)
    {
        _kind = kind;
        _category = category;
        _categoryFound = found;
        var noun = _noun = kind == ProductKind.Game ? "games" : "apps";
        Charts = category is null
            ?
            [
                new("TopFree", "Top free"),
                new("toptrendingvariant", "Trending"),
                new("BestRated", "Best rated"),
                new("MostPopular", "Most popular"),
                new("NewAndRising", "New and rising"),
                new("TopPaid", "Top paid"),
                new("TopGrossing", "Top grossing"),
            ]
            // The charts the Store narrows to a category.
            : [new("TopFree", "Top free"), new("TopPaid", "Top paid"), new("BestRated", "Best rated")];
        Charts[0].IsSelected = true;
        Title = category?.Title ?? (kind == ProductKind.Game ? "Games" : "Apps");
        Subtitle = category is not null
            ? $"The top {noun} in this {(kind == ProductKind.Game ? "genre" : "category")}, from the Microsoft Store."
            : kind == ProductKind.Game
                ? "Free games and the charts, straight from the Microsoft Store."
                : $"The most useful {noun} for your PC, installed in one click.";
        CategoriesTitle = kind == ProductKind.Game ? "Genres" : "Categories";
    }

    public override string Title { get; }
    public override NavItem Nav => _kind == ProductKind.Game ? NavItem.Games : NavItem.Apps;
    public string Subtitle { get; }
    public ProductKind Kind => _kind;

    /// <summary>The category this page shows, or null on Apps and Games.</summary>
    public StoreCategory? Category => _category;

    public IReadOnlyList<ChartChoice> Charts { get; }
    public ObservableCollection<AppCardViewModel> Items { get; } = [];

    /// <summary>The categories (or genres) on Apps and Games; none on a category's own page.</summary>
    public ObservableCollection<StoreCategory> Categories { get; } = [];
    public bool HasCategories => Categories.Count > 0;
    public string CategoriesTitle { get; }

    [ObservableProperty] private bool _freeOnly;

    private ChartChoice Selected => Charts.First(c => c.IsSelected);

    /// <summary>Placeholders only when there is nothing to show yet (a saved copy shows at once instead).</summary>
    public bool ShowSkeleton => IsLoading && Items.Count == 0;

    protected override void OnLoadingChanged()
    {
        OnPropertyChanged(nameof(ShowSkeleton));
        OnPropertyChanged(nameof(IsEmpty));
    }

    /// <summary>
    /// The chart came back with nothing to show: never a blank page, but a
    /// line saying why and the button that helps.
    /// </summary>
    public bool IsEmpty => _answered && !IsLoading && Error is null && Items.Count == 0;

    public string EmptyTitle => _hiddenByFreeOnly ? $"No free {_noun} in this chart" : "Nothing in this chart right now";

    public string EmptyMessage => _hiddenByFreeOnly
        ? "Nothing to show here with Free only turned on."
        : $"The Store isn't listing any {_noun} here at the moment. Try again later, or pick another chart.";

    public string EmptyActionText => _hiddenByFreeOnly ? "Turn off Free only" : "Try again";

    /// <summary>The chart goes on past what's showing: scrolling near the end asks for the next page.</summary>
    public bool CanLoadMore => _shown is { HasMore: true };

    /// <summary>The next page is on its way (the loading row at the end of the grid).</summary>
    public bool IsLoadingMore => _shown is { Loading: true };

    /// <summary>Why the next page didn't come, shown with Try again at the end of the grid.</summary>
    public string? MoreError => _shown is { Loading: false, Error: { } error } ? error : null;

    public string LoadingMoreText => $"Loading more {_noun}…";

    /// <summary>What the empty page's button does: turn off Free only, or ask the Store again.</summary>
    [RelayCommand]
    private Task EmptyAction()
    {
        if (!_hiddenByFreeOnly) return Refresh();
        FreeOnly = false;
        return Task.CompletedTask;
    }

    public void Select(string chartId)
    {
        var chart = Charts.FirstOrDefault(c => c.Id.Equals(chartId, StringComparison.OrdinalIgnoreCase));
        if (chart is null || chart.IsSelected) return;
        foreach (var c in Charts) c.IsSelected = ReferenceEquals(c, chart);
        _ = SafeLoadAsync();
    }

    [RelayCommand]
    private void Choose(ChartChoice chart) => Select(chart.Id);

    [RelayCommand]
    private void OpenCategory(StoreCategory category) => Main.OpenCategory(_kind, category);

    partial void OnFreeOnlyChanged(bool value) => _ = SafeLoadAsync();

    public override void OnActivated()
    {
        base.OnActivated();
        foreach (var item in Items) item.Sync(Services);
        Services.State.Changed += Sync;
        if (_category is null && Categories.Count == 0) _ = LoadCategoriesAsync();
    }

    public override void OnDeactivated() => Services.State.Changed -= Sync;

    public override void OnNetworkRestored()
    {
        if (NeedsRetry) _ = Refresh();
    }

    private void Sync()
    {
        foreach (var item in Items) item.Sync(Services);
    }

    protected override async Task LoadAsync()
    {
        var version = ++_version;
        var choice = Selected;
        StaleNote = null;
        if (!_categoryFound && _category is { } named)
        {
            _category = await Services.Store.FindCategoryAsync(_kind, named.Title, CancellationToken.None);
            _categoryFound = true;
            if (version != _version) return;
        }
        if (_charts.TryGetValue(choice.Id, out var known))
        {
            Show(known, known.Cards);
            return;
        }

        // The copy saved last time, at once; then the Store's current one, in place.
        var category = _category?.Id;
        var saved = await Services.Store.CachedCollectionAsync(choice.Id, _kind, ChartSize, category);
        if (version != _version) return;
        var shown = saved is null ? [] : Cards(saved.Value.Apps, []);
        Show(null, shown);
        try
        {
            var collection = await Services.Store.GetCollectionAsync(choice.Id, _kind, ChartSize, category, 0, CancellationToken.None);
            if (version != _version) return;
            var chart = new Chart { Cards = Cards(collection.Apps, shown), NextSkip = ChartSize, Total = collection.Total };
            foreach (var card in chart.Cards) chart.Seen.Add(card.ProductId);
            _charts[choice.Id] = chart;
            Show(chart, chart.Cards);
            if (chart.Cards.Count == 0 && !FreeOnly) Log.Info($"Chart {choice.Id} ({_kind}{(category is null ? "" : ", " + category)}) came back empty");
        }
        catch (Exception ex) when (saved is not null)
        {
            if (version != _version) return;
            Log.Warn($"Chart {choice.Id} ({_kind}): {Log.Causes(ex)}");
            StaleNote = StaleNoteFor(ex);
        }
    }

    /// <summary>The view saw the end of the grid coming: the next page, unless the last try failed (Try again does that).</summary>
    public void ScrolledNearEnd()
    {
        if (CanLoadMore && !IsLoadingMore && MoreError is null) LoadMoreCommand.Execute(null);
    }

    /// <summary>The chart's next page, added to the end of the grid.</summary>
    [RelayCommand]
    private async Task LoadMore()
    {
        if (_shown is not { HasMore: true, Loading: false } chart || IsLoading) return;
        var choice = Selected;
        var category = _category?.Id;
        chart.Loading = true;
        chart.Error = null;
        NotifyPaging(chart);
        try
        {
            for (var page = 0; page < MaxQuietPages && chart.HasMore; page++)
            {
                var next = await Services.Store.GetCollectionAsync(choice.Id, _kind, PageSize, category, chart.NextSkip, CancellationToken.None);
                // A page of nothing at all isn't the end: the Store client asks again, then throws.
                // Skipped by what was asked for: a page leaves out apps that don't suit this PC.
                chart.NextSkip += PageSize;
                chart.Total = next.Total;
                var added = Cards(next.Apps.Where(a => chart.Seen.Add(a.ProductId)).ToList(), []);
                if (added.Count == 0) continue;
                chart.Cards = [.. chart.Cards, .. added];
                if (ReferenceEquals(_shown, chart)) Show(chart, chart.Cards);
                if (added.Any(Visible)) break;
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"More of chart {choice.Id} ({_kind}) from {chart.NextSkip}: {Log.Causes(ex)}");
            chart.Error = Describe(ex);
        }
        finally
        {
            chart.Loading = false;
            NotifyPaging(chart);
        }
    }

    private void NotifyPaging(Chart chart)
    {
        if (!ReferenceEquals(_shown, chart)) return;
        OnPropertyChanged(nameof(CanLoadMore));
        OnPropertyChanged(nameof(IsLoadingMore));
        OnPropertyChanged(nameof(MoreError));
    }

    /// <summary>Cards for <paramref name="apps"/>, reusing the ones already shown so their tiles stay.</summary>
    private static List<AppCardViewModel> Cards(IReadOnlyList<AppCard> apps, IReadOnlyList<AppCardViewModel> reuse)
    {
        var old = new Dictionary<AppCard, AppCardViewModel>();
        foreach (var card in reuse) old.TryAdd(card.Card, card);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return apps.Where(a => seen.Add(a.ProductId)).Select(a => old.GetValueOrDefault(a) ?? new AppCardViewModel(a)).ToList();
    }

    private bool Visible(AppCardViewModel card) => !FreeOnly || card.Card.IsFree;

    /// <param name="chart">The chart the cards are from; null for a saved copy, which doesn't go on.</param>
    private void Show(Chart? chart, IReadOnlyList<AppCardViewModel> cards)
    {
        _shown = chart;
        var visible = cards.Where(Visible).ToList();
        foreach (var card in visible) card.Sync(Services);
        // A new page only adds to the end, so the tiles already showing stay put.
        Items.SyncTo(visible, ReferenceEquals, c => c);
        _answered = true;
        _hiddenByFreeOnly = visible.Count == 0 && cards.Count > 0;
        foreach (var name in new[] { nameof(ShowSkeleton), nameof(IsEmpty), nameof(EmptyTitle), nameof(EmptyMessage), nameof(EmptyActionText),
                     nameof(CanLoadMore), nameof(IsLoadingMore), nameof(MoreError) })
            OnPropertyChanged(name);
    }

    /// <summary>
    /// The categories: the list saved last time at once, then the Store's own
    /// when that is old. Then, in the background, any the Store lists but has
    /// no apps in are taken out (see <see cref="StoreService.WithoutEmptyCategoriesAsync"/>).
    /// </summary>
    private async Task LoadCategoriesAsync()
    {
        if (_loadingCategories) return;
        _loadingCategories = true;
        try
        {
            var store = Services.Store;
            var saved = await store.CachedCategoriesAsync(_kind);
            IReadOnlyList<StoreCategory>? categories = saved?.Value;
            if (categories is not null) ShowCategories(await store.WithoutKnownEmptyCategoriesAsync(_kind, categories));
            if (saved is not { IsFresh: true })
            {
                categories = await store.GetCategoriesAsync(_kind, CancellationToken.None);
                ShowCategories(await store.WithoutKnownEmptyCategoriesAsync(_kind, categories));
            }
            if (categories is { Count: > 0 }) ShowCategories(await store.WithoutEmptyCategoriesAsync(_kind, categories, CancellationToken.None));
        }
        catch (Exception ex)
        {
            // The charts work without them: the row just doesn't show.
            Log.Info($"Categories ({_kind}): {Log.Causes(ex)}");
        }
        finally
        {
            _loadingCategories = false;
        }
    }

    private void ShowCategories(IReadOnlyList<StoreCategory> categories)
    {
        if (categories.Count == 0) return;
        Categories.SyncTo(categories.ToList(), (a, b) => a == b, c => c);
        OnPropertyChanged(nameof(HasCategories));
    }

    [RelayCommand]
    private async Task Refresh()
    {
        _charts.Remove(Selected.Id);
        if (_category is null && Categories.Count == 0) _ = LoadCategoriesAsync();
        await SafeLoadAsync();
    }

    protected override Task RetryAsync() => Refresh();

    protected override void ForgetFailure() => _charts.Remove(Selected.Id);
}
