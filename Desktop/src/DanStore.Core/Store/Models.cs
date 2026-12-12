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

    /// <summary>The publisher's licence terms: usually a link, sometimes the terms themselves.</summary>
    public string? LicenseTerms { get; init; }

    /// <summary>The publisher's copyright line ("© 2025 Microsoft Corporation and Mojang").</summary>
    public string? Copyright { get; init; }

    /// <summary>What it needs to run, as the Store lists it.</summary>
    public SystemRequirements Requirements { get; init; } = SystemRequirements.None;
    public IReadOnlyList<Trailer> Trailers { get; init; } = [];
    public bool HasFreeTrial { get; init; }
    /// <summary>Sells things inside the app, through the Store or the publisher's own checkout.</summary>
    public bool HasInAppPurchases { get; init; }
    /// <summary>The age rating in full: who rated it, for what ages, and why.</summary>
    public AgeRatingDetails? AgeRatingDetails { get; init; }
    public IReadOnlyList<string> Languages { get; init; } = [];
    public IReadOnlyList<StoreWarning> Warnings { get; init; } = [];
    /// <summary>
    /// A game packaged the way the Xbox app installs games. Most of them only
    /// the Microsoft Store can install, but not all (Minecraft is one), so
    /// it only chooses the words: the search for its files decides.
    /// </summary>
    public bool IsMsixvc { get; init; }
    /// <summary>False for listings with nothing of their own to download: bundles, editions sold as sets, memberships.</summary>
    public bool ContainsDownloadPackage { get; init; } = true;
    /// <summary>"Application", or "PASS" for a membership such as PC Game Pass.</summary>
    public string? ProductType { get; init; }

    public bool IsFree => Price is null or 0 || string.Equals(DisplayPrice, "Free", StringComparison.OrdinalIgnoreCase);
    public string? PackageFamilyName => PackageFamilyNames.Count > 0 ? PackageFamilyNames[0] : null;
    public bool IsSubscription => string.Equals(ProductType, "PASS", StringComparison.OrdinalIgnoreCase);
}

/// <summary>One line of a product's system requirements: "Memory", "8 GB".</summary>
/// <param name="Code">The Store's code for the line ("m08", "ops", "X86"), the same in every language.</param>
/// <param name="StorePassed">What the Store itself said about this PC, when it said anything.</param>
public sealed record RequirementItem(string Code, string Name, string Value, bool? StorePassed);

public sealed record SystemRequirements(IReadOnlyList<RequirementItem> Minimum, IReadOnlyList<RequirementItem> Recommended)
{
    public static readonly SystemRequirements None = new([], []);
    public bool IsEmpty => Minimum.Count == 0 && Recommended.Count == 0;
}

/// <summary>A trailer: a picture to show, and a video for the browser to play.</summary>
public sealed record Trailer(string Title, string VideoUrl, string ImageUrl, int Width, int Height)
{
    /// <summary>
    /// The video in a form browsers play when opened: the Store lists a DASH
    /// manifest (.mpd), which they'd save as a file instead, and Xbox's
    /// trailer servers keep the same video as HLS (.m3u8) beside it.
    /// </summary>
    public string BrowserUrl =>
        Uri.TryCreate(VideoUrl, UriKind.Absolute, out var uri)
        && uri.Host.EndsWith("trailers.xboxservices.com", StringComparison.OrdinalIgnoreCase)
        && uri.AbsolutePath.EndsWith(".mpd", StringComparison.OrdinalIgnoreCase)
            ? new UriBuilder(uri) { Path = uri.AbsolutePath[..^4] + ".m3u8" }.Uri.AbsoluteUri
            : VideoUrl;

    /// <summary>
    /// DanStore's own page that plays a product's trailer big and with sound
    /// (a browser plays the .m3u8 itself at 320x180 for its first half
    /// minute): <c>https://danstore.kavangi.co.ke/watch/9PP5G1F0C2B6/1</c>.
    /// <paramref name="number"/> counts from 1 in the order of
    /// <see cref="AppDetails.Trailers"/>; the page lists them with the same
    /// rules (StorefrontClient.ParseTrailers and <see cref="BrowserUrl"/>), so
    /// keep those as they are.
    /// </summary>
    public static string PageUrl(string productId, int number) =>
        $"{AppInfo.Website}/watch/{Uri.EscapeDataString(productId)}/{number}";
}

/// <summary>An age rating as the Store shows it: "ESRB", "TEEN", "For ages 13 and up", and why.</summary>
public sealed record AgeRatingDetails(
    string System,
    string Value,
    string? Description,
    IReadOnlyList<string> Descriptors,
    IReadOnlyList<string> InteractiveElements,
    string? LogoUrl);

/// <summary>A warning the Store shows with a product, such as the photosensitive seizure warning.</summary>
public sealed record StoreWarning(string Header, string Text, string? Url);
