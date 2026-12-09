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
    private readonly ProductKind _kind;
    private readonly Dictionary<string, IReadOnlyList<AppCardViewModel>> _cache = new(StringComparer.OrdinalIgnoreCase);
    private int _version;

    public BrowseViewModel(MainViewModel main, ProductKind kind) : base(main)
    {
        _kind = kind;
        var noun = kind == ProductKind.Game ? "games" : "apps";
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

    private void Sync()
    {
        foreach (var item in Items) item.Sync(Services);
    }

    protected override async Task LoadAsync()
    {
        var version = ++_version;
        var chart = Selected;
        if (!_cache.TryGetValue(chart.Id, out var cards))
        {
            Items.Clear();
            var collection = await Services.Store.GetCollectionAsync(chart.Id, _kind, 60, CancellationToken.None);
            cards = collection.Apps.Select(a => new AppCardViewModel(a)).ToList();
            _cache[chart.Id] = cards;
        }
        if (version != _version) return;
        Items.Clear();
        foreach (var card in cards.Where(c => !FreeOnly || c.Card.IsFree))
        {
            card.Sync(Services);
            Items.Add(card);
        }
        if (Items.Count == 0 && !FreeOnly) Log.Info($"Chart {chart.Id} ({_kind}) came back empty");
    }

    [RelayCommand]
    private async Task Refresh()
    {
        _cache.Remove(Selected.Id);
        await SafeLoadAsync();
    }
}
