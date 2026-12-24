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
public sealed class AppRow(string title, string collectionId, ProductKind kind, int order)
{
    public string Title { get; } = title;
    public string CollectionId { get; } = collectionId;
    public ProductKind Kind { get; } = kind;

    /// <summary>Where the row sits on Home (rows can arrive in any order).</summary>
    public int Order { get; } = order;

    public ObservableCollection<AppCardViewModel> Apps { get; } = [];

    /// <summary>The row's apps in the Store's order, before <see cref="LeadWithNew"/>.</summary>
    public IReadOnlyList<AppCard> Source { get; private set; } = [];

    /// <summary>How many tiles of a row count as "already seen" for the rows below it.</summary>
    public const int Lead = 8;

    /// <summary>Brings the row up to date in place: unchanged tiles stay as they are.</summary>
    public void Update(IReadOnlyList<AppCard> cards, AppServices services, IReadOnlySet<string>? shownAbove = null)
    {
        Source = cards;
        Apps.SyncTo(LeadWithNew(cards, shownAbove), (vm, card) => vm.Card == card, card =>
        {
            var vm = new AppCardViewModel(card);
            vm.Sync(services);
            return vm;
        });
    }

    /// <summary>
    /// The Store's lists overlap ("Must-have free apps" and "Trending apps" both
    /// start with WhatsApp, ChatGPT, Instagram…), so apps a row above already
    /// shows move to the end of this one: each row opens with something new.
    /// </summary>
    public static IReadOnlyList<AppCard> LeadWithNew(IReadOnlyList<AppCard> cards, IReadOnlySet<string>? shownAbove)
    {
        if (shownAbove is not { Count: > 0 }) return cards;
        return cards.Where(c => !shownAbove.Contains(c.ProductId))
            .Concat(cards.Where(c => shownAbove.Contains(c.ProductId)))
            .ToList();
    }
}

/// <summary>A curated set of apps that installs in one click.</summary>
public sealed partial class StarterPack(string title, string description, string glyph, IReadOnlyList<string> productIds) : ObservableObject
{
    public string Title { get; } = title;
    public string Description { get; } = description;
    public string Glyph { get; } = glyph;
    public IReadOnlyList<string> ProductIds { get; } = productIds;
    public string CountText => $"{ProductIds.Count} apps";

    /// <summary>What a screen reader says for the pack's card: "Open the Essentials pack. 6 apps. The basics most people want."</summary>
    public string AccessibleName => $"Open the {Title} pack. {CountText}. {Description}";

    [ObservableProperty] private IReadOnlyList<PackIcon> _icons = [];
}

/// <summary>One of the icons along the top of a starter pack's card.</summary>
public sealed record PackIcon(string ProductId, string Url);

public sealed partial class HomeViewModel : PageViewModel
{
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
    private HomeFeed? _feed;
    private bool _active;
    private bool _heroHeld;

    public HomeViewModel(MainViewModel main) : base(main)
    {
        _rotate = new DispatcherTimer(TimeSpan.FromSeconds(8), DispatcherPriority.Background, (_, _) => Advance());
        Motion.Changed += UpdateRotation;
        // Start-up began reading the saved copy before the window existed.
        // Home shows it as the window opens (LoadAsync), not before: building
        // the rows then overlaps the first frame's set-up instead of holding
        // up the window, and they are still in that first frame.
        _feed = Services.TakeHomeFeed();
    }

    public override string Title => "Home";
    public override NavItem Nav => NavItem.Home;

    public ObservableCollection<HeroItem> Heroes { get; } = [];
    public ObservableCollection<AppRow> Rows { get; } = [];
    public IReadOnlyList<StarterPack> StarterPacks => Packs;
    public bool StoreAvailable => Main.StoreAvailable;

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

    /// <summary>Whether the banners are turning by themselves right now.</summary>
    public bool IsRotating => _rotate.IsEnabled;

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
        if (Rows.Count > 0) StartupTimer.MarkAfterRender("home content");
        base.OnActivated();
        Sync();
        Services.State.Changed += Sync;
        if (Services.Sources is { } sources) sources.Changed += SyncSourceRows;
        SyncSourceRows();
        _active = true;
        UpdateRotation();
    }

    public override void OnDeactivated()
    {
        Services.State.Changed -= Sync;
        if (Services.Sources is { } sources) sources.Changed -= SyncSourceRows;
        _active = false;
        UpdateRotation();
    }

    public override void OnNetworkRestored()
    {
        if (NeedsRetry) _ = Retry();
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
        if (!Main.StoreAvailable)
        {
            // Linux and macOS: no Microsoft Store, so Home is the maker's apps and the hand-picked rows.
            await LoadSourceRowsAsync();
            return;
        }
        var feed = Interlocked.Exchange(ref _feed, null) ?? new HomeFeed(Services.Store, CancellationToken.None);
        StaleNote = null;
        // Beside the Store's rows: the maker's apps and the hand-picked ones (HomeViewModel.Sources.cs).
        _ = LoadSourceRowsAsync();

        // What DanStore saw last time, at once (nothing is replaced that is already showing).
        try
        {
            await Task.WhenAll(feed.CachedRows.Cast<Task>().Append(feed.CachedHeroes).Append(feed.CachedPacks));
        }
        catch (Exception ex)
        {
            Log.Warn($"Home's saved copy: {Log.Causes(ex)}");
        }
        ShowSaved(feed);
        if (Rows.Count > 0) StartupTimer.MarkAfterRender("home content");

        // Then the Store's current answer, updating the page in place as each
        // row arrives (in whatever order they come: a slow row holds up no other).
        Exception? failure = null;
        var failed = 0;
        var waiting = new List<Task<AppCollection>>(feed.FreshRows);
        while (waiting.Count > 0)
        {
            var done = await Task.WhenAny(waiting);
            waiting.Remove(done);
            var i = Array.IndexOf(feed.FreshRows, done);
            try
            {
                ShowRow(i, (await done).Apps);
                StartupTimer.MarkAfterRender("home content");
            }
            catch (Exception ex)
            {
                failed++;
                failure = ex;
                Log.Warn($"Home row {HomeFeed.Rows[i].Id}: {Log.Causes(ex)}");
            }
        }
        if (failed == 0) StartupTimer.MarkAfterRender("home fresh");

        try
        {
            ShowHeroes(await feed.FreshHeroes);
        }
        catch (Exception ex)
        {
            Log.Warn($"Featured: {Log.Causes(ex)}");
        }
        try
        {
            ShowPackIcons(await feed.FreshPacks);
        }
        catch (Exception ex)
        {
            Log.Warn($"Pack icons: {Log.Causes(ex)}");
        }

        if (failed == HomeFeed.Rows.Length && failure is not null)
        {
            // Nothing saved either: say so. Otherwise keep the old copy and a note.
            if (Rows.Count == 0) throw failure;
            StaleNote = StaleNoteFor(failure);
        }
        StartupTimer.HomeComplete();
    }

    /// <summary>Shows the saved copy where nothing is showing yet.</summary>
    private void ShowSaved(HomeFeed feed)
    {
        for (var i = 0; i < HomeFeed.Rows.Length; i++)
        {
            if (Rows.Any(r => r.Order == i)) continue;
            if (feed.CachedRows[i] is { IsCompletedSuccessfully: true, Result: { } saved }) ShowRow(i, saved.Value.Apps);
        }
        if (Heroes.Count == 0 && feed.CachedHeroes is { IsCompletedSuccessfully: true, Result: { } heroes }) ShowHeroes(heroes.Value);
        if (feed.CachedPacks is { IsCompletedSuccessfully: true, Result: { } packs } && Packs.All(p => p.Icons.Count == 0)) ShowPackIcons(packs.Value);
    }

    private void ShowRow(int order, IReadOnlyList<AppCard> cards)
    {
        if (cards.Count == 0) return;
        var row = Rows.FirstOrDefault(r => r.Order == order);
        if (row is null)
        {
            var (title, id, kind) = HomeFeed.Rows[order];
            row = new AppRow(title, id, kind, order);
            row.Update(cards, Services, ShownAbove(order));
            Rows.Insert(Rows.Count(r => r.Order < order), row);
            OnPropertyChanged(nameof(ShowRowsSkeleton));
        }
        else
        {
            row.Update(cards, Services, ShownAbove(order));
        }
        // The rows below lead with what this one doesn't already show.
        foreach (var below in Rows.Where(r => r.Order > order).ToList())
            below.Update(below.Source, Services, ShownAbove(below.Order));
    }

    /// <summary>The apps at the start of every row above this one.</summary>
    private HashSet<string> ShownAbove(int order) =>
        Rows.Where(r => r.Order < order).SelectMany(r => r.Apps.Take(AppRow.Lead).Select(a => a.ProductId))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

    private void ShowHeroes(IReadOnlyList<ProductSummary> products)
    {
        var heroes = new List<(ProductSummary Product, string Tagline)>();
        foreach (var (id, tagline) in HomeFeed.Featured)
        {
            var p = products.FirstOrDefault(x => x.ProductId.Equals(id, StringComparison.OrdinalIgnoreCase));
            if (p?.HeroUrl is null || p.IsPaid) continue;
            heroes.Add((p, tagline));
        }
        if (heroes.Count == 0) return;

        // Stay on the banner being shown, wherever it ends up.
        var current = Hero?.App.ProductId;
        var before = Hero;
        Heroes.SyncTo(heroes,
            (item, h) => item.App.ProductId == h.Product.ProductId && item.HeroUrl == h.Product.HeroUrl && item.App.Title == h.Product.Title && item.App.IconUrl == h.Product.IconUrl,
            h =>
            {
                var p = h.Product;
                var card = new AppCardViewModel(new AppCard(p.ProductId, p.Title, p.Publisher, p.IconUrl, null, null, "Free", 0, p.Kind, p.Category, h.Tagline, false));
                card.Sync(Services);
                return new HeroItem(card, p.HeroUrl!, h.Tagline);
            });
        var index = current is null ? 0 : Heroes.ToList().FindIndex(h => h.App.ProductId == current);
        HeroIndex = Math.Max(0, index);
        MarkCurrentHero();
        if (!ReferenceEquals(before, Hero)) OnPropertyChanged(nameof(Hero));
        OnPropertyChanged(nameof(HasHero));
        OnPropertyChanged(nameof(ShowHeroSkeleton));
        UpdateRotation();
    }

    private static void ShowPackIcons(IReadOnlyList<ProductSummary> products)
    {
        var icons = products.Where(p => p.IconUrl is not null).ToDictionary(p => p.ProductId, p => p.IconUrl!, StringComparer.OrdinalIgnoreCase);
        foreach (var pack in Packs)
        {
            var list = pack.ProductIds
                .Select(id => icons.TryGetValue(id, out var url) ? new PackIcon(id, url) : null)
                .OfType<PackIcon>().Take(5).ToList();
            // Only when something changed, so the icons don't blink.
            if (list.Count > 0 && !list.SequenceEqual(pack.Icons)) pack.Icons = list;
        }
    }

    // ── Banner rotation ──

    /// <summary>
    /// The pointer is over the banner, or keyboard focus is inside it: hold
    /// still, so it doesn't change under the reader (or take a focused button
    /// away).
    /// </summary>
    public void HoldHero(bool held)
    {
        if (_heroHeld == held) return;
        _heroHeld = held;
        UpdateRotation();
    }

    private void UpdateRotation()
    {
        var run = _active && !_heroHeld && !Motion.IsReduced && Heroes.Count > 1;
        if (run == _rotate.IsEnabled) return;
        if (run) _rotate.Start();
        else _rotate.Stop();
        OnPropertyChanged(nameof(IsRotating));
    }

    /// <summary>Starts the wait for the next turn again after the user picked a banner.</summary>
    private void RestartRotation()
    {
        if (!_rotate.IsEnabled) return;
        _rotate.Stop();
        _rotate.Start();
    }

    private void Advance()
    {
        if (Heroes.Count > 1) HeroIndex = (HeroIndex + 1) % Heroes.Count;
    }

    [RelayCommand]
    private void NextHero()
    {
        Advance();
        RestartRotation();
    }

    [RelayCommand]
    private void PreviousHero()
    {
        if (Heroes.Count > 1) HeroIndex = (HeroIndex - 1 + Heroes.Count) % Heroes.Count;
        RestartRotation();
    }

    [RelayCommand]
    private void ShowHero(HeroItem item)
    {
        HeroIndex = Heroes.IndexOf(item);
        RestartRotation();
    }

    [RelayCommand]
    private void OpenRow(AppRow row)
    {
        var browse = row.Kind == ProductKind.Game ? Main.Games : Main.Apps;
        browse.Select(row.CollectionId);
        Main.NavigateTo(browse);
    }

    [RelayCommand]
    private void OpenPack(StarterPack pack) => Main.NavigateTo(new PackViewModel(Main, pack));

    /// <summary>Asks the Store again, keeping what is showing until the answer arrives.</summary>
    [RelayCommand]
    private async Task Retry()
    {
        if (IsLoading) return;
        await SafeLoadAsync();
        Sync();
    }

    protected override Task RetryAsync() => Retry();
}
