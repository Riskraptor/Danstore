using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DanStore.App.Services;
using DanStore.Core;
using DanStore.Core.Store;

namespace DanStore.App.ViewModels;

/// <summary>A big featured banner on Home.</summary>
public sealed partial class HeroItem(AppCardViewModel app, string heroUrl, string? tagline) : ObservableObject
{
    public AppCardViewModel App { get; } = app;
    public string HeroUrl { get; } = heroUrl;
    public string? Tagline { get; } = tagline;
    [ObservableProperty] private bool _isCurrent;
}

/// <summary>A horizontal row of apps ("Trending apps", "Top free games"…).</summary>
public sealed class AppRow(string title, string collectionId, ProductKind kind, IReadOnlyList<AppCardViewModel> apps)
{
    public string Title { get; } = title;
    public string CollectionId { get; } = collectionId;
    public ProductKind Kind { get; } = kind;
    public IReadOnlyList<AppCardViewModel> Apps { get; } = apps;
}

/// <summary>A curated set of apps that installs in one click.</summary>
public sealed partial class StarterPack(string title, string description, string glyph, IReadOnlyList<string> productIds) : ObservableObject
{
    public string Title { get; } = title;
    public string Description { get; } = description;
    public string Glyph { get; } = glyph;
    public IReadOnlyList<string> ProductIds { get; } = productIds;
    public string CountText => $"{ProductIds.Count} apps";

    [ObservableProperty] private IReadOnlyList<string> _icons = [];
}

public sealed partial class HomeViewModel : PageViewModel
{
    // Featured banners: popular free apps whose listings carry wide artwork.
    private static readonly (string Id, string Tagline)[] Featured =
    [
        ("9NCBCSZSJRSB", "Millions of songs and podcasts, free."),
        ("9N0DX20HK701", "Tabs, panes and themes for every shell."),
        ("9PP3C07GTVRH", "Free 3D creation for everyone."),
        ("9WZDNCRFJ3TJ", "Watch anywhere. Download to watch offline."),
        ("9NXQXXLFST89", "Stream the stories you love."),
        ("9MV0B5HZVK9Z", "Your games, friends and Game Pass in one place."),
        ("9PKTQ5699M62", "Your photos and files, on every device."),
    ];

    public static readonly IReadOnlyList<StarterPack> Packs =
    [
        new("Developer", "Terminal, VS Code, PowerToys, Python and Ubuntu.", "</>",
            ["9N0DX20HK701", "XP9KHM4BK9FZ7Q", "XP89DCGQ3K6VLD", "9PNRBTZXMB4Z", "9PDXGNCFSCZV"]),
        new("Everyday", "Chat, music, films and a fast browser.", "☀",
            ["9NKSQGP7F2NH", "9NZTWSQNTD0S", "9NCBCSZSJRSB", "9WZDNCRFJ3TJ", "XPDM1ZW6815MQM", "9NZVDKPMR9RD"]),
        new("Work", "Meetings, chat and a password safe.", "▣",
            ["XP99J3KP4XZ4VV", "XP8BT8DW290MPQ", "XP8K2L36VP0QMB", "XPDC2RH70K22MN"]),
        new("Creators", "Edit video, record, mix audio and model in 3D.", "✦",
            ["9P1J8S7CCWWT", "XPFFH613W8V6LV", "XP8K0J757HHRDW", "9PP3C07GTVRH"]),
    ];

    private readonly DispatcherTimer _rotate;

    public HomeViewModel(MainViewModel main) : base(main)
    {
        _rotate = new DispatcherTimer(TimeSpan.FromSeconds(8), DispatcherPriority.Background, (_, _) => NextHero());
    }

    public override string Title => "Home";
    public override NavItem Nav => NavItem.Home;

    public ObservableCollection<HeroItem> Heroes { get; } = [];
    public ObservableCollection<AppRow> Rows { get; } = [];
    public IReadOnlyList<StarterPack> StarterPacks => Packs;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Hero), nameof(HasHero))]
    private int _heroIndex;

    public HeroItem? Hero => Heroes.Count > 0 ? Heroes[Math.Clamp(HeroIndex, 0, Heroes.Count - 1)] : null;

    partial void OnHeroIndexChanged(int value) => MarkCurrentHero();

    private void MarkCurrentHero()
    {
        for (var i = 0; i < Heroes.Count; i++) Heroes[i].IsCurrent = i == HeroIndex;
    }
    public bool HasHero => Heroes.Count > 0;
    public bool ShowHeroSkeleton => IsLoading && Heroes.Count == 0;
    public bool ShowRowsSkeleton => IsLoading && Rows.Count == 0;

    protected override void OnLoadingChanged()
    {
        OnPropertyChanged(nameof(ShowHeroSkeleton));
        OnPropertyChanged(nameof(ShowRowsSkeleton));
    }

    public string Greeting => DateTime.Now.Hour switch
    {
        < 5 => "Good evening",
        < 12 => "Good morning",
        < 17 => "Good afternoon",
        _ => "Good evening",
    };

    public override void OnActivated()
    {
        base.OnActivated();
        Sync();
        Services.State.Changed += Sync;
        _rotate.Start();
    }

    public override void OnDeactivated()
    {
        Services.State.Changed -= Sync;
        _rotate.Stop();
    }

    private void Sync()
    {
        foreach (var hero in Heroes) hero.App.Sync(Services);
        foreach (var row in Rows)
        {
            foreach (var app in row.Apps) app.Sync(Services);
        }
    }

    protected override async Task LoadAsync()
    {
        var store = Services.Store;
        var rows = new (string Title, string Id, ProductKind Kind)[]
        {
            ("Must-have free apps", "TopFree", ProductKind.App),
            ("Trending apps", "toptrendingvariant", ProductKind.App),
            ("Top free games", "TopFree", ProductKind.Game),
            ("Best rated apps", "BestRated", ProductKind.App),
            ("New and rising", "NewAndRising", ProductKind.App),
        };

        var heroTask = LoadHeroesAsync();
        var rowTasks = rows.Select(r => store.GetCollectionAsync(r.Id, r.Kind, 24, CancellationToken.None)).ToArray();
        var packTask = LoadPackIconsAsync();

        // Show each row as soon as it arrives, in order.
        var failures = 0;
        for (var i = 0; i < rows.Length; i++)
        {
            try
            {
                var collection = await rowTasks[i];
                var cards = collection.Apps.Select(a => new AppCardViewModel(a)).ToList();
                foreach (var card in cards) card.Sync(Services);
                if (cards.Count > 0) Rows.Add(new AppRow(rows[i].Title, rows[i].Id, rows[i].Kind, cards));
                if (Rows.Count == 1) StartupTimer.MarkAfterRender("home content");
                OnPropertyChanged(nameof(ShowRowsSkeleton));
            }
            catch (Exception ex)
            {
                failures++;
                Log.Warn($"Home row {rows[i].Id}: {ex.Message}");
                if (failures == rows.Length) throw;
            }
        }
        await heroTask;
        await packTask;
        StartupTimer.HomeComplete();
    }

    private async Task LoadHeroesAsync()
    {
        try
        {
            var products = await Services.Store.Catalog.GetProductsAsync(Featured.Select(f => f.Id), Services.Store.Market, CancellationToken.None);
            foreach (var (id, tagline) in Featured)
            {
                var p = products.FirstOrDefault(x => x.ProductId.Equals(id, StringComparison.OrdinalIgnoreCase));
                if (p?.HeroUrl is null || p.IsPaid) continue;
                var card = new AppCardViewModel(new AppCard(p.ProductId, p.Title, p.Publisher, p.IconUrl, null, null, "Free", 0,
                    p.IsGame ? ProductKind.Game : ProductKind.App, p.Category, tagline, false));
                card.Sync(Services);
                Heroes.Add(new HeroItem(card, p.HeroUrl, tagline));
            }
            MarkCurrentHero();
            OnPropertyChanged(nameof(Hero));
            OnPropertyChanged(nameof(HasHero));
            OnPropertyChanged(nameof(ShowHeroSkeleton));
        }
        catch (Exception ex)
        {
            Log.Warn($"Featured: {ex.Message}");
        }
    }

    private async Task LoadPackIconsAsync()
    {
        try
        {
            var ids = Packs.SelectMany(p => p.ProductIds).Distinct().ToList();
            var products = await Services.Store.Catalog.GetProductsAsync(ids.Where(i => !StoreIds.IsWin32ProductId(i)), Services.Store.Market, CancellationToken.None);
            var icons = products.Where(p => p.IconUrl is not null).ToDictionary(p => p.ProductId, p => p.IconUrl!, StringComparer.OrdinalIgnoreCase);
            // Desktop (XP…) apps aren't in the catalog service; ask the storefront.
            foreach (var id in ids.Where(StoreIds.IsWin32ProductId))
            {
                try
                {
                    var details = await Services.Store.Storefront.GetProductAsync(id, Services.Store.Market, CancellationToken.None);
                    if (details?.IconUrl is { } icon) icons[id] = icon;
                }
                catch (Exception ex)
                {
                    Log.Warn($"Pack icon {id}: {ex.Message}");
                }
            }
            foreach (var pack in Packs)
            {
                pack.Icons = pack.ProductIds.Select(id => icons.GetValueOrDefault(id)).OfType<string>().Take(5).ToList();
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"Pack icons: {ex.Message}");
        }
    }

    [RelayCommand]
    private void NextHero()
    {
        if (Heroes.Count > 1) HeroIndex = (HeroIndex + 1) % Heroes.Count;
    }

    [RelayCommand]
    private void PreviousHero()
    {
        if (Heroes.Count > 1) HeroIndex = (HeroIndex - 1 + Heroes.Count) % Heroes.Count;
        _rotate.Stop();
        _rotate.Start();
    }

    [RelayCommand]
    private void ShowHero(HeroItem item) => HeroIndex = Heroes.IndexOf(item);

    [RelayCommand]
    private void OpenRow(AppRow row)
    {
        var browse = row.Kind == ProductKind.Game ? Main.Games : Main.Apps;
        browse.Select(row.CollectionId);
        Main.NavigateTo(browse);
    }

    [RelayCommand]
    private void OpenPack(StarterPack pack) => Main.NavigateTo(new PackViewModel(Main, pack));

    [RelayCommand]
    private async Task Retry()
    {
        Rows.Clear();
        Heroes.Clear();
        await SafeLoadAsync();
        Sync();
    }
}
