using System.Text.Json;

namespace DanStore.Core.Store;

/// <summary>
/// The Microsoft Store's storefront service: the one the Store app itself and
/// winget's "msstore" source use. It ranks search across MSIX and Win32 apps,
/// serves the charts, rich product pages, and the installer manifests of
/// Win32 apps.
/// </summary>
public sealed class StorefrontClient(StoreHttp http)
{
    private const string BaseUrl = "https://storeedgefd.dsx.mp.microsoft.com/v9.0";

    // Ratings and reviews are served by the service's previous version (v9.0 answers them with nothing).
    private const string RatingsUrl = "https://storeedgefd.dsx.mp.microsoft.com/v8.0";

    // The Store's website, for the one list the service doesn't give: the categories.
    private const string WebUrl = "https://apps.microsoft.com";

    public async Task<SearchPage> SearchAsync(string query, StoreMarket market, string? cursor, CancellationToken ct)
    {
        var url = $"{BaseUrl}/search?market={market.Market}&locale={market.Locale}&deviceFamily=Windows.Desktop&query={Uri.EscapeDataString(query)}";
        if (!string.IsNullOrEmpty(cursor)) url += $"&cursor={Uri.EscapeDataString(cursor)}";
        return ParseSearch(await GetAsync(url, ct).ConfigureAwait(false));
    }

    /// <summary>What the Store suggests for the letters typed so far (the Store app's own search box uses this).</summary>
    public async Task<Suggestions> SuggestAsync(string prefix, StoreMarket market, CancellationToken ct)
    {
        var url = $"{BaseUrl}/autosuggest?market={market.Market}&locale={market.Locale}&deviceFamily=Windows.Desktop&prefix={Uri.EscapeDataString(prefix)}";
        return ParseSuggestions(await GetAsync(url, ct).ConfigureAwait(false));
    }

    /// <summary>
    /// A Store chart. collectionId is the Store's own name ("TopFree",
    /// "toptrendingvariant", "TopPaid", "MostPopular"...).
    /// </summary>
    public Task<AppCollection> GetCollectionAsync(string collectionId, ProductKind kind, StoreMarket market, int pageSize, CancellationToken ct) =>
        GetCollectionAsync(collectionId, kind, market, pageSize, null, 0, ct);

    /// <summary>
    /// A page of a Store chart, of one category's apps when <paramref name="category"/>
    /// (a <see cref="StoreCategory.Id"/>) is given, starting <paramref name="skip"/> apps in.
    /// </summary>
    public async Task<AppCollection> GetCollectionAsync(string collectionId, ProductKind kind, StoreMarket market, int pageSize, string? category, int skip, CancellationToken ct)
    {
        var url = CollectionUrl(collectionId, kind, market, pageSize, category, skip);
        var collection = ParseCollection(collectionId, await GetAsync(url, ct).ConfigureAwait(false));
        // A page with nothing at all in it (a blank answer, "no content", or a 404 while the
        // network drops) is not the chart's end or an empty chart: a chart that is really empty
        // says so, with a total of 0. Once more, then say the Store didn't send it.
        if (collection.Total is null)
        {
            await Task.Delay(NoContentDelay, ct).ConfigureAwait(false);
            collection = ParseCollection(collectionId, await GetAsync(url, ct).ConfigureAwait(false));
            if (collection.Total is null)
                throw new StoreServiceException(skip > 0
                    ? "The Store didn't send the next page. Try again in a moment."
                    : "The Store didn't send this chart. Try again in a moment.");
        }
        return collection;
    }

    /// <summary>
    /// How long to wait before asking again after the service answered "no
    /// content" to a page it has: it does that now and then, more often when
    /// asked quickly, and answers properly a moment later.
    /// </summary>
    internal static TimeSpan NoContentDelay { get; set; } = TimeSpan.FromMilliseconds(800);

    internal static string CollectionUrl(string collectionId, ProductKind kind, StoreMarket market, int pageSize, string? category, int skip)
    {
        var media = kind == ProductKind.Game ? "Games" : "Apps";
        var url = $"{BaseUrl}/recommendations/collections/{Uri.EscapeDataString(collectionId)}?market={market.Market}&locale={market.Locale}" +
                  $"&mediaType={media}&deviceFamily=Windows.Desktop&pageSize={Math.Clamp(pageSize, 1, 100)}&cardsEnabled=true";
        if (!string.IsNullOrEmpty(category)) url += $"&category={Uri.EscapeDataString(category)}";
        if (skip > 0) url += $"&skipItems={skip}";
        return url;
    }

    /// <summary>
    /// The categories of apps (or genres of games) the charts can be narrowed
    /// to, named in the Store's language. The storefront service doesn't list
    /// them; the Store's website does, from its own API.
    /// </summary>
    public async Task<IReadOnlyList<StoreCategory>> GetCategoriesAsync(ProductKind kind, StoreMarket market, CancellationToken ct)
    {
        var media = kind == ProductKind.Game ? "Games" : "Apps";
        var url = $"{WebUrl}/api/Reco/GetCollectionFiltersList?listName=TopFree&mediaType={media}&gl={market.Market}&hl={market.Locale}";
        return ParseCategories(await GetAsync(url, ct).ConfigureAwait(false));
    }

    /// <summary>An app's star ratings, or null when the Store has none to give.</summary>
    public async Task<RatingSummary?> GetRatingSummaryAsync(string productId, StoreMarket market, CancellationToken ct)
    {
        var url = $"{RatingsUrl}/ratings/summary/product/{Uri.EscapeDataString(productId)}?market={market.Market}&locale={market.Locale}&deviceFamily=Windows.Desktop";
        var json = await GetAsync(url, ct).ConfigureAwait(false);
        // An app nobody rated still gets a summary (of none); nothing at all is the service's "no content".
        if (json?.Length == 0)
        {
            await Task.Delay(NoContentDelay, ct).ConfigureAwait(false);
            json = await GetAsync(url, ct).ConfigureAwait(false);
        }
        return ParseRatingSummary(json);
    }

    /// <summary>A page of an app's reviews, in <paramref name="order"/>, starting <paramref name="skip"/> reviews in.</summary>
    public async Task<ReviewPage> GetReviewsAsync(string productId, StoreMarket market, ReviewOrder order, int skip, int pageSize, CancellationToken ct)
    {
        var url = ReviewsUrl(productId, market, order, skip, pageSize);
        // An app without reviews gets an empty list; no list at all is the service's "no content": once more.
        if (ParseReviews(await GetAsync(url, ct).ConfigureAwait(false), skip, pageSize) is { } page) return page;
        await Task.Delay(NoContentDelay, ct).ConfigureAwait(false);
        return ParseReviews(await GetAsync(url, ct).ConfigureAwait(false), skip, pageSize)
            ?? throw new StoreServiceException("The Store didn't send the reviews. Try again in a moment.");
    }

    internal static string ReviewsUrl(string productId, StoreMarket market, ReviewOrder order, int skip, int pageSize)
    {
        var url = $"{RatingsUrl}/ratings/product/{Uri.EscapeDataString(productId)}?market={market.Market}&locale={market.Locale}&deviceFamily=Windows.Desktop" +
                  $"&pageSize={Math.Clamp(pageSize, 1, 50)}&orderBy={(order == ReviewOrder.Newest ? "MostRecent" : "MostHelpful")}";
        if (skip > 0) url += $"&skipItems={skip}";
        return url;
    }

    public async Task<AppDetails?> GetProductAsync(string productId, StoreMarket market, CancellationToken ct)
    {
        var url = $"{BaseUrl}/products/{Uri.EscapeDataString(productId)}?market={market.Market}&locale={market.Locale}&deviceFamily=Windows.Desktop";
        return ParseProduct(await GetAsync(url, ct).ConfigureAwait(false));
    }

    public async Task<Win32Manifest?> GetManifestAsync(string productId, StoreMarket market, CancellationToken ct)
    {
        var url = $"{BaseUrl}/packageManifests/{Uri.EscapeDataString(productId)}?market={market.Market}&locale={market.Locale}";
        return ParseManifest(await GetAsync(url, ct).ConfigureAwait(false));
    }

    private async Task<string?> GetAsync(string url, CancellationToken ct) => await http.GetStringAsync(url, ct).ConfigureAwait(false);

    // ----- Parsing: pure, and tested against captured responses -----

    internal static JsonDocument? Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { return JsonDocument.Parse(json); }
        catch (JsonException ex) { throw new StoreServiceException("The Microsoft Store sent a response that could not be read.", null, ex); }
    }

    private static JsonElement? Payload(JsonDocument? doc)
    {
        if (doc?.RootElement is not { ValueKind: JsonValueKind.Object } root) return null;
        return root.Prop("Payload") is { ValueKind: JsonValueKind.Object } payload ? payload : root;
    }

    public static SearchPage ParseSearch(string? json)
    {
        using var doc = Parse(json);
        var payload = Payload(doc);
        var results = payload is { } p ? ParseCards(p.Items("SearchResults")) : [];
        string? cursor = null;
        if (payload.Str("NextUri") is { } next && next.IndexOf("cursor=", StringComparison.Ordinal) is var at and >= 0)
        {
            var value = next[(at + "cursor=".Length)..];
            var amp = value.IndexOf('&');
            cursor = Uri.UnescapeDataString(amp >= 0 ? value[..amp] : value);
        }
        // The service ends a search with an empty page and a cursor; don't offer more then.
        return new SearchPage(results, results.Count == 0 || string.IsNullOrEmpty(cursor) ? null : cursor);
    }

    public static AppCollection ParseCollection(string id, string? json)
    {
        using var doc = Parse(json);
        var payload = Payload(doc);
        var cards = payload is { } p ? ParseCards(p.Items("Cards")) : [];
        // The Store leaves out apps that don't suit this PC, so a page can hold
        // fewer than asked for: only the total says whether more follow.
        int? total = payload is { } t ? (int)Math.Clamp(t.Long("TotalItems") ?? cards.Count, 0, int.MaxValue) : null;
        return new AppCollection(id, payload.Str("Title") ?? id, cards, total);
    }

    /// <summary>
    /// The website's chart filters: the one named "category" lists the
    /// categories (or genres), each with the id the storefront takes.
    /// </summary>
    public static IReadOnlyList<StoreCategory> ParseCategories(string? json)
    {
        using var doc = Parse(json);
        if (doc is null || FindFilter(doc.RootElement, "category") is not { } filter) return [];
        var list = new List<StoreCategory>();
        foreach (var choice in filter.Items("choices"))
        {
            var id = choice.Str("choiceId")?.Trim();
            var title = choice.Str("title")?.Trim();
            if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(title) || id.Equals("all", StringComparison.OrdinalIgnoreCase)) continue;
            // The website adds run-together keys of its own ("ProductivityAndBusiness") that
            // the storefront's charts don't know: they come back empty.
            if (!id.Contains(' ') && title.Contains(' ')) continue;
            if (list.Any(c => c.Title.Equals(title, StringComparison.OrdinalIgnoreCase))) continue;
            list.Add(new StoreCategory(id, title));
        }
        return list;
    }

    private static JsonElement? FindFilter(JsonElement e, string filterId)
    {
        if (e.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in e.EnumerateArray())
                if (FindFilter(item, filterId) is { } found) return found;
            return null;
        }
        if (e.ValueKind != JsonValueKind.Object) return null;
        if (string.Equals(e.Str("filterId"), filterId, StringComparison.OrdinalIgnoreCase)) return e;
        foreach (var choice in e.Items("choices"))
            if (choice.Prop("subFilters") is { } sub && FindFilter(sub, filterId) is { } found) return found;
        return null;
    }

    public static RatingSummary? ParseRatingSummary(string? json)
    {
        using var doc = Parse(json);
        if (Payload(doc) is not { } p) return null;
        long Count(string name) => Math.Max(0, p.Long(name) ?? 0);
        var summary = new RatingSummary(
            p.Num("AverageRating") is > 0 and <= 5 and var average ? Math.Round(average, 1) : null,
            Count("Star1Count"), Count("Star2Count"), Count("Star3Count"), Count("Star4Count"), Count("Star5Count"));
        return summary.Total > 0 ? summary : null;
    }

    /// <summary>
    /// A page of reviews asked for from <paramref name="skip"/>, <paramref name="pageSize"/>
    /// at a time; null when the Store sent no page at all.
    /// </summary>
    public static ReviewPage? ParseReviews(string? json, int skip, int pageSize)
    {
        using var doc = Parse(json);
        if (Payload(doc) is not { } p) return null;
        var reviews = new List<Review>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in p.Items("Reviews"))
        {
            var id = r.Str("ReviewId");
            if (id is null || !seen.Add(id) || r.Bool("IsTakenDown") || r.Prop("IsPublished") is { ValueKind: JsonValueKind.False }) continue;
            var rating = (int)(r.Long("Rating") ?? 0);
            if (rating is < 1 or > 5) continue;
            reviews.Add(new Review(
                id,
                Tidy(r.Str("ReviewerName")),
                rating,
                Tidy(r.Str("Title")),
                Tidy(r.Str("ReviewText")),
                r.Date("SubmittedDateTimeUtc"),
                (int)Math.Max(0, r.Long("HelpfulPositive") ?? 0),
                (int)Math.Max(0, r.Long("HelpfulNegative") ?? 0)));
        }
        // Skipped by what was asked for, not what came: the Store leaves some out.
        var total = (int)Math.Clamp(p.Long("TotalItems") ?? 0, 0, int.MaxValue);
        return new ReviewPage(reviews, skip + pageSize, total);
    }

    // Reviews come with old Mac line ends ("\r") and stray spaces.
    private static string? Tidy(string? text)
    {
        var tidy = text?.Replace("\r\n", "\n").Replace('\r', '\n').Trim();
        return string.IsNullOrEmpty(tidy) ? null : tidy;
    }

    private static List<AppCard> ParseCards(IEnumerable<JsonElement> items)
    {
        var results = new List<AppCard>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in items)
        {
            var id = item.Str("ProductId");
            var title = item.Str("Title");
            if (id is null || title is null || !seen.Add(id)) continue;
            var rating = item.Num("AverageRating");
            results.Add(new AppCard(
                id.ToUpperInvariant(),
                title,
                item.Str("PublisherName"),
                PickImage(item, 0, "logo", "tile", "boxart", "poster"),
                rating is > 0 and <= 5 ? Math.Round(rating.Value, 1) : null,
                item.Str("RatingsCount") is { } count && count != "0" ? count : null,
                item.Str("DisplayPrice"),
                item.Dec("Price"),
                string.Equals(item.Str("TypeTag"), "game", StringComparison.OrdinalIgnoreCase) ? ProductKind.Game : ProductKind.App,
                item.Strings("Categories").FirstOrDefault(),
                item.Str("Description") ?? item.Str("LongDescription"),
                StoreIds.IsWin32ProductId(id)));
        }
        return results;
    }

    public static AppDetails? ParseProduct(string? json)
    {
        using var doc = Parse(json);
        if (Payload(doc) is not { } p) return null;
        var id = p.Str("ProductId");
        var title = p.Str("Title");
        if (id is null || title is null) return null;

        // With their sizes, so the page can lay out each screenshot's box before the image arrives.
        var screenshotImages = p.Items("Images")
            .Where(i => string.Equals(i.Str("ImageType"), "screenshot", StringComparison.OrdinalIgnoreCase))
            .Select(i => (Url: Json.AbsoluteUrl(i.Str("Url")), Width: (int)(i.Long("Width") ?? 0), Height: (int)(i.Long("Height") ?? 0)))
            .Where(i => i.Url is not null)
            .DistinctBy(i => i.Url)
            .Select(i => new StoreImage("screenshot", i.Url!, i.Width, i.Height))
            .ToList();
        var screenshots = screenshotImages.Select(i => i.Url).ToList();
        var rating = p.Num("AverageRating");
        var notes = p.Strings("Notes");
        var isGame = string.Equals(p.Str("ProductFamilyName"), "Games", StringComparison.OrdinalIgnoreCase)
                     || string.Equals(p.Str("MediaType"), "Games", StringComparison.OrdinalIgnoreCase);
        var support = p.Items("SupportUris").Select(u => u.ValueKind == JsonValueKind.Object ? u.Str("Uri") : null).FirstOrDefault(u => u is not null);

        return new AppDetails
        {
            ProductId = id.ToUpperInvariant(),
            Title = title,
            Publisher = p.Str("PublisherName"),
            Developer = p.Str("DeveloperName"),
            Description = p.Str("Description"),
            ShortDescription = p.Str("ShortDescription"),
            Rating = rating is > 0 and <= 5 ? Math.Round(rating.Value, 1) : null,
            RatingCount = p.Long("RatingCount") is > 0 and var count ? count : null,
            DisplayPrice = p.Str("DisplayPrice"),
            Price = p.Dec("Price"),
            Kind = isGame ? ProductKind.Game : ProductKind.App,
            Categories = p.Strings("Categories"),
            IconUrl = PickImage(p, 0, "logo", "tile", "boxart"),
            HeroUrl = PickImage(p, 1000, "hero", "superheroart", "titledheroart"),
            Screenshots = screenshots,
            ScreenshotImages = screenshotImages,
            LastUpdatedUtc = p.Date("LastUpdateDateUtc"),
            ReleasedUtc = p.Date("ReleaseDateUtc"),
            Website = Json.AbsoluteUrl(p.Str("AppWebsiteUrl")),
            PrivacyUrl = Json.AbsoluteUrl(p.Str("PrivacyUrl")),
            SupportUrl = Json.AbsoluteUrl(support),
            Version = p.Str("Version"),
            WhatsNew = notes.Count > 0 ? string.Join("\n\n", notes) : null,
            Features = p.Strings("Features"),
            Permissions = p.Strings("PermissionsRequired"),
            Architectures = p.Strings("Platforms").Select(a => a.ToLowerInvariant()).ToList(),
            PackageFamilyNames = p.Strings("PackageFamilyNames"),
            ApproximateSize = p.Long("ApproximateSizeInBytes") is > 0 and var size ? size : null,
            AgeRating = p.Items("ProductRatings").Select(r => r.Str("RatingValue")).FirstOrDefault(v => v is not null),
            InstallerType = p.Prop("Installer").Str("Type"),
            HasAddOns = p.Bool("HasAddOns"),
            IsWin32 = StoreIds.IsWin32ProductId(id),
            BackgroundColor = p.Str("PdpBackgroundColor"),
            LicenseTerms = p.Str("AdditionalLicenseTerms"),
            Copyright = p.Str("PublisherCopyrightInformation"),
            Requirements = ParseRequirements(p.Prop("SystemRequirements")),
            Trailers = ParseTrailers(p, title),
            HasFreeTrial = p.Bool("HasFreeTrial"),
            // Store purchases show in the rating ("In-App Purchases"); a publisher's own checkout only in HasThirdPartyIAPs.
            HasInAppPurchases = p.Bool("HasThirdPartyIAPs") || p.Items("ProductRatings").Any(r => r.Bool("HasInAppPurchases")),
            AgeRatingDetails = p.Items("ProductRatings").Select(ParseAgeRating).FirstOrDefault(r => r is not null),
            Languages = p.Strings("SupportedLanguages").Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
            Warnings = p.Items("WarningMessages")
                .Select(w => w.Str("Text") is { } text ? new StoreWarning(w.Str("Header") ?? "Warning", text, Json.AbsoluteUrl(w.Str("Target"))) : null)
                .OfType<StoreWarning>()
                .ToList(),
            IsMsixvc = p.Bool("IsMsixvc"),
            // Missing means yes: only an explicit false says there's nothing to download.
            ContainsDownloadPackage = p.Prop("ContainsDownloadPackage") is not { ValueKind: JsonValueKind.False },
            ProductType = p.Str("ProductType"),
        };
    }

    private static SystemRequirements ParseRequirements(JsonElement? block)
    {
        if (block is null) return SystemRequirements.None;
        List<RequirementItem> Level(string level) => block.Prop(level).Items("Items")
            .Select(i => (Code: i.Str("ItemCode"), Name: i.Str("Name"), Value: i.Str("Description"), Passed: i.Prop("IsValidationPassed")?.ValueKind))
            .Where(i => i.Code is not null && i.Name is not null && i.Value is not null
                        && !i.Value.Equals("Not specified", StringComparison.OrdinalIgnoreCase))
            .Select(i => new RequirementItem(i.Code!, i.Name!, i.Value!, i.Passed switch
            {
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                _ => null,
            }))
            // "Available on: PC" is a fact about the product, not a need, unless it rules PCs out.
            .Where(i => i.Code != "dvc" || i.StorePassed == false)
            .ToList();
        return new SystemRequirements(Level("Minimum"), Level("Recommended"));
    }

    private static List<Trailer> ParseTrailers(JsonElement p, string title)
    {
        var trailers = new List<Trailer>();
        foreach (var t in p.Items("Trailers"))
        {
            var image = t.Prop("Image");
            if (Json.AbsoluteUrl(t.Str("Url")) is not { } video || Json.AbsoluteUrl(image.Str("Url")) is not { } picture) continue;
            if (trailers.Any(x => x.VideoUrl == video)) continue;
            int width = 0, height = 0;
            if (image is { } i)
            {
                width = (int)(i.Long("Width") ?? 0);
                height = (int)(i.Long("Height") ?? 0);
            }
            trailers.Add(new Trailer(t.Str("Title") ?? $"{title} trailer", video, picture, width, height));
        }
        return trailers;
    }

    private static AgeRatingDetails? ParseAgeRating(JsonElement r)
    {
        var value = r.Str("LongName") ?? r.Str("RatingValue");
        if (value is null) return null;
        return new AgeRatingDetails(
            r.Str("RatingSystemShortName") ?? r.Str("RatingSystem") ?? "",
            value,
            r.Str("Description"),
            r.Strings("RatingDescriptors"),
            r.Strings("InteractiveElements"),
            Json.AbsoluteUrl(r.Str("RatingValueLogoUrl")));
    }

    public static Suggestions ParseSuggestions(string? json)
    {
        using var doc = Parse(json);
        if (Payload(doc) is not { } p) return Suggestions.None;
        var apps = new List<SuggestedApp>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in p.Items("AssetSuggestions"))
        {
            var id = item.Str("ProductId");
            var title = item.Str("Title");
            if (id is null || title is null || !seen.Add(id)) continue;
            var family = item.Str("ProductFamilyName") ?? item.Str("MediaType");
            apps.Add(new SuggestedApp(
                id.ToUpperInvariant(),
                title,
                PickImage(item, 0, "logo", "tile", "boxart", "poster"),
                item.Str("AutosuggestSubtitle"),
                string.Equals(family, "games", StringComparison.OrdinalIgnoreCase) ? ProductKind.Game : ProductKind.App));
        }
        var terms = p.Strings("SearchSuggestions").Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return new Suggestions(apps, terms);
    }

    public static Win32Manifest? ParseManifest(string? json)
    {
        using var doc = Parse(json);
        if (doc?.RootElement.Prop("Data") is not { ValueKind: JsonValueKind.Object } data) return null;
        var id = data.Str("PackageIdentifier");
        if (id is null) return null;
        var latest = data.Items("Versions").FirstOrDefault();
        if (latest.ValueKind != JsonValueKind.Object) return null;

        var locale = latest.Prop("DefaultLocale");
        var installers = new List<Win32Installer>();
        var prohibited = 0;
        foreach (var i in latest.Items("Installers"))
        {
            // MSIX apps list a single "msstore" installer without a URL.
            var url = i.Str("InstallerUrl");
            if (url is null || !Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("https" or "http")) continue;
            // The publisher opted out of direct downloads (winget honours it too).
            if (i.Bool("DownloadCommandProhibited"))
            {
                prohibited++;
                continue;
            }
            var switches = i.Prop("InstallerSwitches");
            var entries = i.Items("AppsAndFeaturesEntries").ToList();
            installers.Add(new Win32Installer(
                uri.AbsoluteUri,
                i.Str("Architecture")?.ToLowerInvariant() ?? "neutral",
                i.Str("InstallerType")?.ToLowerInvariant(),
                i.Str("Scope")?.ToLowerInvariant(),
                i.Str("InstallerLocale"),
                i.Str("InstallerSha256")?.ToLowerInvariant(),
                switches.Str("Silent"),
                switches.Str("SilentWithProgress"),
                switches.Str("Custom"),
                i.Items("InstallerSuccessCodes").Select(c => c.ValueKind == JsonValueKind.Number && c.TryGetInt64(out var n) ? (int)n : 0).Where(c => c != 0).ToList(),
                i.Items("ExpectedReturnCodes")
                    .Select(r => (Code: (int)(r.Long("InstallerReturnCode") ?? 0), Response: r.Str("ReturnResponse")))
                    .Where(r => r.Code != 0 && r.Response is not null)
                    .GroupBy(r => r.Code)
                    .ToDictionary(g => g.Key, g => g.First().Response!),
                entries.Select(e => e.Str("DisplayName")).OfType<string>().ToList(),
                entries.Select(e => e.Str("ProductCode")).OfType<string>().ToList()));
        }
        return new Win32Manifest(
            id.ToUpperInvariant(),
            locale.Str("PackageName"),
            locale.Str("Publisher"),
            latest.Str("PackageVersion"),
            installers,
            prohibited,
            Json.AbsoluteUrl(locale.Str("PublisherUrl")));
    }

    // Images of the wanted kinds, best first; among one kind, the smallest
    // that is at least minWidth wide (the largest if none is).
    private static string? PickImage(JsonElement item, int minWidth, params string[] preferred)
    {
        var images = item.Items("Images")
            .Select(i => (Type: i.Str("ImageType")?.ToLowerInvariant(), Url: Json.AbsoluteUrl(i.Str("Url")), Width: (int)(i.Long("Width") ?? 0)))
            .Where(i => i.Url is not null)
            .ToList();
        foreach (var want in preferred)
        {
            var ofType = images.Where(i => i.Type == want).ToList();
            if (ofType.Count == 0) continue;
            var big = ofType.Where(i => i.Width >= minWidth).OrderBy(i => i.Width).FirstOrDefault();
            return big.Url ?? ofType.OrderByDescending(i => i.Width).First().Url;
        }
        return minWidth > 0 ? null : images.FirstOrDefault().Url;
    }
}

/// <summary>One installer of a Win32 app, from its winget ("msstore") manifest.</summary>
public sealed record Win32Installer(
    string Url,
    string Architecture,
    string? InstallerType,
    string? Scope,
    string? Locale,
    string? Sha256,
    string? SilentSwitch,
    string? SilentWithProgressSwitch,
    string? CustomSwitch,
    IReadOnlyList<int> SuccessCodes,
    /// <summary>Known exit codes and what they mean ("cancelledByUser", "packageInUse", "rebootRequiredToFinish"...).</summary>
    IReadOnlyDictionary<int, string> ReturnCodes,
    IReadOnlyList<string> DisplayNames,
    IReadOnlyList<string> ProductCodes);

public sealed record Win32Manifest(
    string ProductId,
    string? Name,
    string? Publisher,
    string? Version,
    IReadOnlyList<Win32Installer> Installers,
    int ProhibitedCount,
    /// <summary>The publisher's website ("PublisherUrl"), offered when only the publisher can help with an install.</summary>
    string? Website = null);
