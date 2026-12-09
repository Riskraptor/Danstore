namespace DanStore.Core.Store;

/// <summary>Where a Microsoft Store link leads in DanStore.</summary>
public enum StoreLinkTarget { Home, App, Family, Search, Updates, Library }

/// <summary>
/// A Microsoft Store link, read: <see cref="Value"/> is the product ID
/// (<see cref="StoreLinkTarget.App"/>), the package family name
/// (<see cref="StoreLinkTarget.Family"/>) or the words to search for
/// (<see cref="StoreLinkTarget.Search"/>).
/// </summary>
public sealed record StoreLink(StoreLinkTarget Target, string? Value = null);

/// <summary>
/// The links Windows, browsers and other apps use to open the Microsoft
/// Store (ms-windows-store: and the Store's web pages), so DanStore can open
/// them instead and go to the same place.
/// </summary>
public static class StoreLinks
{
    public const string Scheme = "ms-windows-store";

    private static readonly StoreLink Home = new(StoreLinkTarget.Home);

    /// <summary>
    /// Where the link leads, or null when it isn't a Store link. Every
    /// ms-windows-store: link leads somewhere: one DanStore can't follow
    /// opens Home rather than an error.
    /// </summary>
    public static StoreLink? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var link = text.Trim();
        if (link.StartsWith(Scheme + ":", StringComparison.OrdinalIgnoreCase)) return ParseStoreScheme(link[(Scheme.Length + 1)..]);
        return Uri.TryCreate(link, UriKind.Absolute, out var uri)
               && uri.Scheme is "http" or "https"
               && uri.Host is "apps.microsoft.com" or "www.microsoft.com" or "microsoft.com"
               && ProductIdIn(uri.AbsolutePath) is { } id
            ? new StoreLink(StoreLinkTarget.App, id)
            : null;
    }

    /// <summary>True for an ms-windows-store: link, the kind only the Microsoft Store app opens.</summary>
    public static bool IsStoreLink(string? text) =>
        text?.TrimStart().StartsWith(Scheme + ":", StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>
    /// The Microsoft Store web page with what the link shows: the app's own
    /// page for a link to an app, a search for a search, else the front page.
    /// </summary>
    public static string WebPage(string? link) => Parse(link) switch
    {
        { Target: StoreLinkTarget.App, Value: { } id } => StoreIds.StoreWebUrl(id),
        { Target: StoreLinkTarget.Search, Value: { } words } => $"https://apps.microsoft.com/search?query={Uri.EscapeDataString(words)}",
        _ => "https://apps.microsoft.com/",
    };

    /// <summary>
    /// What to search for when a package family has no listing: its name, as
    /// words, without the publisher's code some names start with
    /// ("4DF9E0F8.Netflix_mcm4njqhnhss8" → "Netflix").
    /// </summary>
    public static string FamilySearchWords(string familyName)
    {
        var pieces = (PackageNames.IdentityNameOf(familyName) ?? familyName).Split('.', StringSplitOptions.RemoveEmptyEntries).ToList();
        if (pieces.Count > 1 && pieces[0].Length >= 6 && pieces[0].All(char.IsAsciiHexDigit) && pieces[0].Any(char.IsAsciiDigit)) pieces.RemoveAt(0);
        return string.Join(' ', pieces);
    }

    // "//pdp/?productid=…", "//pdp?…" and the older "PDP?PFN=…" are the same
    // link; page names and parameter names are matched in any case, and
    // tracking parameters (ocid, cid, referrer, mode, source…) are ignored.
    private static StoreLink ParseStoreScheme(string rest)
    {
        var question = rest.IndexOf('?');
        var path = (question >= 0 ? rest[..question] : rest).Trim('/');
        var slash = path.IndexOf('/');
        var page = (slash >= 0 ? path[..slash] : path).ToLowerInvariant();
        var query = Parameters(question >= 0 ? rest[(question + 1)..] : "");
        return page switch
        {
            "pdp" or "review" => AppLink(query),
            "search" => SearchFor(query.GetValueOrDefault("query")),
            "publisher" => SearchFor(query.GetValueOrDefault("name")),
            // Windows' "Look for an app in the Microsoft Store" for a file
            // type (or a link type) nothing on this PC opens.
            "assoc" => SearchFor(FileType(query.GetValueOrDefault("ext") ?? query.GetValueOrDefault("fileext")) ?? query.GetValueOrDefault("protocol")),
            "downloadsandupdates" or "updates" => new StoreLink(StoreLinkTarget.Updates),
            "library" or "mylibrary" or "collection" => new StoreLink(StoreLinkTarget.Library),
            _ => Home,
        };
    }

    private static StoreLink AppLink(Dictionary<string, string> query)
    {
        if (StoreIds.FindProductId(query.GetValueOrDefault("productid")) is { } id) return new StoreLink(StoreLinkTarget.App, id);
        if (query.GetValueOrDefault("pfn") is { } family && StoreIds.IsPackageFamilyName(family)) return new StoreLink(StoreLinkTarget.Family, family);
        return Home;
    }

    private static StoreLink SearchFor(string? words) => words is null ? Home : new StoreLink(StoreLinkTarget.Search, words);

    /// <summary>".EPUB" → "epub": the bare type finds the apps that open it.</summary>
    private static string? FileType(string? extension) =>
        extension?.TrimStart('.').ToLowerInvariant() is { Length: > 0 } type ? type : null;

    /// <summary>The query's values by name; blank values are left out.</summary>
    private static Dictionary<string, string> Parameters(string query)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var equals = pair.IndexOf('=');
            if (equals <= 0) continue;
            var value = Decode(pair[(equals + 1)..]);
            if (value.Length > 0) values.TryAdd(Decode(pair[..equals]), value);
        }
        return values;
    }

    private static string Decode(string text) => Uri.UnescapeDataString(text.Replace('+', ' ')).Trim();

    /// <summary>The product ID a Store web page is for: the last part of its path that is one.</summary>
    private static string? ProductIdIn(string path) =>
        path.Split('/', StringSplitOptions.RemoveEmptyEntries).Reverse().Select(StoreIds.AsDirectProductId).FirstOrDefault(id => id is not null);
}
