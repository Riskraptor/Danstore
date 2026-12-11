using System.Globalization;
using System.Text.Json;
using StoreLib.Services;

namespace StoreAPI.Catalog;

public sealed record StorefrontCard(
    string ProductId,
    string Title,
    string? Publisher,
    string? Description,
    string? Thumbnail,
    double? AverageRating,
    string? RatingCount,
    decimal? Price,
    string? DisplayPrice,
    string ProductKind,
    IReadOnlyList<string> Categories,
    bool IsWin32);

public sealed record StorefrontSearchPage(IReadOnlyList<StorefrontCard> Results, string? NextCursor);

/// <summary>An image of the product, with its size when the Store gives one (pages lay out each screenshot's box with it).</summary>
public sealed record StorefrontImage(string Purpose, string Url, int? Width = null, int? Height = null);

/// <summary>
/// A trailer as the desktop app lists it (DanStore.Core's StorefrontClient.ParseTrailers): the
/// same entries, in the same order, so trailer n on the website's watch page
/// (/watch/{productId}/{n}) is the video the app's trailer n opens.
/// </summary>
public sealed record StorefrontTrailer(string Title, string VideoUrl, string ImageUrl, int Width, int Height)
{
    /// <summary>
    /// The video as browsers play it, as the desktop app's Trailer.BrowserUrl gives it: the Store
    /// lists a DASH manifest (.mpd), and Xbox's trailer servers keep the same video as HLS (.m3u8)
    /// beside it. Any other link stays as it is.
    /// </summary>
    public string Hls =>
        Uri.TryCreate(VideoUrl, UriKind.Absolute, out var uri)
        && uri.Host.EndsWith("trailers.xboxservices.com", StringComparison.OrdinalIgnoreCase)
        && uri.AbsolutePath.EndsWith(".mpd", StringComparison.OrdinalIgnoreCase)
            ? new UriBuilder(uri) { Path = uri.AbsolutePath[..^4] + ".m3u8" }.Uri.AbsoluteUri
            : VideoUrl;
}

public sealed record StorefrontProduct(
    string ProductId,
    string Title,
    string? Description,
    string? ShortDescription,
    string? Developer,
    string? Publisher,
    double? AverageRating,
    long? RatingCount,
    decimal? Price,
    string? DisplayPrice,
    IReadOnlyList<string> Categories,
    IReadOnlyList<string> Architectures,
    IReadOnlyList<StorefrontImage> Images,
    DateTime? LastUpdatedUtc,
    string? WebsiteUrl,
    string? PrivacyUrl,
    string? InstallerType,
    bool IsWin32,
    IReadOnlyList<StorefrontTrailer> Trailers,
    // PdpBackgroundColor: the colour the Store tints the app's page with (nearly always "#FFFFFF").
    string? BackgroundColor = null);

public sealed record Win32Installer(
    string Url,
    string? Architecture,
    string? InstallerType,
    string? Scope,
    string? Locale,
    string? Sha256,
    string? SilentSwitch);

public sealed record Win32Manifest(
    string ProductId,
    string? Name,
    string? Publisher,
    string? Version,
    IReadOnlyList<Win32Installer> Installers,
    int ProhibitedCount);

/// <summary>
/// The Microsoft Store's storefront service (the one the Store app and
/// winget's "msstore" source use). It covers what DisplayCatalog cannot:
/// relevance-ranked search across MSIX and Win32 apps, and the installer
/// manifests of Win32 (XP...) apps.
/// </summary>
public sealed class StorefrontClient(MSHttpClient http, ILogger<StorefrontClient> logger)
{
    private const string BaseUrl = "https://storeedgefd.dsx.mp.microsoft.com/v9.0";

    public async Task<StorefrontSearchPage> SearchAsync(string query, string market, string locale, string? cursor, CancellationToken ct)
    {
        var url = $"{BaseUrl}/search?market={Uri.EscapeDataString(market)}&locale={Uri.EscapeDataString(locale)}" +
                  $"&deviceFamily=Windows.Desktop&query={Uri.EscapeDataString(query)}";
        if (!string.IsNullOrEmpty(cursor)) url += $"&cursor={Uri.EscapeDataString(cursor)}";
        using var doc = await GetJsonAsync(url, ct);
        return ParseSearch(doc?.RootElement);
    }

    /// <summary>
    /// One of the Store's charts. collectionId is the Store's own name
    /// ("TopFree", "TopGrossing", "toptrendingvariant"); mediaType is "Apps"
    /// or "Games".
    /// </summary>
    public async Task<IReadOnlyList<StorefrontCard>> GetCollectionAsync(string collectionId, string mediaType, string market, string locale, int pageSize, CancellationToken ct)
    {
        var url = $"{BaseUrl}/recommendations/collections/{Uri.EscapeDataString(collectionId)}?market={Uri.EscapeDataString(market)}" +
                  $"&locale={Uri.EscapeDataString(locale)}&mediaType={Uri.EscapeDataString(mediaType)}&deviceFamily=Windows.Desktop" +
                  $"&pageSize={Math.Clamp(pageSize, 1, 100)}&cardsEnabled=true";
        using var doc = await GetJsonAsync(url, ct);
        return ParseCollection(doc?.RootElement);
    }

    public async Task<StorefrontProduct?> GetProductAsync(string productId, string market, string locale, CancellationToken ct)
    {
        var url = $"{BaseUrl}/products/{Uri.EscapeDataString(productId)}?market={Uri.EscapeDataString(market)}" +
                  $"&locale={Uri.EscapeDataString(locale)}&deviceFamily=Windows.Desktop";
        using var doc = await GetJsonAsync(url, ct);
        return ParseProduct(doc?.RootElement);
    }

    public async Task<Win32Manifest?> GetManifestAsync(string productId, string market, string locale, CancellationToken ct)
    {
        var url = $"{BaseUrl}/packageManifests/{Uri.EscapeDataString(productId)}?market={Uri.EscapeDataString(market)}" +
                  $"&locale={Uri.EscapeDataString(locale)}";
        using var doc = await GetJsonAsync(url, ct);
        return ParseManifest(doc?.RootElement);
    }

    private async Task<JsonDocument?> GetJsonAsync(string url, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.TryAddWithoutValidation("Accept", "application/json");
        using var response = await http.SendAsync(request, ct);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound) return null;
        if (!response.IsSuccessStatusCode)
        {
            logger.LogWarning("Storefront returned {Status} for {Url}", (int)response.StatusCode, url);
            throw new HttpRequestException($"Storefront returned HTTP {(int)response.StatusCode}");
        }
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        return await JsonDocument.ParseAsync(stream, cancellationToken: ct);
    }

    // ----- Parsing (pure, unit-tested against captured responses) -----

    public static StorefrontSearchPage ParseSearch(JsonElement? root)
    {
        var payload = Payload(root);
        var results = new List<StorefrontCard>();
        if (payload is { } p && p.TryGetProperty("SearchResults", out var items))
            results.AddRange(ParseCards(items));
        string? cursor = null;
        if (payload is { } pp && Str(pp, "NextUri") is { } next)
        {
            var query = next.Contains('?') ? next[(next.IndexOf('?') + 1)..] : "";
            cursor = System.Web.HttpUtility.ParseQueryString(query)["cursor"];
        }
        return new StorefrontSearchPage(results, string.IsNullOrEmpty(cursor) ? null : cursor);
    }

    /// <summary>A Store chart (top free, top grossing, trending), in chart order.</summary>
    public static IReadOnlyList<StorefrontCard> ParseCollection(JsonElement? root)
    {
        var payload = Payload(root);
        return payload is { } p && p.TryGetProperty("Cards", out var cards) ? ParseCards(cards) : Array.Empty<StorefrontCard>();
    }

    // Search results and chart entries share one card shape.
    private static List<StorefrontCard> ParseCards(JsonElement items)
    {
        var results = new List<StorefrontCard>();
        if (items.ValueKind != JsonValueKind.Array) return results;
        foreach (var item in items.EnumerateArray())
        {
            var id = Str(item, "ProductId");
            var title = Str(item, "Title");
            if (id is null || title is null) continue;
            var kind = Str(item, "TypeTag")?.ToLowerInvariant() == "game" ? "Game" : "Application";
            results.Add(new StorefrontCard(
                id.ToUpperInvariant(),
                title,
                Str(item, "PublisherName"),
                Str(item, "Description"),
                PickImage(item, "Images", "logo", "tile", "boxart", "poster"),
                Num(item, "AverageRating") is { } r and > 0 and <= 5 ? Math.Round(r, 1) : null,
                Str(item, "RatingsCount"),
                Dec(item, "Price"),
                Str(item, "DisplayPrice"),
                kind,
                StrList(item, "Categories"),
                StoreIds.IsWin32ProductId(id)));
        }
        return results;
    }

    public static StorefrontProduct? ParseProduct(JsonElement? root)
    {
        if (Payload(root) is not { } p) return null;
        var id = Str(p, "ProductId");
        var title = Str(p, "Title");
        if (id is null || title is null) return null;

        var images = new List<StorefrontImage>();
        if (p.TryGetProperty("Images", out var imgs) && imgs.ValueKind == JsonValueKind.Array)
        {
            foreach (var img in imgs.EnumerateArray())
            {
                var type = Str(img, "ImageType");
                var url = Str(img, "Url");
                if (type is null || url is null) continue;
                // Same purpose names DisplayCatalog uses, so the UI treats both alike.
                var purpose = type.ToLowerInvariant() switch
                {
                    "logo" => "Logo",
                    "screenshot" => "Screenshot",
                    "poster" => "Poster",
                    "hero" or "superheroart" => "SuperHeroArt",
                    _ => type,
                };
                images.Add(new StorefrontImage(purpose, url, Int(img, "Width"), Int(img, "Height")));
            }
        }

        DateTime? updated = DateTime.TryParse(Str(p, "LastUpdateDateUtc"), CultureInfo.InvariantCulture,
            DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var u) ? u : null;
        string? installerType = null;
        if (p.TryGetProperty("Installer", out var installer) && installer.ValueKind == JsonValueKind.Object)
            installerType = Str(installer, "Type");

        long? ratingCount = p.TryGetProperty("RatingCount", out var rc) && rc.ValueKind == JsonValueKind.Number && rc.TryGetInt64(out var n) ? n : null;
        return new StorefrontProduct(
            id.ToUpperInvariant(),
            title,
            Str(p, "Description"),
            Str(p, "ShortDescription"),
            Str(p, "DeveloperName"),
            Str(p, "PublisherName"),
            Num(p, "AverageRating") is { } r and > 0 and <= 5 ? Math.Round(r, 1) : null,
            ratingCount,
            Dec(p, "Price"),
            Str(p, "DisplayPrice"),
            StrList(p, "Categories"),
            StrList(p, "Platforms"),
            images,
            updated,
            Str(p, "AppWebsiteUrl"),
            Str(p, "PrivacyUrl"),
            installerType,
            StoreIds.IsWin32ProductId(id),
            ParseTrailers(p, title),
            Str(p, "PdpBackgroundColor"));
    }

    // The desktop app's rules, kept the same so the numbering matches: an entry without an
    // absolute video link or an absolute picture link is skipped, and so is a repeat of a video.
    private static List<StorefrontTrailer> ParseTrailers(JsonElement p, string title)
    {
        var trailers = new List<StorefrontTrailer>();
        if (!p.TryGetProperty("Trailers", out var list) || list.ValueKind != JsonValueKind.Array) return trailers;
        foreach (var t in list.EnumerateArray())
        {
            if (t.ValueKind != JsonValueKind.Object) continue;
            var image = t.TryGetProperty("Image", out var i) && i.ValueKind == JsonValueKind.Object ? i : (JsonElement?)null;
            if (AbsoluteUrl(Str(t, "Url")) is not { } video || AbsoluteUrl(image is { } pic ? Str(pic, "Url") : null) is not { } picture) continue;
            if (trailers.Any(x => x.VideoUrl == video)) continue;
            var width = image is { } w ? Int(w, "Width") ?? 0 : 0;
            var height = image is { } h ? Int(h, "Height") ?? 0 : 0;
            trailers.Add(new StorefrontTrailer(Str(t, "Title")?.Trim() ?? $"{title.Trim()} trailer", video, picture, width, height));
        }
        return trailers;
    }

    /// <summary>As the desktop app reads links: scheme-relative ones ("//store-images...") get https.</summary>
    private static string? AbsoluteUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        url = url.Trim();
        if (url.StartsWith("//", StringComparison.Ordinal)) url = "https:" + url;
        return Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http" ? uri.AbsoluteUri : null;
    }

    public static Win32Manifest? ParseManifest(JsonElement? root)
    {
        if (root is not { } r || !r.TryGetProperty("Data", out var data) || data.ValueKind != JsonValueKind.Object) return null;
        var id = Str(data, "PackageIdentifier");
        if (id is null) return null;
        if (!data.TryGetProperty("Versions", out var versions) || versions.ValueKind != JsonValueKind.Array) return null;
        var latest = versions.EnumerateArray().FirstOrDefault();
        if (latest.ValueKind != JsonValueKind.Object) return null;

        string? name = null, publisher = null;
        if (latest.TryGetProperty("DefaultLocale", out var loc) && loc.ValueKind == JsonValueKind.Object)
        {
            name = Str(loc, "PackageName");
            publisher = Str(loc, "Publisher");
        }

        var installers = new List<Win32Installer>();
        var prohibitedCount = 0;
        if (latest.TryGetProperty("Installers", out var list) && list.ValueKind == JsonValueKind.Array)
        {
            foreach (var i in list.EnumerateArray())
            {
                // MSIX apps list a single "msstore" installer with no URL: the
                // packages endpoint serves those from Windows Update instead.
                var url = Str(i, "InstallerUrl");
                if (url is null) continue;
                // The publisher has opted out of direct downloads (winget
                // honours the same flag): list nothing for that installer.
                if (i.TryGetProperty("DownloadCommandProhibited", out var prohibited) && prohibited.ValueKind == JsonValueKind.True)
                {
                    prohibitedCount++;
                    continue;
                }
                string? silent = null;
                if (i.TryGetProperty("InstallerSwitches", out var switches) && switches.ValueKind == JsonValueKind.Object)
                    silent = Str(switches, "Silent") ?? Str(switches, "SilentWithProgress");
                installers.Add(new Win32Installer(
                    url,
                    Str(i, "Architecture")?.ToLowerInvariant(),
                    Str(i, "InstallerType")?.ToLowerInvariant(),
                    Str(i, "Scope")?.ToLowerInvariant(),
                    Str(i, "InstallerLocale"),
                    Str(i, "InstallerSha256")?.ToLowerInvariant(),
                    silent));
            }
        }
        return new Win32Manifest(id.ToUpperInvariant(), name, publisher, Str(latest, "PackageVersion"), installers, prohibitedCount);
    }

    private static JsonElement? Payload(JsonElement? root)
    {
        if (root is not { } r || r.ValueKind != JsonValueKind.Object) return null;
        return r.TryGetProperty("Payload", out var payload) && payload.ValueKind == JsonValueKind.Object ? payload : r;
    }

    private static string? PickImage(JsonElement item, string property, params string[] preferred)
    {
        if (!item.TryGetProperty(property, out var images) || images.ValueKind != JsonValueKind.Array) return null;
        var list = images.EnumerateArray()
            .Select(i => (Type: Str(i, "ImageType")?.ToLowerInvariant(), Url: Str(i, "Url")))
            .Where(i => i.Url is not null)
            .ToList();
        foreach (var want in preferred)
        {
            var hit = list.FirstOrDefault(i => i.Type == want);
            if (hit.Url is not null) return hit.Url;
        }
        return list.FirstOrDefault().Url;
    }

    private static string? Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
            && !string.IsNullOrWhiteSpace(v.GetString())
            ? v.GetString()
            : null;

    // A whole number, written as a number or as text ("1920"), as the Store writes sizes either way.
    private static int? Int(JsonElement e, string name)
    {
        if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(name, out var v)) return null;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n)) return n;
        if (v.ValueKind == JsonValueKind.String && int.TryParse(v.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) return n;
        return null;
    }

    private static double? Num(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;

    private static decimal? Dec(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDecimal(out var d) ? d : null;

    private static IReadOnlyList<string> StrList(JsonElement e, string name)
    {
        if (!e.TryGetProperty(name, out var v) || v.ValueKind != JsonValueKind.Array) return Array.Empty<string>();
        return v.EnumerateArray()
            .Where(x => x.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(x.GetString()))
            .Select(x => x.GetString()!)
            .ToList();
    }
}
