using System.Diagnostics;
using DanStore.Core.Platform;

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

    public Task<SearchPage> SearchAsync(string query, string? cursor, CancellationToken ct) =>
        Storefront.SearchAsync(query, Market, cursor, ct);

    public Task<AppCollection> GetCollectionAsync(string id, ProductKind kind, int size, CancellationToken ct) =>
        Storefront.GetCollectionAsync(id, kind, Market, size, ct);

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
        catch (StoreServiceException ex)
        {
            Log.Warn($"Catalog lookup for {productId} failed: {ex.Message}");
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
            throw new InstallBlockedException("This is a paid app. Buy it in the Microsoft Store; DanStore installs free apps.");
        if (product.WuCategoryId is null)
        {
            // A few listings deliver a classic installer under a Store ID.
            var manifest = await Storefront.GetManifestAsync(productId, Market, ct).ConfigureAwait(false);
            if (manifest is { Installers.Count: > 0 }) return Win32(productId, product.Title, manifest, preferUserScope);
            throw new InstallBlockedException("This product can't be downloaded (it may be a subscription, a bundle or an add-on).");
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
            Log.Warn($"Windows Update session couldn't be opened ahead of time: {ex.Message}");
        }
        return watch.ElapsedMilliseconds;
    }

    private async Task<InstallSource> ResolveWin32Async(string productId, bool preferUserScope, CancellationToken ct)
    {
        var watch = Stopwatch.StartNew();
        var manifest = await Storefront.GetManifestAsync(productId, Market, ct).ConfigureAwait(false)
                       ?? throw new InstallBlockedException("This app's installer isn't available right now.");
        Log.Info($"Found the installer for {manifest.Name ?? productId} ({productId}) in {watch.ElapsedMilliseconds} ms");
        return Win32(productId, manifest.Name ?? productId, manifest, preferUserScope);
    }

    private Win32Source Win32(string productId, string title, Win32Manifest manifest, bool preferUserScope)
    {
        var choice = Win32InstallerPicker.Pick(manifest, platform.SystemArchitecture, System.Globalization.CultureInfo.CurrentUICulture.Name, preferUserScope);
        if (choice is null)
        {
            throw new InstallBlockedException(manifest.ProhibitedCount > 0
                ? "The publisher only allows this app to be installed by the Microsoft Store."
                : $"This app has no installer for {PackagePlanner.DescribeArchitecture(platform.SystemArchitecture)} PCs.");
        }
        return new Win32Source(productId, manifest.Name ?? title, manifest, choice);
    }
}
