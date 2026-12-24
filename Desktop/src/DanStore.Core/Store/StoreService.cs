using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.ExceptionServices;
using DanStore.Core.Platform;
using DanStore.Core.Serialization;

namespace DanStore.Core.Store;

/// <summary>How an app gets onto this PC.</summary>
public abstract record InstallSource(string ProductId, string Title)
{
    public abstract long DownloadSize { get; }
    public abstract string? Version { get; }
}

public sealed record MsixSource(
    string ProductId,
    string Title,
    CatalogProduct Product,
    InstallPlan Plan,
    IReadOnlyDictionary<string, Uri> Urls,
    string AppVersion) : InstallSource(ProductId, Title)
{
    public override long DownloadSize => Plan.TotalSize;
    public override string? Version => AppVersion;
}

public sealed record Win32Source(string ProductId, string Title, Win32Manifest Manifest, Win32InstallChoice Choice) : InstallSource(ProductId, Title)
{
    public override long DownloadSize => 0;
    public override string? Version => Manifest.Version;
}

/// <summary>
/// The one place the app talks to the Store: home rows, search, app pages,
/// and turning a product into something installable.
/// </summary>
/// <param name="fe3SessionFile">Where the Windows Update session is kept between runs (<see cref="Settings.AppPaths.Fe3SessionFile"/>); null keeps it in memory.</param>
public sealed class StoreService(StoreHttp http, IPlatform platform, Func<StoreMarket> market, string? fe3SessionFile = null)
{
    public StorefrontClient Storefront { get; } = new(http);
    public CatalogClient Catalog { get; } = new(http);
    public Fe3Client Fe3 { get; } = new(http, fe3SessionFile);
    public StoreHttp Http => http;

    public StoreMarket Market => market();

    /// <summary>
    /// A page of search results. The first page comes from
    /// <see cref="SearchAhead"/> when it already asked for the same words.
    /// </summary>
    public async Task<SearchPage> SearchAsync(string query, string? cursor, CancellationToken ct)
    {
        var market = Market;
        if (cursor is null && FindAhead(query, market) is { } ahead)
        {
            try
            {
                return await ahead.WaitAsync(ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                Log.Info($"Searching ahead for \"{query.Trim()}\" didn't work ({Log.Causes(ex)}); asking again.");
            }
        }
        return await Storefront.SearchAsync(query, market, cursor, ct).ConfigureAwait(false);
    }

    private const int AheadKept = 4;
    private static readonly TimeSpan AheadLifetime = TimeSpan.FromMinutes(2);
    private readonly List<(string Key, Task<SearchPage> Page, long Started)> _ahead = [];

    /// <summary>
    /// Starts asking for the first page of results while the person is still
    /// looking at the suggestions, so pressing Enter shows them at once: the
    /// Store's search often takes a second or more to answer. The last few are
    /// kept for two minutes. Returns the page on its way (null for no words).
    /// </summary>
    public Task<SearchPage>? SearchAhead(string query)
    {
        var market = Market;
        if (AheadKey(query, market) is not { } key) return null;
        lock (_ahead)
        {
            PruneAhead();
            var known = _ahead.Find(a => a.Key == key).Page;
            if (known is not null) return known;
            var text = query.Trim();
            var page = Task.Run(() => Storefront.SearchAsync(text, market, null, CancellationToken.None));
            // Seen here, so a failure nobody waits for isn't reported as an error: the search asks again.
            _ = page.ContinueWith(static t => _ = t.Exception, CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            _ahead.Add((key, page, Stopwatch.GetTimestamp()));
            if (_ahead.Count > AheadKept) _ahead.RemoveAt(0);
            return page;
        }
    }

    private Task<SearchPage>? FindAhead(string query, StoreMarket market)
    {
        if (AheadKey(query, market) is not { } key) return null;
        lock (_ahead)
        {
            PruneAhead();
            return _ahead.Find(a => a.Key == key).Page;
        }
    }

    private void PruneAhead() =>
        _ahead.RemoveAll(a => a.Page.IsFaulted || a.Page.IsCanceled || Stopwatch.GetElapsedTime(a.Started) > AheadLifetime);

    private static string? AheadKey(string query, StoreMarket market)
    {
        var text = query.Trim();
        return text.Length == 0 ? null : $"{market.Market}|{market.Locale}|{text.ToLowerInvariant()}";
    }

    /// <summary>A chart, fresh from the Store; saved in <see cref="Cache"/> for the next start.</summary>
    public Task<AppCollection> GetCollectionAsync(string id, ProductKind kind, int size, CancellationToken ct) =>
        GetCollectionAsync(id, kind, size, null, 0, ct);

    /// <summary>
    /// A page of a chart (of one category's apps when <paramref name="category"/>
    /// is given), fresh from the Store. The first page is saved in <see cref="Cache"/>
    /// for the next start; later pages are only ever shown after it.
    /// </summary>
    public async Task<AppCollection> GetCollectionAsync(string id, ProductKind kind, int size, string? category, int skip, CancellationToken ct)
    {
        var market = Market;
        var collection = await Storefront.GetCollectionAsync(id, kind, market, size, category, skip, ct).ConfigureAwait(false);
        if (skip == 0 && collection.Apps.Count > 0) Cache?.Write(CollectionKey(id, kind, size, market, category), collection, CacheJson.Default.AppCollection);
        return collection;
    }

    /// <summary>The categories of apps (or genres of games), fresh from the Store; saved in <see cref="Cache"/>.</summary>
    public async Task<IReadOnlyList<StoreCategory>> GetCategoriesAsync(ProductKind kind, CancellationToken ct)
    {
        var market = Market;
        var categories = await Storefront.GetCategoriesAsync(kind, market, ct).ConfigureAwait(false);
        if (categories.Count > 0) Cache?.Write(CategoriesKey(kind, market), categories.ToList(), CacheJson.Default.ListStoreCategory);
        return categories;
    }

    /// <summary>The categories as DanStore saw them last time (read on a worker thread), or null.</summary>
    public Task<Cached<List<StoreCategory>>?> CachedCategoriesAsync(ProductKind kind) =>
        Cache is { } cache
            ? cache.ReadAsync(CategoriesKey(kind, Market), CacheJson.Default.ListStoreCategory)
            : Task.FromResult<Cached<List<StoreCategory>>?>(null);

    /// <summary>How long what <see cref="WithoutEmptyCategoriesAsync"/> found is trusted.</summary>
    public static readonly TimeSpan CategoryCheckFor = TimeSpan.FromDays(7);

    /// <summary>How many categories <see cref="WithoutEmptyCategoriesAsync"/> asks about at once.</summary>
    private const int CategoryChecksAtOnce = 4;

    /// <summary>
    /// <paramref name="categories"/> without the ones the Store lists but has no
    /// apps in (Games' Companion, Social and Video, say). Each category not
    /// checked in the last 7 days has its top free chart asked for one app, at
    /// most 4 at a time, in one try each. Only a chart that says it has 0 apps
    /// leaves its category out: one that failed or came back blank says
    /// nothing, and is asked about again next time. What is found is saved.
    /// </summary>
    public async Task<IReadOnlyList<StoreCategory>> WithoutEmptyCategoriesAsync(ProductKind kind, IReadOnlyList<StoreCategory> categories, CancellationToken ct)
    {
        var market = Market;
        var check = await KnownCategoryCheckAsync(kind, market).ConfigureAwait(false);
        var toCheck = categories.Select(c => c.Id).Distinct().Where(id => check?.Checked.Contains(id) != true).ToList();
        if (toCheck.Count == 0) return Without(check, categories);

        var found = new ConcurrentDictionary<string, bool>();
        await Parallel.ForEachAsync(toCheck, new ParallelOptions { MaxDegreeOfParallelism = CategoryChecksAtOnce, CancellationToken = ct }, async (id, token) =>
        {
            var url = StorefrontClient.CollectionUrl("TopFree", kind, market, 1, id, 0);
            try
            {
                using var response = await http.SendAsync(() =>
                {
                    var request = new HttpRequestMessage(HttpMethod.Get, url);
                    request.Headers.Accept.ParseAdd("application/json");
                    return request;
                }, token, attempts: 1).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode) return;
                if (StorefrontClient.ParseCollection("TopFree", await response.Content.ReadAsStringAsync(token).ConfigureAwait(false)).Total is { } total)
                    found[id] = total == 0;
            }
            // An answer that isn't a chart (a Wi-Fi sign-in page with "200 OK", say) says nothing either.
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or StoreServiceException && !token.IsCancellationRequested)
            {
                Log.Info($"Checking category {id} ({kind}): {Log.Causes(ex)}");
            }
        }).ConfigureAwait(false);

        if (found.IsEmpty) return Without(check, categories);
        // Added to a check that is still trusted, it keeps that check's time, so nothing is trusted past 7 days.
        check = new CategoryCheck(
            check?.CheckedUtc ?? Now(),
            [.. check?.Checked ?? [], .. found.Keys],
            [.. check?.Empty ?? [], .. found.Where(f => f.Value).Select(f => f.Key)]);
        Cache?.Write(CategoryCheckKey(kind, market), check, CacheJson.Default.CategoryCheck);
        var empty = found.Where(f => f.Value).Select(f => f.Key).ToList();
        if (empty.Count > 0) Log.Info($"Categories with no apps ({kind}, {market.Market}): {string.Join(", ", empty)}");
        return Without(check, categories);
    }

    /// <summary><paramref name="categories"/> without the ones a check in the last 7 days found empty; asks nothing.</summary>
    public async Task<IReadOnlyList<StoreCategory>> WithoutKnownEmptyCategoriesAsync(ProductKind kind, IReadOnlyList<StoreCategory> categories) =>
        Without(await KnownCategoryCheckAsync(kind, Market).ConfigureAwait(false), categories);

    private static IReadOnlyList<StoreCategory> Without(CategoryCheck? check, IReadOnlyList<StoreCategory> categories) =>
        check is null || check.Empty.Count == 0 ? categories : categories.Where(c => !check.Empty.Contains(c.Id)).ToList();

    /// <summary>The saved check, while it is less than 7 days old.</summary>
    private async Task<CategoryCheck?> KnownCategoryCheckAsync(ProductKind kind, StoreMarket market)
    {
        if (Cache is not { } cache) return null;
        var saved = (await cache.ReadAsync(CategoryCheckKey(kind, market), CacheJson.Default.CategoryCheck).ConfigureAwait(false))?.Value;
        var age = cache.UtcNow - saved?.CheckedUtc;
        return saved is not null && age >= TimeSpan.Zero && age < CategoryCheckFor ? saved : null;
    }

    private DateTime Now() => Cache?.UtcNow ?? DateTime.UtcNow;

    /// <summary>
    /// The category an app's page names (in the Store's language), for opening
    /// its charts: from the list saved last time, or the Store's own when that
    /// doesn't have it. Without either, a category by that name: the
    /// storefront knows its categories by their English names.
    /// </summary>
    public async Task<StoreCategory> FindCategoryAsync(ProductKind kind, string name, CancellationToken ct)
    {
        var saved = (await CachedCategoriesAsync(kind).ConfigureAwait(false))?.Value;
        if (StoreCategory.Find(saved, name) is { } known) return known;
        try
        {
            if (StoreCategory.Find(await GetCategoriesAsync(kind, ct).ConfigureAwait(false), name) is { } found) return found;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            Log.Info($"Categories for \"{name}\": {Log.Causes(ex)}");
        }
        return new StoreCategory(name.Trim(), name.Trim());
    }

    /// <summary>An app's star ratings, or null when it has none.</summary>
    public Task<RatingSummary?> GetRatingSummaryAsync(string productId, CancellationToken ct) =>
        Storefront.GetRatingSummaryAsync(productId, Market, ct);

    /// <summary>A page of an app's reviews.</summary>
    public Task<ReviewPage> GetReviewsAsync(string productId, ReviewOrder order, int skip, int pageSize, CancellationToken ct) =>
        Storefront.GetReviewsAsync(productId, Market, order, skip, pageSize, ct);

    /// <summary>An app page: the storefront's rich listing, with the catalog filling any gaps.</summary>
    public async Task<AppDetails?> GetDetailsAsync(string productId, CancellationToken ct)
    {
        var details = Storefront.GetProductAsync(productId, Market, ct);
        var catalog = StoreIds.IsWin32ProductId(productId) ? Task.FromResult<CatalogProduct?>(null) : SafeCatalogAsync(productId, ct);
        var result = await details.ConfigureAwait(false);
        var product = await catalog.ConfigureAwait(false);
        if (result is null)
        {
            if (product is null) return null;
            result = new AppDetails
            {
                ProductId = product.ProductId,
                Title = product.Title,
                Publisher = product.Publisher,
                Description = product.Description,
                IconUrl = product.IconUrl,
                HeroUrl = product.HeroUrl,
                Kind = product.IsGame ? ProductKind.Game : ProductKind.App,
                Categories = product.Category is { } c ? [c] : [],
                PackageFamilyNames = product.PackageFamilyName is { } f ? [f] : [],
            };
        }
        if (product is not null)
        {
            var latest = product.LatestFor(PackageNames.RunnableArchitectures(platform.SystemArchitecture));
            result = result with
            {
                HeroUrl = result.HeroUrl ?? product.HeroUrl,
                PackageFamilyNames = result.PackageFamilyNames.Count > 0 ? result.PackageFamilyNames : product.PackageFamilyName is { } f ? [f] : [],
                ApproximateSize = result.ApproximateSize ?? (latest?.DownloadSize > 0 ? latest.DownloadSize : null),
                Version = result.Version ?? latest?.VersionFor(PackageNames.RunnableArchitectures(platform.SystemArchitecture))?.ToString(),
                Architectures = result.Architectures.Count > 0 ? result.Architectures : latest?.Architectures ?? [],
                Permissions = result.Permissions.Count > 0 ? result.Permissions : latest?.Capabilities ?? [],
            };
        }
        return result;
    }

    private async Task<CatalogProduct?> SafeCatalogAsync(string productId, CancellationToken ct)
    {
        try { return await GetCatalogProductAsync(productId, ct).ConfigureAwait(false); }
        catch (Exception ex) when (ex is StoreServiceException or HttpRequestException || (ex is OperationCanceledException && !ct.IsCancellationRequested))
        {
            // No internet, or no answer in time: the storefront's half of the page is enough.
            Log.Warn($"Catalog lookup for {productId} failed: {Log.Causes(ex)}");
            return null;
        }
    }

    /// <summary>How long a product's catalog entry is reused (the app page, then the install that follows it).</summary>
    internal static readonly TimeSpan CatalogLifetime = TimeSpan.FromMinutes(10);

    private readonly Dictionary<string, (Task<CatalogProduct?> Task, DateTime FetchedUtc)> _catalog = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// A product's catalog entry, asked for once and shared for a few minutes:
    /// the app page and the install that follows it (or a lookup already on
    /// its way) don't each ask DisplayCatalog again.
    /// </summary>
    public Task<CatalogProduct?> GetCatalogProductAsync(string productId, CancellationToken ct)
    {
        var market = Market;
        var key = $"{productId.Trim().ToUpperInvariant()}|{market.Market}|{market.Language}";
        Task<CatalogProduct?> task;
        lock (_catalog)
        {
            if (_catalog.TryGetValue(key, out var cached) && DateTime.UtcNow - cached.FetchedUtc < CatalogLifetime && !cached.Task.IsFaulted && !cached.Task.IsCanceled)
                return cached.Task.WaitAsync(ct);
            // Not tied to this caller: someone else may be waiting for the same answer.
            task = Catalog.GetProductAsync(productId, market, CancellationToken.None);
            var entry = (task, DateTime.UtcNow);
            _catalog[key] = entry;
            _ = task.ContinueWith(t =>
            {
                if (t.IsCompletedSuccessfully) return;
                // Whoever asked may have left the page: the failure is seen here, so it isn't reported as a crash.
                _ = t.Exception;
                lock (_catalog)
                {
                    if (_catalog.TryGetValue(key, out var current) && current == entry) _catalog.Remove(key);
                }
            }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }
        return task.WaitAsync(ct);
    }

    private bool HasCatalog(string productId)
    {
        var market = Market;
        lock (_catalog)
        {
            return _catalog.TryGetValue($"{productId.Trim().ToUpperInvariant()}|{market.Market}|{market.Language}", out var cached)
                   && DateTime.UtcNow - cached.FetchedUtc < CatalogLifetime;
        }
    }

    /// <summary>Works out exactly what to download for this PC, with fresh links.</summary>
    public Task<InstallSource> ResolveAsync(string productId, bool preferUserScope, CancellationToken ct) =>
        ResolveAsync(productId, preferUserScope, allFrameworks: false, ct);

    /// <param name="allFrameworks">Include every framework Windows Update lists for the app.</param>
    public async Task<InstallSource> ResolveAsync(string productId, bool preferUserScope, bool allFrameworks, CancellationToken ct)
    {
        productId = productId.Trim().ToUpperInvariant();
        if (StoreIds.IsWin32ProductId(productId)) return await ResolveWin32Async(productId, preferUserScope, ct).ConfigureAwait(false);

        var total = Stopwatch.StartNew();
        // The catalog entry and the Windows Update session don't depend on each
        // other, so both are asked for at once.
        var session = WarmUpSessionAsync(ct);
        var catalogKept = HasCatalog(productId);
        var product = await GetCatalogProductAsync(productId, ct).ConfigureAwait(false)
                      ?? throw new InstallBlockedException("This app isn't available in the Store in your region.");
        var catalogMs = total.ElapsedMilliseconds;
        if (product.IsPaid)
            throw new InstallBlockedException("This is a paid app. Buy it in the Microsoft Store; DanStore installs free apps.") { Because = BlockedBecause.Paid };
        if (product.WuCategoryId is null)
        {
            // A few listings deliver a classic installer under a Store ID.
            var manifest = await Storefront.GetManifestAsync(productId, Market, ct).ConfigureAwait(false);
            if (manifest is { Installers.Count: > 0 }) return await WithRealInstallerAsync(Win32(productId, product.Title, manifest, preferUserScope), ct).ConfigureAwait(false);
            throw new InstallBlockedException("This product can't be downloaded (it may be a subscription, a bundle or an add-on).") { Because = BlockedBecause.NotSoldAlone };
        }

        var sessionMs = await session.ConfigureAwait(false);
        var step = Stopwatch.StartNew();
        var files = await Fe3.GetFilesAsync(product.WuCategoryId, ct).ConfigureAwait(false);
        var filesMs = step.ElapsedMilliseconds;
        var plan = PackagePlanner.Plan(files, product, platform.SystemArchitecture, platform.OsVersion, platform.GetFrameworkVersion, allFrameworks, PcProfile.Of(platform));

        step.Restart();
        var urls = new Dictionary<string, Uri>(StringComparer.OrdinalIgnoreCase);
        var tasks = plan.Files.Select(async f => (f.PackageFullName, Url: await Fe3.GetDownloadUrlAsync(f, ct).ConfigureAwait(false)));
        foreach (var (name, url) in await Task.WhenAll(tasks).ConfigureAwait(false)) urls[name] = url;
        var linksMs = step.ElapsedMilliseconds;
        // A bundle's own version differs from the app's; report the one Windows shows.
        var catalogPackage = product.Packages.FirstOrDefault(p => string.Equals(p.FullName, plan.Main.PackageFullName, StringComparison.OrdinalIgnoreCase));
        var version = catalogPackage?.VersionFor([plan.Architecture]) ?? (plan.Main.IsBundle ? null : plan.Main.Version);
        Log.Info($"Found the files for {product.Title} ({productId}) in {total.ElapsedMilliseconds} ms: catalog {catalogMs} ms{(catalogKept ? " (already fetched)" : "")}, " +
                 $"Windows Update session {sessionMs} ms (alongside the catalog), file list {filesMs} ms, {urls.Count} download link{(urls.Count == 1 ? "" : "s")} {linksMs} ms");
        return new MsixSource(product.ProductId, product.Title, product, plan, urls, (version ?? plan.Main.Version).ToString());
    }

    /// <summary>Opens (or reuses) the Windows Update session and says how long that took; a failure is left for the file list to report.</summary>
    private async Task<long> WarmUpSessionAsync(CancellationToken ct)
    {
        var watch = Stopwatch.StartNew();
        try
        {
            await Fe3.WarmUpAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            Log.Warn($"Windows Update session couldn't be opened ahead of time: {Log.Causes(ex)}");
        }
        return watch.ElapsedMilliseconds;
    }

    private async Task<InstallSource> ResolveWin32Async(string productId, bool preferUserScope, CancellationToken ct)
    {
        var watch = Stopwatch.StartNew();
        var manifest = await Storefront.GetManifestAsync(productId, Market, ct).ConfigureAwait(false)
                       ?? throw new InstallBlockedException("This app's installer isn't available right now.");
        Log.Info($"Found the installer for {manifest.Name ?? productId} ({productId}) in {watch.ElapsedMilliseconds} ms");
        return await WithRealInstallerAsync(Win32(productId, manifest.Name ?? productId, manifest, preferUserScope), ct).ConfigureAwait(false);
    }

    /// <summary>
    /// When the listing's installer only downloads the real one (see
    /// <see cref="WebBootstrappers"/>), the real one in its place, found the
    /// way the bootstrapper finds it, so DanStore's own downloader fetches it.
    /// </summary>
    private async Task<Win32Source> WithRealInstallerAsync(Win32Source source, CancellationToken ct)
    {
        if (WebBootstrappers.LookupUrl(source.Choice.Installer) is not { } lookup) return source;
        var watch = Stopwatch.StartNew();
        string? answer;
        try
        {
            answer = await http.GetStringAsync(lookup, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is StoreServiceException or HttpRequestException or TimeoutException
                                   || (ex is TaskCanceledException && !ct.IsCancellationRequested))
        {
            // The bootstrapper would ask the same server with no retries, and fail the same way.
            Log.Warn($"{source.Title}: couldn't ask {new Uri(lookup).Host} for its installer: {Log.Causes(ex)}");
            throw new StoreServiceException($"Couldn't reach {source.Title}'s download server. Check your internet connection, then try again.", inner: ex);
        }
        if (WebBootstrappers.RealInstaller(source.Choice, answer) is not { } real)
        {
            Log.Warn($"{source.Title}: {new Uri(lookup).Host} didn't name an installer DanStore can check; running the Store's own installer");
            return source;
        }
        Log.Info($"{source.Title}: the Store's installer only downloads {real.FileName}, so DanStore downloads it itself (found in {watch.ElapsedMilliseconds} ms)");
        // The version it really installs, shown while it downloads (the listing's is often older).
        var version = WebBootstrappers.ProductVersion(answer);
        return source with { Choice = real, Manifest = version is null ? source.Manifest : source.Manifest with { Version = version } };
    }

    private Win32Source Win32(string productId, string title, Win32Manifest manifest, bool preferUserScope)
    {
        var language = System.Globalization.CultureInfo.CurrentUICulture.Name;
        var choice = Win32InstallerPicker.Pick(manifest, platform.SystemArchitecture, language, preferUserScope);
        if (choice is null)
        {
            if (Win32InstallerPicker.WhyNone(manifest, platform.SystemArchitecture, language) is { } why)
                throw new InstallBlockedException(why) { Because = BlockedBecause.Other };
            throw new InstallBlockedException(manifest.ProhibitedCount > 0
                ? "The publisher only allows this app to be installed by the Microsoft Store."
                : $"This app has no installer for {PackagePlanner.DescribeArchitecture(platform.SystemArchitecture)} PCs.")
            {
                Because = manifest.ProhibitedCount > 0 ? BlockedBecause.PublisherOnly : BlockedBecause.Other,
            };
        }
        return new Win32Source(productId, manifest.Name ?? title, manifest, choice);
    }

    // ── Browsing: answers saved between runs, quick lookups, suggestions ──

    /// <summary>Where charts and Home's banners are kept between runs; null keeps nothing.</summary>
    public ResponseCache? Cache { get; set; }

    /// <summary>The chart (its first page) as DanStore saw it last time (read on a worker thread), or null.</summary>
    public Task<Cached<AppCollection>?> CachedCollectionAsync(string id, ProductKind kind, int size, string? category = null) =>
        Cache is { } cache
            ? cache.ReadAsync(CollectionKey(id, kind, size, Market, category), CacheJson.Default.AppCollection)
            : Task.FromResult<Cached<AppCollection>?>(null);

    /// <summary>The summaries as DanStore saw them last time (read on a worker thread), or null.</summary>
    public Task<Cached<List<ProductSummary>>?> CachedSummariesAsync(IEnumerable<string> productIds) =>
        Cache is { } cache
            ? cache.ReadAsync(SummariesKey(Normalize(productIds), Market), CacheJson.Default.ListProductSummary)
            : Task.FromResult<Cached<List<ProductSummary>>?>(null);

    /// <summary>
    /// Title, icon and banner art for a set of products, all at once: one
    /// catalog request for Store apps, and the storefront (several at a time)
    /// for desktop apps, which the catalog doesn't list. Products that can't
    /// be found are left out; it fails only when nothing could be found.
    /// </summary>
    public async Task<IReadOnlyList<ProductSummary>> GetSummariesAsync(IEnumerable<string> productIds, CancellationToken ct)
    {
        var market = Market;
        var ids = Normalize(productIds);
        var found = new ConcurrentDictionary<string, ProductSummary>(StringComparer.OrdinalIgnoreCase);
        var catalogIds = ids.Where(id => !StoreIds.IsWin32ProductId(id)).ToList();
        var catalog = catalogIds.Count == 0 ? Task.CompletedTask : LookUpCatalogAsync();
        var desktop = Parallel.ForEachAsync(ids.Where(StoreIds.IsWin32ProductId), new ParallelOptions { MaxDegreeOfParallelism = 6, CancellationToken = ct }, async (id, token) =>
        {
            try
            {
                if (await Storefront.GetProductAsync(id, market, token).ConfigureAwait(false) is { } d) found[d.ProductId] = Summarize(d);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Log.Warn($"Looking up {id}: {Log.Causes(ex)}");
            }
        });
        ExceptionDispatchInfo? failure = null;
        try
        {
            await catalog.ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.Warn($"Catalog lookup of {catalogIds.Count} products: {Log.Causes(ex)}");
            failure = ExceptionDispatchInfo.Capture(ex);
        }
        await desktop.ConfigureAwait(false);
        if (found.IsEmpty && ids.Count > 0)
        {
            failure?.Throw();
            throw new StoreServiceException("The Store didn't know any of these apps.");
        }

        var key = SummariesKey(ids, market);
        if (found.Count < ids.Count && Cache?.Read(key, CacheJson.Default.ListProductSummary) is { } previous)
        {
            // Keep what was known last time for the ones that didn't answer now.
            foreach (var old in previous.Value) found.TryAdd(old.ProductId, old);
        }
        var list = ids.Select(id => found.GetValueOrDefault(id)).OfType<ProductSummary>().ToList();
        Cache?.Write(key, list, CacheJson.Default.ListProductSummary);
        return list;

        async Task LookUpCatalogAsync()
        {
            foreach (var p in await Catalog.GetProductsAsync(catalogIds, market, ct).ConfigureAwait(false)) found[p.ProductId] = Summarize(p);
        }
    }

    /// <summary>
    /// Suggestions for the search box: the Store's own, or when it has none,
    /// the first few search results.
    /// </summary>
    public async Task<Suggestions> SuggestAsync(string text, CancellationToken ct)
    {
        var prefix = text.Trim();
        if (prefix.Length == 0) return Suggestions.None;
        IReadOnlyList<string> terms = [];
        try
        {
            var suggestions = await Storefront.SuggestAsync(prefix, Market, ct).ConfigureAwait(false);
            if (suggestions.Apps.Count > 0) return suggestions;
            terms = suggestions.Terms;
        }
        catch (StoreServiceException ex)
        {
            Log.Warn($"Suggestions for \"{prefix}\": {Log.Causes(ex)}");
        }
        var page = await SearchAsync(prefix, null, ct).ConfigureAwait(false);
        var apps = page.Results.Take(5)
            .Select(c => new SuggestedApp(c.ProductId, c.Title, c.IconUrl, c.Kind == ProductKind.Game ? "Game" : "App", c.Kind))
            .ToList();
        return new Suggestions(apps, terms);
    }

    internal static string CollectionKey(string id, ProductKind kind, int size, StoreMarket market, string? category = null) =>
        $"collection|{market.Locale}|{kind}|{id.ToLowerInvariant()}|{size}" + (string.IsNullOrEmpty(category) ? "" : $"|{category.ToLowerInvariant()}");

    internal static string CategoriesKey(ProductKind kind, StoreMarket market) => $"categories|{market.Locale}|{kind}";

    internal static string CategoryCheckKey(ProductKind kind, StoreMarket market) => $"categorycheck|{market.Market}|{kind}";

    internal static string SummariesKey(IReadOnlyList<string> ids, StoreMarket market) =>
        $"summaries|{market.Locale}|{string.Join(',', ids)}";

    private static List<string> Normalize(IEnumerable<string> ids) =>
        ids.Where(id => !string.IsNullOrWhiteSpace(id)).Select(id => id.Trim().ToUpperInvariant()).Distinct().ToList();

    private static ProductSummary Summarize(CatalogProduct p) =>
        new(p.ProductId, p.Title, p.Publisher, p.IconUrl, p.HeroUrl, p.IsGame ? ProductKind.Game : ProductKind.App, p.Category, p.IsPaid);

    private static ProductSummary Summarize(AppDetails d) =>
        new(d.ProductId, d.Title, d.Publisher, d.IconUrl, d.HeroUrl, d.Kind, d.Categories.FirstOrDefault(), !d.IsFree);
}
