namespace DanStore.Core.Store;

/// <summary>Just enough about a product to show it on a banner or as a small icon.</summary>
public sealed record ProductSummary(
    string ProductId,
    string Title,
    string? Publisher,
    string? IconUrl,
    string? HeroUrl,
    ProductKind Kind,
    string? Category,
    bool IsPaid);

/// <summary>
/// A category of apps or a genre of games. <paramref name="Id"/> is the name
/// the storefront's charts take (always English: "Photo &amp; video");
/// <paramref name="Title"/> is the name shown, in the Store's language.
/// </summary>
public sealed record StoreCategory(string Id, string Title)
{
    /// <summary>
    /// The category an app's page names, by its shown name or its id, in
    /// <paramref name="known"/>; null when the list doesn't have it.
    /// </summary>
    public static StoreCategory? Find(IEnumerable<StoreCategory>? known, string name)
    {
        var wanted = name.Trim();
        // Case aside: the Store writes "Personal Finance" in one place and "Personal finance" in another.
        return wanted.Length == 0 ? null : known?.FirstOrDefault(c =>
            c.Title.Equals(wanted, StringComparison.OrdinalIgnoreCase) || c.Id.Equals(wanted, StringComparison.OrdinalIgnoreCase));
    }
}

/// <summary>
/// Which categories' charts were checked for apps (by <see cref="StoreCategory.Id"/>),
/// when the first of them was, and which had none.
/// </summary>
public sealed record CategoryCheck(DateTime CheckedUtc, List<string> Checked, List<string> Empty);

/// <summary>An app the Store suggests while someone types.</summary>
public sealed record SuggestedApp(string ProductId, string Title, string? IconUrl, string? Subtitle, ProductKind Kind);

/// <summary>What the Store suggests for the letters typed so far: apps, and fuller search terms.</summary>
public sealed record Suggestions(IReadOnlyList<SuggestedApp> Apps, IReadOnlyList<string> Terms)
{
    public static readonly Suggestions None = new([], []);
    public bool IsEmpty => Apps.Count == 0 && Terms.Count == 0;
}
