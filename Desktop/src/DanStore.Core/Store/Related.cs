using System.Text.Json;

namespace DanStore.Core.Store;

/// <summary>The apps for the row near the foot of an app's page, and where they came from.</summary>
/// <param name="Category">Null for the Store website's related apps; the app's category when its top free chart stands in.</param>
public sealed record RelatedList(IReadOnlyList<AppCard> Apps, string? Category)
{
    public static readonly RelatedList None = new([], null);
}

/// <summary>
/// "People also like" on an app's page. The storefront service names a list
/// of related products in every page it sends, but answers it with nothing;
/// the Store's website has its own ("Discover more"). Without that, the top
/// free apps (or games) in the app's first category stand in, leaving out the
/// app itself, and the row says so ("Popular in Music"). Without a category
/// either, there is nothing to show.
/// </summary>
public static class RelatedApps
{
    private const string WebUrl = "https://apps.microsoft.com";

    public static async Task<RelatedList> GetAsync(StoreService store, AppDetails details, int count, CancellationToken ct)
    {
        var id = details.ProductId;
        var name = details.Categories.FirstOrDefault(c => !string.IsNullOrWhiteSpace(c))?.Trim();
        try
        {
            // One more than needed: the list can name the app itself (it does for Halo Infinite).
            var json = await store.Http.GetStringAsync(WebsiteUrl(id, details.Kind, store.Market, count + 1), ct).ConfigureAwait(false);
            var cards = Parse(json, id);
            if (cards.Count > 0) return new RelatedList(cards.Take(count).ToList(), null);
            Log.Warn($"{id}: the Store's website has no related apps for it");
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            Log.Warn($"{id}: no related apps from the Store's website ({Log.Causes(ex)})");
            // Nothing to fall back to: a failure, not "nothing to show", so the page asks again later.
            if (name is null) throw;
        }

        if (name is null) return RelatedList.None;
        var category = await store.FindCategoryAsync(details.Kind, name, ct).ConfigureAwait(false);
        var chart = await store.GetCollectionAsync("TopFree", details.Kind, count + 1, category.Id, 0, ct).ConfigureAwait(false);
        return new RelatedList(chart.Apps.Where(a => !string.Equals(a.ProductId, id, StringComparison.OrdinalIgnoreCase)).Take(count).ToList(), name);
    }

    internal static string WebsiteUrl(string productId, ProductKind kind, StoreMarket market, int count) =>
        $"{WebUrl}/api/Reco/GetRelatedProductsList/{Uri.EscapeDataString(productId)}?noItems={count}&pgNo=1" +
        $"&productType={(kind == ProductKind.Game ? "Game" : "Application")}&gl={market.Market}&hl={market.Locale}";

    /// <summary>The website's list as cards, without <paramref name="excludeId"/> and without repeats.</summary>
    public static IReadOnlyList<AppCard> Parse(string? json, string excludeId)
    {
        using var doc = StorefrontClient.Parse(json);
        if (doc?.RootElement is not { ValueKind: JsonValueKind.Object } root) return [];
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { excludeId };
        var cards = new List<AppCard>();
        foreach (var item in root.Items("productsList"))
        {
            var id = item.Str("productId");
            var title = item.Str("title");
            if (id is null || title is null || !seen.Add(id)) continue;
            var rating = item.Num("averageRating");
            var isGame = item.Bool("isGame") || string.Equals(item.Str("productFamilyName"), "Games", StringComparison.OrdinalIgnoreCase);
            cards.Add(new AppCard(
                id.ToUpperInvariant(),
                title,
                item.Str("publisherName"),
                Json.AbsoluteUrl(item.Str("iconUrl")),
                rating is > 0 and <= 5 ? Math.Round(rating.Value, 1) : null,
                item.Str("ratingCountFormatted") is { } count && count != "0" ? count : null,
                item.Str("displayPrice"),
                item.Dec("price"),
                isGame ? ProductKind.Game : ProductKind.App,
                item.Strings("categories").FirstOrDefault(),
                item.Str("description"),
                StoreIds.IsWin32ProductId(id)));
        }
        return cards;
    }
}
