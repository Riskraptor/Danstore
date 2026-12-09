namespace DanStore.Core.Store;

public enum ProductKind
{
    App,
    Game,
}

/// <summary>An app as it appears in lists: search results, charts, collections.</summary>
public sealed record AppCard(
    string ProductId,
    string Title,
    string? Publisher,
    string? IconUrl,
    double? Rating,
    string? RatingCount,
    string? DisplayPrice,
    decimal? Price,
    ProductKind Kind,
    string? Category,
    string? Description,
    bool IsWin32)
{
    public bool IsFree => Price is null or 0 || string.Equals(DisplayPrice, "Free", StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// A page of a chart or collection. <paramref name="Total"/> is how long the
/// whole chart is, as the Store says; null when it sent no page at all.
/// </summary>
public sealed record AppCollection(string Id, string Title, IReadOnlyList<AppCard> Apps, int? Total = null);

public sealed record SearchPage(IReadOnlyList<AppCard> Results, string? NextCursor);

public sealed record StoreImage(string Purpose, string Url, int Width, int Height);

/// <summary>Everything the app page shows about a product.</summary>
public sealed record AppDetails
{
    public required string ProductId { get; init; }
    public required string Title { get; init; }
    public string? Publisher { get; init; }
    public string? Developer { get; init; }
    public string? Description { get; init; }
    public string? ShortDescription { get; init; }
    public double? Rating { get; init; }
    public long? RatingCount { get; init; }
    public string? DisplayPrice { get; init; }
    public decimal? Price { get; init; }
    public ProductKind Kind { get; init; }
    public IReadOnlyList<string> Categories { get; init; } = [];
    public string? IconUrl { get; init; }
    public string? HeroUrl { get; init; }
    public IReadOnlyList<string> Screenshots { get; init; } = [];
    /// <summary>The screenshots with their sizes (0 when the Store didn't say).</summary>
    public IReadOnlyList<StoreImage> ScreenshotImages { get; init; } = [];
    public DateTime? LastUpdatedUtc { get; init; }
    public DateTime? ReleasedUtc { get; init; }
    public string? Website { get; init; }
    public string? PrivacyUrl { get; init; }
    public string? SupportUrl { get; init; }
    public string? Version { get; init; }
    public string? WhatsNew { get; init; }
    public IReadOnlyList<string> Features { get; init; } = [];
    public IReadOnlyList<string> Permissions { get; init; } = [];
    public IReadOnlyList<string> Architectures { get; init; } = [];
    public IReadOnlyList<string> PackageFamilyNames { get; init; } = [];
    public long? ApproximateSize { get; init; }
    public string? AgeRating { get; init; }
    public string? InstallerType { get; init; }
    public bool HasAddOns { get; init; }
    public bool IsWin32 { get; init; }
    public string? BackgroundColor { get; init; }

    public bool IsFree => Price is null or 0 || string.Equals(DisplayPrice, "Free", StringComparison.OrdinalIgnoreCase);
    public string? PackageFamilyName => PackageFamilyNames.Count > 0 ? PackageFamilyNames[0] : null;
}
