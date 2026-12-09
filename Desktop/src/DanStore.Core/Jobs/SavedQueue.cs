using DanStore.Core.Store;

namespace DanStore.Core.Jobs;

/// <summary>The install queue as saved to jobs.json, so it survives closing DanStore.</summary>
public sealed class SavedQueue
{
    public List<SavedJob> Jobs { get; set; } = [];
}

public sealed class SavedJob
{
    public required JobRequest Request { get; init; }
    public JobState State { get; init; }
    public DateTime QueuedAt { get; init; }
    public string? Version { get; init; }
    public string? StatusText { get; init; }
    public string? Error { get; init; }
    /// <summary>A failure's code, for whoever looks into it (see <see cref="InstallJob.ErrorDetails"/>).</summary>
    public string? ErrorDetails { get; init; }
    /// <summary>The publisher's website a failed desktop app offers (see <see cref="InstallJob.Website"/>).</summary>
    public string? Website { get; init; }
    public DateTime? FinishedAt { get; init; }
    public long Received { get; init; }
    public long Total { get; init; }
    public string? OutputFolder { get; init; }
    public string? InstalledFamilyName { get; init; }
    /// <summary>A classic installer (run as its own process), not an MSIX package.</summary>
    public bool Win32 { get; init; }
    /// <summary>An unfinished job's place in the line (see <see cref="InstallJob.QueuePosition"/>); 0 in queues saved before the line could be reordered.</summary>
    public int Position { get; init; }
    /// <summary>What an unfinished MSIX job downloads, so it carries on after a restart without asking the Store again.</summary>
    public SavedPlan? Plan { get; init; }
}

/// <summary>
/// The files an MSIX install plan downloads, with their signed links and
/// when they were found. Enough to carry on downloading and installing; the
/// app's full catalog entry is fetched again alongside.
/// </summary>
public sealed class SavedPlan
{
    public DateTime ResolvedUtc { get; init; }
    public string? ProductId { get; init; }
    public string? Title { get; init; }
    public string? Publisher { get; init; }
    public string? IconUrl { get; init; }
    public string? PackageFamilyName { get; init; }
    public string? AppVersion { get; init; }
    public string Architecture { get; init; } = "neutral";
    public string? ExpectedSha256 { get; init; }
    public List<string> AlreadyInstalledDependencies { get; init; } = [];
    /// <summary>In install order: frameworks first, the app last.</summary>
    public List<SavedPlanFile> Files { get; init; } = [];

    public static SavedPlan From(MsixSource source, DateTime resolvedUtc) => new()
    {
        ResolvedUtc = resolvedUtc,
        ProductId = source.ProductId,
        Title = source.Title,
        Publisher = source.Product.Publisher,
        IconUrl = source.Product.IconUrl,
        PackageFamilyName = source.Product.PackageFamilyName,
        AppVersion = source.AppVersion,
        Architecture = source.Plan.Architecture,
        ExpectedSha256 = source.Plan.ExpectedSha256,
        AlreadyInstalledDependencies = source.Plan.AlreadyInstalledDependencies.ToList(),
        Files = source.Plan.Files.Select(f => new SavedPlanFile
        {
            UpdateId = f.UpdateId,
            RevisionNumber = f.RevisionNumber,
            PackageFullName = f.PackageFullName,
            Extension = f.Extension,
            Size = f.Size,
            Digest = f.Digest,
            DigestAlgorithm = f.DigestAlgorithm,
            IdentityName = f.IdentityName,
            IsFramework = f.IsFramework,
            IsBundle = f.IsBundle,
            BundledArchitectures = f.BundledArchitectures.ToList(),
            Url = source.Urls.TryGetValue(f.PackageFullName, out var url) ? url.AbsoluteUri : null,
        }).ToList(),
    };

    /// <summary>
    /// The plan as an install source again. <paramref name="product"/> is the
    /// app's catalog entry when it is at hand; without it, a stand-in made
    /// from what was saved does for downloading and installing.
    /// </summary>
    public MsixSource? ToSource(CatalogProduct? product = null)
    {
        if (ProductId is null || Files.Count == 0 || Files.Any(f => f.Url is null || !Uri.IsWellFormedUriString(f.Url, UriKind.Absolute))) return null;
        var files = Files.Select(f => new Fe3File
        {
            UpdateId = f.UpdateId,
            RevisionNumber = f.RevisionNumber,
            PackageFullName = f.PackageFullName,
            Extension = f.Extension,
            Size = f.Size,
            Digest = f.Digest,
            DigestAlgorithm = f.DigestAlgorithm,
            IdentityName = f.IdentityName,
            IsFramework = f.IsFramework,
            IsBundle = f.IsBundle,
            BundledArchitectures = f.BundledArchitectures,
        }).ToList();
        var plan = new InstallPlan(files[^1], files.Take(files.Count - 1).ToList(), AlreadyInstalledDependencies, Architecture, ExpectedSha256);
        product ??= new CatalogProduct
        {
            ProductId = ProductId,
            Title = Title ?? ProductId,
            Publisher = Publisher,
            IconUrl = IconUrl,
            PackageFamilyName = PackageFamilyName,
        };
        var urls = Files.ToDictionary(f => f.PackageFullName, f => new Uri(f.Url!), StringComparer.OrdinalIgnoreCase);
        return new MsixSource(ProductId, Title ?? product.Title, product, plan, urls, AppVersion ?? plan.Main.Version.ToString());
    }
}

public sealed class SavedPlanFile
{
    public required string UpdateId { get; init; }
    public required string RevisionNumber { get; init; }
    public required string PackageFullName { get; init; }
    public string? Extension { get; init; }
    public long Size { get; init; }
    public string? Digest { get; init; }
    public string? DigestAlgorithm { get; init; }
    public string? IdentityName { get; init; }
    public bool IsFramework { get; init; }
    public bool IsBundle { get; init; }
    public List<string> BundledArchitectures { get; init; } = [];
    public string? Url { get; init; }
}
