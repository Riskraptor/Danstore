using DanStore.Core.Platform;

namespace DanStore.Core.Store;

/// <summary>What to download and install for one MSIX app, in install order: frameworks first.</summary>
public sealed record InstallPlan(
    Fe3File Main,
    IReadOnlyList<Fe3File> Dependencies,
    IReadOnlyList<string> AlreadyInstalledDependencies,
    string Architecture,
    string? ExpectedSha256)
{
    public long TotalSize => Main.Size + Dependencies.Sum(d => d.Size);
    public IEnumerable<Fe3File> Files => Dependencies.Append(Main);
}

/// <summary>Why an app can't be installed through DanStore.</summary>
public sealed class InstallBlockedException(string message) : Exception(message)
{
    /// <summary>The driver, Windows version or device family this PC lacks, when that's the reason.</summary>
    public UnmetRequirement? Unmet { get; init; }

    /// <summary>The kind of reason, so the app page can say it before Install is pressed (see <see cref="StoreOnly"/>).</summary>
    public BlockedBecause Because { get; init; } = BlockedBecause.Other;
}

public enum BlockedBecause
{
    /// <summary>Not available here, or not for this PC: the Microsoft Store can't install it either.</summary>
    Other,
    /// <summary>Windows Update offers no files for it (games the Xbox app installs, mostly).</summary>
    NoDownload,
    /// <summary>Every package is encrypted for the Microsoft Store.</summary>
    CopyProtected,
    /// <summary>Nothing of its own to download: a bundle, an edition sold as a set, a membership or an add-on.</summary>
    NotSoldAlone,
    /// <summary>The publisher lets only the Microsoft Store run its installer.</summary>
    PublisherOnly,
    Paid,
}

/// <summary>
/// Picks, out of everything Windows Update offers for a product, the exact
/// files this machine needs: the newest version of the app it can run
/// (a bundle when there is one, so Windows takes the native package) whose
/// drivers and device family this PC has, falling back to an older version
/// when the newest needs, say, a newer graphics driver; and
/// for each framework the app declares, the newest build for the
/// architecture that will actually run, unless that framework is already
/// installed at a high enough version.
/// </summary>
public static class PackagePlanner
{
    /// <param name="installedVersion">Version of a framework installed for an architecture, or null.</param>
    /// <param name="allFrameworks">Take every framework Windows Update lists, not just the ones the catalog names
    /// (the retry after Windows reports a missing dependency).</param>
    /// <param name="pc">This PC's drivers and device family; without it, driver requirements aren't checked
    /// (Windows still checks them when it installs).</param>
    public static InstallPlan Plan(
        IReadOnlyList<Fe3File> files,
        CatalogProduct? product,
        string systemArchitecture,
        Version osVersion,
        Func<string, string, Version?> installedVersion,
        bool allFrameworks = false,
        PcProfile? pc = null)
    {
        pc ??= new PcProfile(systemArchitecture, osVersion, PcProfile.Desktop, null);
        var runnable = PackageNames.RunnableArchitectures(systemArchitecture);
        var identity = product?.PackageIdentityName;

        var apps = files.Where(f => !f.IsFramework).ToList();
        if (identity is not null)
        {
            var named = apps.Where(f => string.Equals(f.IdentityName, identity, StringComparison.OrdinalIgnoreCase)).ToList();
            if (named.Count > 0) apps = named;
        }
        if (apps.Count == 0)
            throw new InstallBlockedException("There's no download of this app for this PC right now.") { Because = BlockedBecause.NoDownload };

        var plain = apps.Where(f => !f.IsEncrypted).ToList();
        if (plain.Count == 0)
            throw new InstallBlockedException("This app is DRM-protected; only the Microsoft Store can install it.") { Because = BlockedBecause.CopyProtected };

        var compatible = plain.Where(f => RunsOn(f, runnable)).ToList();
        if (compatible.Count == 0)
            throw new InstallBlockedException($"This app has no version for {DescribeArchitecture(systemArchitecture)} PCs.");

        var supported = compatible.Where(f => f.MinWindowsVersion is null || f.MinWindowsVersion <= osVersion).ToList();
        if (supported.Count == 0)
        {
            var needed = compatible.Min(f => f.MinWindowsVersion)!;
            throw new InstallBlockedException($"This app needs Windows build {needed.Build} or newer. This PC has build {osVersion.Build}, so DanStore didn't download anything.")
            {
                Unmet = new UnmetRequirement(UnmetKind.Windows) { NeededWindows = needed, HaveWindows = osVersion },
            };
        }

        // Drivers and device family, newest version first: the first one that
        // fits is the one to install.
        var applicable = supported.Where(f => Applicability.Check(RequirementsOf(f, product), pc) is null).ToList();
        if (applicable.Count == 0)
        {
            var newest = supported.OrderByDescending(f => f.Version).First();
            var unmet = Applicability.Check(RequirementsOf(newest, product), pc)!;
            throw new InstallBlockedException(unmet.Describe("This app") + " DanStore didn't download anything.") { Unmet = unmet };
        }

        var main = applicable
            .OrderByDescending(f => f.Version)
            .ThenByDescending(f => f.IsBundle)
            .ThenBy(f => ArchitectureRank(f, runnable))
            .First();

        var appArch = EffectiveArchitecture(main, runnable);

        // The catalog names the exact frameworks of each package version.
        // When it describes another version than the one Windows Update
        // offers (the two update separately), its list may be out of date,
        // so everything Windows Update lists as a framework applies as well:
        // an extra framework costs a little disk space, a missing one fails
        // the install.
        var exact = product?.Packages.FirstOrDefault(p =>
            string.Equals(p.FullName, main.PackageFullName, StringComparison.OrdinalIgnoreCase)
            || p.BundledFullNames.Contains(main.PackageFullName, StringComparer.OrdinalIgnoreCase));
        var catalogPackage = exact ?? product?.LatestFor(runnable);
        var offered = files.Where(f => f.IsFramework && f.IdentityName is not null)
            .Select(f => f.IdentityName!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(n => new FrameworkDependency(n, null));
        var required = !allFrameworks && exact is { Dependencies.Count: > 0 }
            ? exact.Dependencies
            : (catalogPackage?.Dependencies ?? [])
                .Concat(offered)
                .DistinctBy(d => d.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();

        var deps = new List<Fe3File>();
        var satisfied = new List<string>();
        foreach (var dependency in required)
        {
            var builds = files.Where(f => f.IsFramework && !f.IsEncrypted
                                          && string.Equals(f.IdentityName, dependency.Name, StringComparison.OrdinalIgnoreCase)
                                          && (f.MinWindowsVersion is null || f.MinWindowsVersion <= osVersion))
                .ToList();
            // Frameworks match the app's architecture; neutral ones fit all.
            var pick = builds.Where(f => f.Architecture == appArch || f.Architecture == "neutral")
                .OrderByDescending(f => f.Version)
                .FirstOrDefault();
            var arch = pick?.Architecture ?? appArch;

            // Installed at the version the app asks for (or, when the catalog
            // doesn't say, at the version on offer) is good enough.
            var have = installedVersion(dependency.Name, arch);
            var floor = dependency.MinVersion ?? pick?.Version;
            if (have is not null && (floor is null || have >= floor))
            {
                satisfied.Add(dependency.Name);
                continue;
            }
            if (pick is null)
            {
                // Windows Update didn't list it: it ships with Windows or comes
                // through another channel; Windows says so if it's missing.
                continue;
            }
            deps.Add(pick);
        }

        string? sha256 = null;
        if (catalogPackage is not null
            && string.Equals(catalogPackage.FullName, main.PackageFullName, StringComparison.OrdinalIgnoreCase)
            && string.Equals(catalogPackage.HashAlgorithm, "SHA256", StringComparison.OrdinalIgnoreCase))
        {
            sha256 = PackageNames.DigestToHex(catalogPackage.Hash);
        }

        return new InstallPlan(main, deps, satisfied, appArch, sha256);
    }

    /// <summary>
    /// A file's requirements: Windows Update's own blob, or, when that names
    /// no drivers, the catalog's description of the same package.
    /// </summary>
    private static PackageRequirements RequirementsOf(Fe3File file, CatalogProduct? product)
    {
        if (file.Requirements.Drivers.Count > 0 || product is null) return file.Requirements;
        var same = product.Packages.FirstOrDefault(p => string.Equals(p.FullName, file.PackageFullName, StringComparison.OrdinalIgnoreCase));
        return same is { Requirements.Drivers.Count: > 0 } ? file.Requirements with { Drivers = same.Requirements.Drivers } : file.Requirements;
    }

    private static bool RunsOn(Fe3File file, IReadOnlyList<string> runnable)
    {
        if (file.IsBundle) return file.BundledArchitectures.Count == 0 || file.BundledArchitectures.Any(runnable.Contains);
        var arch = file.Architecture;
        return arch == "neutral" || runnable.Contains(arch);
    }

    private static int ArchitectureRank(Fe3File file, IReadOnlyList<string> runnable)
    {
        var arch = EffectiveArchitecture(file, runnable);
        var index = runnable.ToList().IndexOf(arch);
        return index < 0 ? runnable.Count : index;
    }

    /// <summary>The architecture that ends up running: Windows takes the best one a bundle has.</summary>
    public static string EffectiveArchitecture(Fe3File file, IReadOnlyList<string> runnable)
    {
        if (file.IsBundle)
        {
            foreach (var arch in runnable)
            {
                if (file.BundledArchitectures.Contains(arch)) return arch;
            }
            return runnable[0];
        }
        return file.Architecture == "neutral" ? runnable[0] : file.Architecture;
    }

    public static string DescribeArchitecture(string arch) => arch.ToLowerInvariant() switch
    {
        "arm64" => "Arm64",
        "x86" => "32-bit",
        "arm" => "Arm",
        _ => "64-bit (x64)",
    };
}
