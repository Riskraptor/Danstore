using DanStore.Core.Store;

namespace DanStore.App.ViewModels;

/// <summary>
/// Everything Home shows, asked for all at once: the copy saved last time
/// (read off the UI thread, ready in milliseconds) and a fresh copy from
/// the Store (rows, banners and pack icons in parallel). At start-up this
/// begins before the window is set up, so both are on their way early.
/// </summary>
public sealed class HomeFeed
{
    public const int RowSize = 24;

    public static readonly (string Title, string Id, ProductKind Kind)[] Rows =
    [
        ("Must-have free apps", "TopFree", ProductKind.App),
        ("Trending apps", "toptrendingvariant", ProductKind.App),
        ("Top free games", "TopFree", ProductKind.Game),
        ("Best rated apps", "BestRated", ProductKind.App),
        ("New and rising", "NewAndRising", ProductKind.App),
    ];

    /// <summary>Featured banners: popular free apps whose listings carry wide artwork.</summary>
    public static readonly (string Id, string Tagline)[] Featured =
    [
        ("9NCBCSZSJRSB", "Millions of songs and podcasts, free."),
        ("9N0DX20HK701", "Tabs, panes and themes for every shell."),
        ("9PP3C07GTVRH", "Free 3D creation for everyone."),
        ("9WZDNCRFJ3TJ", "Watch anywhere. Download to watch offline."),
        ("9NXQXXLFST89", "Stream the stories you love."),
        ("9MV0B5HZVK9Z", "Your games, friends and Game Pass in one place."),
        ("9PKTQ5699M62", "Your photos and files, on every device."),
    ];

    public static IReadOnlyList<string> FeaturedIds { get; } = Featured.Select(f => f.Id).ToList();

    public static IReadOnlyList<string> PackIds { get; } = HomeViewModel.Packs.SelectMany(p => p.ProductIds).Distinct().ToList();

    public HomeFeed(StoreService store, CancellationToken ct)
    {
        CachedRows = Rows.Select(r => store.CachedCollectionAsync(r.Id, r.Kind, RowSize)).ToArray();
        CachedHeroes = store.CachedSummariesAsync(FeaturedIds);
        CachedPacks = store.CachedSummariesAsync(PackIds);
        FreshRows = Rows.Select(r => store.GetCollectionAsync(r.Id, r.Kind, RowSize, ct)).ToArray();
        FreshHeroes = store.GetSummariesAsync(FeaturedIds, ct);
        FreshPacks = store.GetSummariesAsync(PackIds, ct);
    }

    public Task<Cached<AppCollection>?>[] CachedRows { get; }
    public Task<Cached<List<ProductSummary>>?> CachedHeroes { get; }
    public Task<Cached<List<ProductSummary>>?> CachedPacks { get; }
    public Task<AppCollection>[] FreshRows { get; }
    public Task<IReadOnlyList<ProductSummary>> FreshHeroes { get; }
    public Task<IReadOnlyList<ProductSummary>> FreshPacks { get; }

    /// <summary>True once the saved copy has been read (whether or not there was one).</summary>
    public bool CacheRead => CachedRows.All(t => t.IsCompleted) && CachedHeroes.IsCompleted && CachedPacks.IsCompleted;
}
