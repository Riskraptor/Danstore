using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DanStore.Core.Store;

namespace DanStore.App.ViewModels;

public enum SearchFilter { All, Apps, Games }

public sealed partial class SearchViewModel : PageViewModel
{
    private readonly List<AppCardViewModel> _all = [];
    private string? _cursor;
    private bool _received;

    public SearchViewModel(MainViewModel main, string query) : base(main)
    {
        Query = query;
        main.SearchText = query;
    }

    public string Query { get; }
    public override string Title => $"Results for “{Query}”";

    public ObservableCollection<AppCardViewModel> Results { get; } = [];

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

    public string CountText => Results.Count == 0 ? "" : CanLoadMore ? $"Showing {Results.Count}" : $"{Results.Count} results";

    partial void OnFilterChanged(SearchFilter value) => Apply();
    partial void OnFreeOnlyChanged(bool value) => Apply();

    public override void OnActivated()
    {
        base.OnActivated();
        Main.SearchText = Query;
        Sync();
        Services.State.Changed += Sync;
    }

    public override void OnDeactivated() => Services.State.Changed -= Sync;

    private void Sync()
    {
        foreach (var r in _all) r.Sync(Services);
    }

    protected override async Task LoadAsync()
    {
        var page = await Services.Store.SearchAsync(Query, null, CancellationToken.None);
        Add(page);
    }

    [RelayCommand]
    private async Task LoadMore()
    {
        if (_cursor is null || IsLoadingMore) return;
        IsLoadingMore = true;
        try
        {
            Add(await Services.Store.SearchAsync(Query, _cursor, CancellationToken.None));
        }
        catch (Exception ex)
        {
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
        Results.Clear();
        foreach (var r in _all)
        {
            if (Filter == SearchFilter.Apps && r.Card.Kind != ProductKind.App) continue;
            if (Filter == SearchFilter.Games && r.Card.Kind != ProductKind.Game) continue;
            if (FreeOnly && !r.Card.IsFree) continue;
            Results.Add(r);
        }
        IsEmpty = _received && Results.Count == 0;
        OnPropertyChanged(nameof(CountText));
    }
}
