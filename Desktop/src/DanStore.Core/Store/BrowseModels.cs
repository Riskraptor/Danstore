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

/// <summary>An app the Store suggests while someone types.</summary>
public sealed record SuggestedApp(string ProductId, string Title, string? IconUrl, string? Subtitle, ProductKind Kind);

/// <summary>What the Store suggests for the letters typed so far: apps, and fuller search terms.</summary>
public sealed record Suggestions(IReadOnlyList<SuggestedApp> Apps, IReadOnlyList<string> Terms)
{
    public static readonly Suggestions None = new([], []);
    public bool IsEmpty => Apps.Count == 0 && Terms.Count == 0;
}
