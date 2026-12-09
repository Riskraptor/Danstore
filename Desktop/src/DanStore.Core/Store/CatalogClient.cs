using System.Text.Json;

namespace DanStore.Core.Store;

/// <summary>
/// Microsoft's DisplayCatalog: the source of truth for what an MSIX product
/// ships. It gives the Windows Update category to ask FE3 for files, every
/// package's exact framework dependencies, its SHA-256, and the package
/// family name that links an installed app back to its Store listing.
/// </summary>
public sealed class CatalogClient(StoreHttp http)
{
    private const string BaseUrl = "https://displaycatalog.mp.microsoft.com/v7.0";

    public async Task<CatalogProduct?> GetProductAsync(string productId, StoreMarket market, CancellationToken ct)
    {
        var url = $"{BaseUrl}/products/{Uri.EscapeDataString(productId)}?{market.CatalogQuery}&fieldsTemplate=Details";
        var json = await http.GetStringAsync(url, ct).ConfigureAwait(false);
        using var doc = StorefrontClient.Parse(json);
        return doc?.RootElement.Prop("Product") is { } product ? ParseProduct(product) : null;
    }

    /// <summary>The Store listing of an installed package family, if it has one.</summary>
    public async Task<CatalogProduct?> LookupByFamilyNameAsync(string packageFamilyName, StoreMarket market, CancellationToken ct)
    {
        var url = $"{BaseUrl}/products/lookup?alternateId=PackageFamilyName&value={Uri.EscapeDataString(packageFamilyName)}&{market.CatalogQuery}&fieldsTemplate=Details";
        var json = await http.GetStringAsync(url, ct).ConfigureAwait(false);
        return ParseProducts(json).FirstOrDefault();
    }

    /// <summary>Many products in as few requests as the service allows (20 per call).</summary>
    public async Task<IReadOnlyList<CatalogProduct>> GetProductsAsync(IEnumerable<string> productIds, StoreMarket market, CancellationToken ct)
    {
        var ids = productIds.Where(id => !string.IsNullOrWhiteSpace(id)).Select(id => id.Trim().ToUpperInvariant()).Distinct().ToList();
        var batches = ids.Chunk(20).Select(async batch =>
        {
            var url = $"{BaseUrl}/products?bigIds={string.Join(',', batch.Select(Uri.EscapeDataString))}&{market.CatalogQuery}&fieldsTemplate=Details";
            return ParseProducts(await http.GetStringAsync(url, ct).ConfigureAwait(false));
        });
        return (await Task.WhenAll(batches).ConfigureAwait(false)).SelectMany(b => b).ToList();
    }

    internal static IReadOnlyList<CatalogProduct> ParseProducts(string? json)
    {
        using var doc = StorefrontClient.Parse(json);
        if (doc is null) return [];
        var list = new List<CatalogProduct>();
        foreach (var p in doc.RootElement.Items("Products"))
        {
            if (ParseProduct(p) is { } product) list.Add(product);
        }
        return list;
    }

    public static CatalogProduct? ParseProductJson(string? json)
    {
        using var doc = StorefrontClient.Parse(json);
        return doc?.RootElement.Prop("Product") is { } product ? ParseProduct(product) : null;
    }

    private static CatalogProduct? ParseProduct(JsonElement p)
    {
        var id = p.Str("ProductId");
        if (id is null) return null;
        var localized = p.Items("LocalizedProperties").FirstOrDefault();
        var properties = p.Prop("Properties");

        string? wuCategory = null, familyName = properties.Str("PackageFamilyName");
        var packages = new List<CatalogPackage>();
        decimal? listPrice = null;
        foreach (var dsa in p.Items("DisplaySkuAvailabilities"))
        {
            var sku = dsa.Prop("Sku");
            // Trials and bundles are extra SKUs; the full app is the first plain one.
            if (sku.Str("SkuType") is { } type && !type.Equals("full", StringComparison.OrdinalIgnoreCase)) continue;
            var skuProps = sku.Prop("Properties");
            var fulfillment = skuProps.Prop("FulfillmentData");
            wuCategory ??= fulfillment.Str("WuCategoryId");
            familyName ??= fulfillment.Str("PackageFamilyName");
            foreach (var pkg in skuProps.Items("Packages"))
            {
                if (ParsePackage(pkg) is { } parsed) packages.Add(parsed);
            }
            foreach (var availability in dsa.Items("Availabilities"))
            {
                if (availability.Prop("OrderManagementData").Prop("Price") is { } price && price.Dec("ListPrice") is { } lp)
                {
                    listPrice = listPrice is null ? lp : Math.Min(listPrice.Value, lp);
                }
            }
            if (packages.Count > 0) break;
        }

        var images = localized.Items("Images")
            .Select(i => (Purpose: i.Str("ImagePurpose")?.ToLowerInvariant(), Url: Json.AbsoluteUrl(i.Str("Uri")), Width: (int)(i.Long("Width") ?? 0)))
            .Where(i => i.Url is not null)
            .ToList();
        string? Image(string purpose, int min) =>
            images.Where(i => i.Purpose == purpose).OrderBy(i => i.Width >= min ? 0 : 1).ThenBy(i => i.Width >= min ? i.Width : -i.Width).Select(i => i.Url).FirstOrDefault();

        return new CatalogProduct
        {
            ProductId = id.ToUpperInvariant(),
            Title = localized.Str("ProductTitle") ?? id,
            Publisher = localized.Str("PublisherName"),
            Description = localized.Str("ProductDescription"),
            PackageFamilyName = familyName,
            PackageIdentityName = properties.Str("PackageIdentityName") ?? PackageNames.IdentityNameOf(familyName),
            WuCategoryId = wuCategory,
            Category = properties.Str("Category"),
            IsGame = string.Equals(p.Str("ProductType"), "Game", StringComparison.OrdinalIgnoreCase),
            ListPrice = listPrice,
            IconUrl = Image("logo", 88) ?? Image("tile", 88) ?? Image("boxart", 88),
            HeroUrl = Image("superheroart", 1200) ?? Image("titledheroart", 1200) ?? Image("hero", 1200),
            Packages = packages,
        };
    }

    private static CatalogPackage? ParsePackage(JsonElement pkg)
    {
        var fullName = pkg.Str("PackageFullName");
        if (fullName is null) return null;
        // Packages also exist for Xbox, HoloLens and the long-gone phone.
        var platforms = pkg.Items("PlatformDependencies").Select(d => d.Str("PlatformName")).OfType<string>().ToList();
        if (platforms.Count > 0 && !platforms.Any(n => n is "Windows.Desktop" or "Windows.Universal")) return null;

        // The blob holds what Windows checks before installing: drivers,
        // Windows versions, device families (the package-level
        // DriverDependencies field is always empty), and a bundle's packages.
        var blob = ApplicabilityBlob.Parse(pkg.Str("PlatformDependencyXmlBlob"));

        var minOs = pkg.Items("PlatformDependencies")
            .Where(d => d.Str("PlatformName") is "Windows.Desktop" or "Windows.Universal")
            .Select(d => d.ULong("MinVersion") ?? 0)
            .Where(v => v > 0)
            .DefaultIfEmpty(0UL)
            .Min();

        return new CatalogPackage(
            fullName,
            pkg.Str("PackageFormat"),
            pkg.Strings("Architectures").Select(a => a.ToLowerInvariant()).ToList(),
            pkg.Items("FrameworkDependencies")
                .Select(d => d.Str("PackageIdentity") is { } name ? new FrameworkDependency(name, PackageNames.DecodeVersion(d.ULong("MinVersion") ?? 0)) : null)
                .OfType<FrameworkDependency>()
                .ToList(),
            blob.BundledPackages,
            pkg.Str("Hash"),
            pkg.Str("HashAlgorithm"),
            pkg.Long("MaxDownloadSizeInBytes") ?? 0,
            pkg.Long("MaxInstallSizeInBytes") ?? 0,
            PackageNames.DecodeVersion(minOs),
            (int)(pkg.Long("PackageRank") ?? 0),
            pkg.Strings("Capabilities"))
        {
            Requirements = blob.Requirements,
        };
    }
}

public sealed record FrameworkDependency(string Name, Version? MinVersion);

/// <summary>One package the catalog lists for a product (an MSIX, or a bundle of them).</summary>
public sealed record CatalogPackage(
    string FullName,
    string? Format,
    IReadOnlyList<string> Architectures,
    IReadOnlyList<FrameworkDependency> Dependencies,
    IReadOnlyList<string> BundledFullNames,
    string? Hash,
    string? HashAlgorithm,
    long DownloadSize,
    long InstallSize,
    Version? MinWindowsVersion,
    int Rank,
    IReadOnlyList<string> Capabilities)
{
    /// <summary>Drivers, Windows version and device families this package needs (from its applicability blob).</summary>
    public PackageRequirements Requirements { get; init; } = PackageRequirements.None;

    public bool IsBundle =>
        Format?.EndsWith("bundle", StringComparison.OrdinalIgnoreCase) == true || BundledFullNames.Count > 0;

    public Version Version => PackageNames.TryParseFullName(FullName, out _, out var v, out _, out _) ? v : new Version(0, 0);

    /// <summary>
    /// The version Windows records once this is installed on the given
    /// architecture: for a bundle, that of the package inside it.
    /// </summary>
    public Version? VersionFor(IReadOnlyList<string> runnable)
    {
        if (!IsBundle) return PackageNames.TryParseFullName(FullName, out _, out var v, out var arch, out _) && (arch == "neutral" || runnable.Contains(arch)) ? v : null;
        foreach (var want in runnable)
        {
            foreach (var inner in BundledFullNames)
            {
                if (PackageNames.TryParseFullName(inner, out _, out var v, out var arch, out _) && arch == want) return v;
            }
        }
        foreach (var inner in BundledFullNames)
        {
            if (PackageNames.TryParseFullName(inner, out _, out var v, out var arch, out _) && arch == "neutral") return v;
        }
        return null;
    }
}

public sealed record CatalogProduct
{
    public required string ProductId { get; init; }
    public required string Title { get; init; }
    public string? Publisher { get; init; }
    public string? Description { get; init; }
    public string? PackageFamilyName { get; init; }
    public string? PackageIdentityName { get; init; }
    public string? WuCategoryId { get; init; }
    public string? Category { get; init; }
    public bool IsGame { get; init; }
    public decimal? ListPrice { get; init; }
    public string? IconUrl { get; init; }
    public string? HeroUrl { get; init; }
    public IReadOnlyList<CatalogPackage> Packages { get; init; } = [];

    public bool IsPaid => ListPrice is > 0;

    /// <summary>The newest package this machine can run.</summary>
    public CatalogPackage? LatestFor(IReadOnlyList<string> runnable) =>
        Packages.Where(p => p.VersionFor(runnable) is not null)
            .OrderByDescending(p => p.VersionFor(runnable))
            .ThenByDescending(p => p.Rank)
            .FirstOrDefault();
}
