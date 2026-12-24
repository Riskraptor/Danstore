using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DanStore.App.Services;
using DanStore.Core;
using DanStore.Core.Feedback;
using DanStore.Core.Settings;
using DanStore.Core.Store;

namespace DanStore.App.ViewModels;

public enum SearchFilter { All, Apps, Games }

public sealed partial class SearchViewModel : PageViewModel
{
    /// <summary>How many of the first results get their pages fetched ahead, for a quick open.</summary>
    public const int PrefetchCount = 3;

    /// <summary>The size of the icons on tiles (the AppTile template uses it, on Home and Apps too).</summary>
    public const int TileIconWidth = 60;

    /// <summary>The size of the icons in list rows (the AppListItem template uses it).</summary>
    public const int ListIconWidth = 56;

    /// <summary>The size the results' icons are shown at in <paramref name="layout"/>.</summary>
    public static int IconWidth(ResultsLayout layout) => layout == ResultsLayout.List ? ListIconWidth : TileIconWidth;

    /// <summary>How many of the first results get their icons fetched ahead: about a window's worth.</summary>
    public static int IconsAhead(ResultsLayout layout) => layout == ResultsLayout.List ? 8 : 12;

    /// <summary>The icons of the first results, fetched while the person is still typing.</summary>
    public static IEnumerable<string> IconsToFetchAhead(SearchPage page, ResultsLayout layout) =>
        page.Results.Select(r => r.IconUrl).OfType<string>().Where(url => url.Length > 0).Take(IconsAhead(layout));

    private readonly List<AppCardViewModel> _all = [];
    private CancellationTokenSource _cts = new();
    private string? _cursor;
    private bool _received;
    private bool _interrupted;
    private bool _moreFailed;

    public SearchViewModel(MainViewModel main, string query) : base(main)
    {
        Query = query;
        main.SearchText = query;
        _layout = main.Services.Settings.SearchLayout;
    }

    public string Query { get; }
    public override string Title => $"Results for “{Query}”";

    public ObservableCollection<AppCardViewModel> Results { get; } = [];

    // ── The other sources (winget, Scoop, Homebrew, the maker's apps…) ──

    /// <summary>The same words searched in every other source, one row per app with every source that has it.</summary>
    public ObservableCollection<PackageCardViewModel> SourceResults { get; } = [];

    /// <summary>"All", then each source that found something, with its count: pick one to see only its apps.</summary>
    public ObservableCollection<SourceFilterChip> SourceFilters { get; } = [];

    private List<PackageCardViewModel> _sourceAll = [];
    private bool _sourcesInterrupted;
    private string? _sourceFilter;
    private bool _showAllSources;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowSources))] private bool _isSearchingSources;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowSources))] private string? _sourcesNote;
    [ObservableProperty] private bool _canShowMoreSources;

    public bool ShowSources => Services.Sources is not null && (IsSearchingSources || _sourceAll.Count > 0 || SourcesNote is not null);
    public bool HasSourceFilters => SourceFilters.Count > 2;
    public string SourcesCountText => _sourceAll.Count == 0 ? "" : Fmt.Plural(_sourceAll.Count, "app");

    /// <summary>How many rows from other sources show before "Show more".</summary>
    public const int SourceResultsShown = 30;

    private async Task SearchSourcesAsync(CancellationToken ct)
    {
        if (Services.Sources is not { } sources) return;
        IsSearchingSources = true;
        try
        {
            var found = await sources.Hub.SearchAsync(Query, ct);
            _sourceAll = found.Hits.Select(h => Main.PackageCard(h.Best, h.Offers)).ToList();
            BuildSourceFilters();
            ApplySourceFilter();
            SourcesNote = found.Unanswered.Count == 0 ? null
                : $"{string.Join(", ", found.Unanswered)} didn't answer in time, so {(found.Unanswered.Count == 1 ? "its" : "their")} apps aren't here. Search again in a moment.";
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            _sourcesInterrupted = true;
        }
        catch (Exception ex)
        {
            Log.Warn($"Searching other sources for \"{Query}\": {Log.Causes(ex)}");
            SourcesNote = "The other sources couldn't be searched just now. Try again in a moment.";
        }
        finally
        {
            IsSearchingSources = false;
            OnPropertyChanged(nameof(ShowSources));
            OnPropertyChanged(nameof(SourcesCountText));
            Apply();
        }
    }

    private void BuildSourceFilters()
    {
        SourceFilters.Clear();
        SourceFilters.Add(new SourceFilterChip(null, $"All {_sourceAll.Count}", ChooseSourceFilter) { IsChosen = true });
        var counts = _sourceAll.SelectMany(c => c.Offers.Select(o => o.Source)).GroupBy(s => s, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(g => g.Count());
        foreach (var group in counts) SourceFilters.Add(new SourceFilterChip(group.Key, $"{Main.SourceName(group.Key)} {group.Count()}", ChooseSourceFilter));
        _sourceFilter = null;
        OnPropertyChanged(nameof(HasSourceFilters));
    }

    private void ChooseSourceFilter(SourceFilterChip chip)
    {
        foreach (var other in SourceFilters.Where(f => f != chip)) other.IsChosen = false;
        _sourceFilter = chip.Source;
        _showAllSources = false;
        ApplySourceFilter();
    }

    private void ApplySourceFilter()
    {
        var matching = _sourceAll.Where(c => _sourceFilter is null || c.Offers.Any(o => string.Equals(o.Source, _sourceFilter, StringComparison.OrdinalIgnoreCase))).ToList();
        var shown = _showAllSources ? matching : matching.Take(SourceResultsShown).ToList();
        SourceResults.Clear();
        foreach (var card in shown) SourceResults.Add(card);
        CanShowMoreSources = shown.Count < matching.Count;
    }

    [RelayCommand]
    private void ShowMoreSources()
    {
        _showAllSources = true;
        ApplySourceFilter();
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowTiles), nameof(ShowList), nameof(TileResults), nameof(ListResults))]
    private ResultsLayout _layout;

    public bool ShowTiles { get => Layout == ResultsLayout.Tiles; set { if (value) Layout = ResultsLayout.Tiles; } }
    public bool ShowList { get => Layout == ResultsLayout.List; set { if (value) Layout = ResultsLayout.List; } }

    /// <summary>
    /// The results for whichever view is on screen. The other view gets none,
    /// so it makes no cards and fetches no icons at its own size.
    /// </summary>
    public ObservableCollection<AppCardViewModel>? TileResults => ShowTiles ? Results : null;
    public ObservableCollection<AppCardViewModel>? ListResults => ShowList ? Results : null;

    partial void OnLayoutChanged(ResultsLayout value)
    {
        if (Services.Settings.SearchLayout == value) return;
        Services.Settings.SearchLayout = value;
        Services.SaveSettings();
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAll), nameof(IsApps), nameof(IsGames))]
    private SearchFilter _filter;

    [ObservableProperty] private bool _freeOnly;
    [ObservableProperty] private bool _canLoadMore;
    [ObservableProperty] private bool _isLoadingMore;
    [ObservableProperty] private bool _isEmpty;

    public bool IsAll { get => Filter == SearchFilter.All; set { if (value) Filter = SearchFilter.All; } }
    public bool IsApps { get => Filter == SearchFilter.Apps; set { if (value) Filter = SearchFilter.Apps; } }
    public bool IsGames { get => Filter == SearchFilter.Games; set { if (value) Filter = SearchFilter.Games; } }

    public string CountText => Results.Count == 0 ? "" : CanLoadMore ? $"Showing {Results.Count}" : Fmt.Plural(Results.Count, "result");

    /// <summary>Results came, but the Free only switch hides every one of the chosen kind.</summary>
    private bool HiddenByFreeOnly => FreeOnly && _all.Any(OfKind);

    public string EmptyTitle => _all.Count == 0 ? "Nothing matched"
        : HiddenByFreeOnly ? "Nothing free matched"
        : $"No {(Filter == SearchFilter.Games ? "games" : "apps")} matched";

    public string EmptyMessage => _all.Count == 0 ? "Try a different spelling, fewer words, or paste the app's Store link."
        : HiddenByFreeOnly ? "Nothing to show here with Free only turned on."
        : "Other results came up for these words.";

    /// <summary>The way out of an empty page, when there is one.</summary>
    public string? EmptyActionText => _all.Count == 0 ? null
        : HiddenByFreeOnly ? "Turn off Free only"
        : "Show all results";

    [RelayCommand]
    private void EmptyAction()
    {
        if (HiddenByFreeOnly) FreeOnly = false;
        else Filter = SearchFilter.All;
    }

    /// <summary>Nothing at all came up for these words: they can be sent as a suggestion.</summary>
    public bool CanSuggest => IsEmpty && _all.Count == 0;

    /// <summary>Can't find it? Suggest this app: the form, with the words already in it.</summary>
    [RelayCommand]
    private void SuggestApp() =>
        Main.OpenFeedback(FeedbackKind.AppSuggestion, new FeedbackPrefill(AppName: Query, Message: $"I'd like DanStore to have: {Query}"));

    partial void OnFilterChanged(SearchFilter value) => Apply();
    partial void OnFreeOnlyChanged(bool value) => Apply();

    public override void OnActivated()
    {
        base.OnActivated();
        Main.SearchText = Query;
        // Back to an earlier search: shown the way chosen since.
        Layout = Services.Settings.SearchLayout;
        Sync();
        Services.State.Changed += Sync;
        if (Services.Sources is { } sources) sources.Changed += Sync;
        // Left before the answer came: ask again now that the page is back.
        if (_interrupted && !IsLoading)
        {
            _interrupted = false;
            _sourcesInterrupted = false;
            _ = SafeLoadAsync();
        }
        else if (_sourcesInterrupted && !IsSearchingSources)
        {
            _sourcesInterrupted = false;
            _ = SearchSourcesAsync(_cts.Token);
        }
    }

    /// <summary>Another search or page replaced this one: its requests are no longer wanted.</summary>
    public override void OnDeactivated()
    {
        Services.State.Changed -= Sync;
        if (Services.Sources is { } sources) sources.Changed -= Sync;
        _cts.Cancel();
        _cts.Dispose();
        _cts = new CancellationTokenSource();
    }

    public override void OnNetworkRestored()
    {
        if (NeedsRetry && !_received) _ = SafeLoadAsync();
    }

    private void Sync()
    {
        foreach (var r in _all) r.Sync(Services);
        foreach (var r in _sourceAll) r.Sync(Services);
    }

    /// <summary>The Microsoft Store's results and filters (Windows); elsewhere only the other sources answer.</summary>
    public bool StoreAvailable => Main.StoreAvailable;
    public string SourcesHeading => StoreAvailable ? "From other sources" : "Apps";

    protected override async Task LoadAsync()
    {
        var ct = _cts.Token;
        if (!StoreAvailable)
        {
            await SearchSourcesAsync(ct);
            _received = !ct.IsCancellationRequested;
            Apply();
            return;
        }
        // Side by side with the Store: a slow package manager never holds up the Store's results.
        _ = SearchSourcesAsync(ct);
        try
        {
            Add(await Services.Store.SearchAsync(Query, null, ct));
            foreach (var r in _all.Take(PrefetchCount)) Services.Details.Prefetch(r.ProductId);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            _interrupted = true;
        }
    }

    /// <summary>
    /// The list was scrolled near its end: the next page, unless the last try
    /// failed (then only "Show more results" asks again, so errors don't repeat).
    /// </summary>
    public void ScrolledNearEnd()
    {
        if (!_moreFailed && CanLoadMore && !IsLoadingMore) LoadMoreCommand.Execute(null);
    }

    /// <summary>The next page of results.</summary>
    [RelayCommand]
    private async Task LoadMore()
    {
        if (_cursor is null || IsLoadingMore) return;
        IsLoadingMore = true;
        var ct = _cts.Token;
        try
        {
            Add(await Services.Store.SearchAsync(Query, _cursor, ct));
            _moreFailed = false;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            _moreFailed = true;
            Log.Warn($"More results for \"{Query}\": {Log.Causes(ex)}");
            Main.Toast(ToastKind.Error, "Couldn't load more results", Describe(ex));
        }
        finally
        {
            IsLoadingMore = false;
        }
    }

    private void Add(SearchPage page)
    {
        foreach (var card in page.Results)
        {
            if (_all.Any(a => a.ProductId == card.ProductId)) continue;
            var vm = new AppCardViewModel(card);
            vm.Sync(Services);
            _all.Add(vm);
        }
        _received = true;
        _cursor = page.NextCursor;
        CanLoadMore = _cursor is not null;
        Apply();
    }

    private void Apply()
    {
        var visible = _all.Where(r => OfKind(r) && (!FreeOnly || r.Card.IsFree)).ToList();
        // A new page only adds to the end; a filter change only removes or restores rows.
        Results.SyncTo(visible, ReferenceEquals, r => r);
        // Found only elsewhere: the other sources' rows say so, not "Nothing matched".
        IsEmpty = _received && Results.Count == 0 && SourceResults.Count == 0 && !IsSearchingSources;
        foreach (var name in new[] { nameof(CountText), nameof(EmptyTitle), nameof(EmptyMessage), nameof(EmptyActionText), nameof(CanSuggest) })
            OnPropertyChanged(name);
    }

    private bool OfKind(AppCardViewModel r) =>
        (Filter != SearchFilter.Apps || r.Card.Kind == ProductKind.App) &&
        (Filter != SearchFilter.Games || r.Card.Kind == ProductKind.Game);
}

/// <summary>A source to narrow the other sources' results to ("winget 12"), or all of them.</summary>
public sealed partial class SourceFilterChip(string? source, string label, Action<SourceFilterChip> chosen) : ObservableObject
{
    public string? Source { get; } = source;
    public string Label { get; } = label;

    [ObservableProperty] private bool _isChosen;

    partial void OnIsChosenChanged(bool value)
    {
        if (value) chosen(this);
    }
}
