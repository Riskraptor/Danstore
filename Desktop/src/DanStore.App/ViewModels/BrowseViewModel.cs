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

/// <summary>Apps or Games: the Store's charts, as a grid.</summary>
public sealed partial class BrowseViewModel : PageViewModel
{
    private const int ChartSize = 60;
    private readonly ProductKind _kind;
    private readonly string _noun;
    private readonly Dictionary<string, IReadOnlyList<AppCardViewModel>> _cache = new(StringComparer.OrdinalIgnoreCase);
    private int _version;
    private bool _answered;
    private bool _hiddenByFreeOnly;

    public BrowseViewModel(MainViewModel main, ProductKind kind) : base(main)
    {
        _kind = kind;
        var noun = _noun = kind == ProductKind.Game ? "games" : "apps";
        Charts =
        [
            new("TopFree", $"Top free"),
            new("toptrendingvariant", "Trending"),
            new("BestRated", "Best rated"),
            new("MostPopular", "Most popular"),
            new("NewAndRising", "New and rising"),
            new("TopPaid", "Top paid"),
            new("TopGrossing", "Top grossing"),
        ];
        Charts[0].IsSelected = true;
        Subtitle = kind == ProductKind.Game
            ? "Free games and the charts, straight from the Microsoft Store."
            : $"The most useful {noun} for your PC, installed in one click.";
    }

    public override string Title => _kind == ProductKind.Game ? "Games" : "Apps";
    public override NavItem Nav => _kind == ProductKind.Game ? NavItem.Games : NavItem.Apps;
    public string Subtitle { get; }

    public IReadOnlyList<ChartChoice> Charts { get; }
    public ObservableCollection<AppCardViewModel> Items { get; } = [];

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

    partial void OnFreeOnlyChanged(bool value) => _ = SafeLoadAsync();

    public override void OnActivated()
    {
        base.OnActivated();
        foreach (var item in Items) item.Sync(Services);
        Services.State.Changed += Sync;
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
        var chart = Selected;
        StaleNote = null;
        if (_cache.TryGetValue(chart.Id, out var known))
        {
            Show(known);
            return;
        }

        // The copy saved last time, at once; then the Store's current one, in place.
        var saved = await Services.Store.CachedCollectionAsync(chart.Id, _kind, ChartSize);
        if (version != _version) return;
        var shown = saved is null ? [] : Cards(saved.Value.Apps, []);
        Show(shown);
        try
        {
            var collection = await Services.Store.GetCollectionAsync(chart.Id, _kind, ChartSize, CancellationToken.None);
            if (version != _version) return;
            var cards = Cards(collection.Apps, shown);
            _cache[chart.Id] = cards;
            Show(cards);
            if (cards.Count == 0 && !FreeOnly) Log.Info($"Chart {chart.Id} ({_kind}) came back empty");
        }
        catch (Exception ex) when (saved is not null)
        {
            if (version != _version) return;
            Log.Warn($"Chart {chart.Id} ({_kind}): {ex.Message}");
            StaleNote = StaleNoteFor(ex);
        }
    }

    /// <summary>Cards for <paramref name="apps"/>, reusing the ones already shown so their tiles stay.</summary>
    private static List<AppCardViewModel> Cards(IReadOnlyList<AppCard> apps, IReadOnlyList<AppCardViewModel> reuse)
    {
        var old = new Dictionary<AppCard, AppCardViewModel>();
        foreach (var card in reuse) old.TryAdd(card.Card, card);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return apps.Where(a => seen.Add(a.ProductId)).Select(a => old.GetValueOrDefault(a) ?? new AppCardViewModel(a)).ToList();
    }

    private void Show(IReadOnlyList<AppCardViewModel> cards)
    {
        var visible = cards.Where(c => !FreeOnly || c.Card.IsFree).ToList();
        foreach (var card in visible) card.Sync(Services);
        Items.SyncTo(visible, ReferenceEquals, c => c);
        _answered = true;
        _hiddenByFreeOnly = visible.Count == 0 && cards.Count > 0;
        foreach (var name in new[] { nameof(ShowSkeleton), nameof(IsEmpty), nameof(EmptyTitle), nameof(EmptyMessage), nameof(EmptyActionText) })
            OnPropertyChanged(name);
    }

    [RelayCommand]
    private async Task Refresh()
    {
        _cache.Remove(Selected.Id);
        await SafeLoadAsync();
    }

    protected override Task RetryAsync() => Refresh();
}
