using System.Globalization;
using System.Text.Json;
using DanStore.Core.Platform;

namespace DanStore.Core.Store;

/// <summary>A driver a package can use, from its manifest's DriverDependency.</summary>
public sealed record DriverConstraint(string Name, Version? MinVersion, DateTime? MinDate = null);

/// <summary>
/// What a package needs from the PC besides frameworks: the same facts
/// Windows checks before it installs the package.
/// </summary>
public sealed record PackageRequirements
{
    public static PackageRequirements None { get; } = new();

    /// <summary>Every group must be met; within a group, any one driver will do.</summary>
    public IReadOnlyList<IReadOnlyList<DriverConstraint>> Drivers { get; init; } = [];

    /// <summary>The lowest Windows version it runs on, for the device families PCs run.</summary>
    public Version? MinWindowsVersion { get; init; }

    /// <summary>"Windows.Universal", "Windows.Desktop", "Windows.Xbox"; "target N" for codes DanStore doesn't know.</summary>
    public IReadOnlyList<string> DeviceFamilies { get; init; } = [];

    public IEnumerable<string> DriverNames => Drivers.SelectMany(g => g).Select(c => c.Name).Distinct(StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// The parts DanStore uses of a package's applicability blob: JSON that
/// Microsoft publishes with every package, both in the DisplayCatalog
/// (PlatformDependencyXmlBlob) and in Windows Update (ApplicabilityBlob).
/// Its keys are flat dotted names, for example
/// <c>"content.driverDependencies": [[{"driverConstraint.minVersion": "32.2620.0.0", "driverConstraint.name": "Advanced_Micro_Devices,_Inc.-UWPPair.inf"}]]</c>
/// (outer array: all of; inner arrays: any of) and
/// <c>"content.targetPlatforms": [{"platform.minVersion": 2814750927159296, "platform.target": 3}]</c>.
/// </summary>
public sealed record ApplicabilityBlob(IReadOnlyList<string> BundledPackages, PackageRequirements Requirements)
{
    public static ApplicabilityBlob Empty { get; } = new([], PackageRequirements.None);

    public static ApplicabilityBlob Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return Empty;
        try
        {
            using var doc = JsonDocument.Parse(json);
            return Read(doc.RootElement);
        }
        catch (JsonException)
        {
            // A malformed blob only costs these optional details.
            return Empty;
        }
    }

    internal static ApplicabilityBlob Read(JsonElement root)
    {
        var drivers = new List<IReadOnlyList<DriverConstraint>>();
        foreach (var group in root.Items("content.driverDependencies"))
        {
            var options = new List<DriverConstraint>();
            var items = group.ValueKind == JsonValueKind.Array ? group.EnumerateArray().ToList() : [group];
            foreach (var item in items)
            {
                if (item.Str("driverConstraint.name") is not { } name) continue;
                options.Add(new DriverConstraint(name, ReadVersion(item, "driverConstraint.minVersion"), ReadDate(item.Str("driverConstraint.minDate"))));
            }
            if (options.Count > 0) drivers.Add(options);
        }

        var families = new List<string>();
        ulong lowestForPcs = 0, lowestOverall = 0;
        foreach (var platform in root.Items("content.targetPlatforms"))
        {
            var family = FamilyName(platform.Long("platform.target"));
            if (family is not null && !families.Contains(family)) families.Add(family);
            if (platform.ULong("platform.minVersion") is not { } min || min == 0) continue;
            if (lowestOverall == 0 || min < lowestOverall) lowestOverall = min;
            if (family is "Windows.Universal" or PcProfile.Desktop && (lowestForPcs == 0 || min < lowestForPcs)) lowestForPcs = min;
        }

        return new ApplicabilityBlob(root.Strings("content.bundledPackages"), new PackageRequirements
        {
            Drivers = drivers,
            MinWindowsVersion = PackageNames.DecodeVersion(lowestForPcs != 0 ? lowestForPcs : lowestOverall),
            DeviceFamilies = families,
        });
    }

    private static Version? ReadVersion(JsonElement item, string name)
    {
        if (item.Str(name) is { } text) return Version.TryParse(text, out var v) ? v : null;
        return item.ULong(name) is { } packed ? PackageNames.DecodeVersion(packed) : null;
    }

    private static DateTime? ReadDate(string? text) =>
        DateTime.TryParseExact(text, ["yyyy-MM-dd", "yyyy-M-d"], CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var d) ? d : null;

    /// <summary>The blob's numeric device family; only the ones seen in real data are named.</summary>
    internal static string? FamilyName(long? target) => target switch
    {
        null => null,
        0 => "Windows.Universal",
        3 => PcProfile.Desktop,
        5 => "Windows.Xbox",
        _ => "target " + target.Value.ToString(CultureInfo.InvariantCulture),
    };
}

public enum UnmetKind { Driver, Windows, DeviceFamily }

/// <summary>Why a package won't install on this PC, in words for people.</summary>
public sealed record UnmetRequirement(UnmetKind Kind)
{
    /// <summary>The driver it needs (the one closest to what this PC has, when it accepts several).</summary>
    public DriverConstraint? Driver { get; init; }
    /// <summary>What this PC has under that driver's name, if anything.</summary>
    public InstalledDriver? Installed { get; init; }
    public Version? NeededWindows { get; init; }
    public Version? HaveWindows { get; init; }
    public IReadOnlyList<string> DeviceFamilies { get; init; } = [];

    /// <summary>"a newer AMD graphics driver (you have 32.2520, it needs 32.2620)": what follows "needs".</summary>
    public string Need => Kind switch
    {
        UnmetKind.Driver when Driver is { } d && Installed is { } have && d.MinVersion is { } need && have.Version < need =>
            $"a newer {DriverNames.Describe(d.Name)} (you have {DriverNames.Short(have.Version)}, it needs {DriverNames.Short(need)})",
        UnmetKind.Driver when Driver is { MinDate: { } date } d && Installed is { Date: { } haveDate } =>
            $"a newer {DriverNames.Describe(d.Name)} (yours is from {DriverNames.Day(haveDate)}, it needs one from {DriverNames.Day(date)} or later)",
        UnmetKind.Driver when Driver is { } d =>
            $"the {DriverNames.Describe(d.Name)}{(d.MinVersion is { } v ? $" (version {DriverNames.Short(v)} or newer)" : "")}, which isn't installed on this PC",
        UnmetKind.Windows when NeededWindows is { } need =>
            $"Windows build {need.Build} or newer (this PC has build {HaveWindows?.Build.ToString(CultureInfo.InvariantCulture) ?? "?"})",
        UnmetKind.DeviceFamily => $"a different kind of device (it's made for {string.Join(" or ", DeviceFamilies.Select(DriverNames.Family))})",
        _ => "something this PC doesn't have",
    };

    /// <summary>"a newer AMD graphics driver": <see cref="Need"/> without the versions, for a headline.</summary>
    public string ShortNeed => Kind switch
    {
        UnmetKind.Driver when Driver is { } d && Installed is { } have && (d.MinVersion is { } need && have.Version < need || d.MinDate is not null && have.Date is not null) =>
            $"a newer {DriverNames.Describe(d.Name)}",
        UnmetKind.Driver when Driver is { } d => $"the {DriverNames.Describe(d.Name)}",
        UnmetKind.Windows when NeededWindows is { } need => $"Windows build {need.Build} or newer",
        UnmetKind.DeviceFamily => "a different kind of device",
        _ => "something this PC doesn't have",
    };

    /// <summary>"You have 32.2520, and it needs 32.2620.": the versions behind <see cref="ShortNeed"/>, or "".</summary>
    public string Because => Kind switch
    {
        UnmetKind.Driver when Driver is { } d && Installed is { } have && d.MinVersion is { } need && have.Version < need =>
            $"You have {DriverNames.Short(have.Version)}, and it needs {DriverNames.Short(need)}.",
        UnmetKind.Driver when Driver is { MinDate: { } date } && Installed is { Date: { } haveDate } =>
            $"Yours is from {DriverNames.Day(haveDate)}, and it needs one from {DriverNames.Day(date)} or later.",
        UnmetKind.Driver when Driver is { } d =>
            d.MinVersion is { } v ? $"Version {DriverNames.Short(v)} or newer isn't installed on this PC." : "It isn't installed on this PC.",
        UnmetKind.Windows => $"This PC has build {HaveWindows?.Build.ToString(CultureInfo.InvariantCulture) ?? "?"}.",
        UnmetKind.DeviceFamily => $"It's made for {string.Join(" or ", DeviceFamilies.Select(DriverNames.Family))}.",
        _ => "",
    };

    /// <summary>What to do about it, or "" when there's nothing to do.</summary>
    public string Advice => Kind switch
    {
        UnmetKind.Driver when Driver is { } d && Installed is not null => $"Update your {DriverNames.Vendor(d.Name)} driver first.",
        UnmetKind.Driver when Driver is { } d => $"If this PC has {DriverNames.Vendor(d.Name)} hardware, install {DriverNames.Vendor(d.Name)}'s latest driver first.",
        UnmetKind.Windows => "Update Windows first.",
        _ => "",
    };

    /// <summary>"{subject} needs {ShortNeed}. {Because} {Advice}": the headline first, the versions after it.</summary>
    public string Describe(string subject) => string.Join(" ", new[] { $"{subject} needs {ShortNeed}.", Because, Advice }.Where(s => s.Length > 0));
}

/// <summary>Decides whether a package's requirements are met on this PC.</summary>
public static class Applicability
{
    /// <summary>Null when nothing stops the package installing here, or when DanStore can't tell (Windows still checks).</summary>
    public static UnmetRequirement? Check(PackageRequirements requirements, PcProfile pc)
    {
        if (requirements.DeviceFamilies.Count > 0
            && requirements.DeviceFamilies.All(f => !f.StartsWith("target ", StringComparison.Ordinal))
            && !requirements.DeviceFamilies.Any(f => RunsOn(f, pc.DeviceFamily)))
        {
            return new UnmetRequirement(UnmetKind.DeviceFamily) { DeviceFamilies = requirements.DeviceFamilies };
        }

        if (requirements.MinWindowsVersion is { } min && Comparable(min) > Comparable(pc.OsVersion))
            return new UnmetRequirement(UnmetKind.Windows) { NeededWindows = min, HaveWindows = pc.OsVersion };

        if (pc.Drivers is null) return null;
        foreach (var group in requirements.Drivers)
        {
            if (group.Any(c => Satisfied(c, pc))) continue;
            // Name the alternative this PC is closest to: one it has, if any.
            var closest = group.FirstOrDefault(c => pc.Driver(c.Name) is not null) ?? group[0];
            return new UnmetRequirement(UnmetKind.Driver) { Driver = closest, Installed = pc.Driver(closest.Name) };
        }
        return null;
    }

    public static bool Satisfied(DriverConstraint constraint, PcProfile pc)
    {
        if (pc.Driver(constraint.Name) is not { } have) return false;
        if (constraint.MinVersion is { } min && have.Version < min) return false;
        // A driver whose date Windows didn't record isn't held against it.
        return constraint.MinDate is not { } date || have.Date is not { } haveDate || haveDate.Date >= date.Date;
    }

    /// <summary>PCs run Universal and Desktop packages.</summary>
    public static bool RunsOn(string packageFamily, string deviceFamily) =>
        packageFamily.Equals("Windows.Universal", StringComparison.OrdinalIgnoreCase)
        || packageFamily.Equals(deviceFamily, StringComparison.OrdinalIgnoreCase);

    // Revision numbers (the monthly patch level) never decide applicability.
    private static Version Comparable(Version v) => new(v.Major, Math.Max(0, v.Minor), Math.Max(0, v.Build));

    /// <summary>
    /// The newest package of a product this PC can install, and the newest
    /// one it can't (when that one is newer).
    /// </summary>
    public static (CatalogPackage? Best, CatalogPackage? NewerBlocked, UnmetRequirement? Why) Pick(CatalogProduct product, IReadOnlyList<string> runnable, PcProfile pc)
    {
        var ordered = product.Packages.Where(p => p.VersionFor(runnable) is not null)
            .OrderByDescending(p => p.VersionFor(runnable))
            .ThenByDescending(p => p.Rank)
            .ToList();
        CatalogPackage? blocked = null;
        UnmetRequirement? why = null;
        foreach (var package in ordered)
        {
            var unmet = Check(package.Requirements, pc);
            if (unmet is null) return (package, blocked, why);
            if (blocked is null)
            {
                blocked = package;
                why = unmet;
            }
        }
        return (null, blocked, why);
    }

    /// <summary>
    /// A calm note for an app's page when its newest version won't install on
    /// this PC, or null when it will (or when the blocked version isn't newer
    /// than what's installed).
    /// </summary>
    public static string? Note(CatalogProduct product, PcProfile pc, Version? installed)
    {
        var runnable = PackageNames.RunnableArchitectures(pc.Architecture);
        var (best, blocked, why) = Pick(product, runnable, pc);
        return Note(best?.VersionFor(runnable), blocked?.VersionFor(runnable), why, installed);
    }

    public static string? Note(Version? best, Version? blocked, UnmetRequirement? why, Version? installed)
    {
        if (blocked is null || why is null || (installed is not null && blocked <= installed)) return null;
        if (installed is not null && (best is null || installed >= best))
            return why.Describe($"Version {blocked}");
        if (best is not null)
            return string.Join(" ", new[] { $"Version {blocked} needs {why.ShortNeed}.", why.Because,
                $"DanStore {(installed is null ? "installs" : "updates to")} {best}, the newest this PC can run." }.Where(s => s.Length > 0));
        return why.Describe("This app");
    }

    /// <summary>
    /// Windows refused a package with "a prerequisite isn't met": when the
    /// package depends on a driver (or a Windows version) this PC lacks, an
    /// exception that names it; otherwise null (the usual remedies apply).
    /// </summary>
    public static InstallFailedException? ExplainFailure(InstallFailedException ex, PackageRequirements requirements, PcProfile pc, string subject)
    {
        var prerequisite = ex.Code is PrerequisiteFailed or DependencyFailed;
        if (!prerequisite && !ex.NotForThisPc) return null;
        if (Check(requirements, pc) is { } unmet)
            return new InstallFailedException(unmet.Describe(subject), ex.Code, ex) { NotForThisPc = true };
        // DanStore couldn't read the drivers, but the package needs one and
        // Windows says something is missing: that's almost certainly it.
        if (ex.Code == PrerequisiteFailed && pc.Drivers is null && requirements.Drivers.Count > 0)
        {
            var d = requirements.Drivers[0][0];
            var version = d.MinVersion is { } v ? $" {DriverNames.Short(v)} or newer" : "";
            return new InstallFailedException(
                $"{subject} needs a driver this PC doesn't have. Windows says it needs the {DriverNames.Describe(d.Name)}{version}. Update your {DriverNames.Vendor(d.Name)} driver first.",
                ex.Code, ex) { NotForThisPc = true };
        }
        return null;
    }

    private const int PrerequisiteFailed = unchecked((int)0x80073CFD);
    private const int DependencyFailed = unchecked((int)0x80073CF3);
}

/// <summary>Plain names for the drivers packages depend on.</summary>
public static class DriverNames
{
    /// <summary>The provider part of a constraint name ("Advanced_Micro_Devices,_Inc." → "Advanced Micro Devices, Inc.").</summary>
    public static string Provider(string constraintName)
    {
        var dash = constraintName.LastIndexOf('-');
        return (dash > 0 ? constraintName[..dash] : constraintName).Replace('_', ' ').Trim();
    }

    /// <summary>The INF part of a constraint name ("UWPPair.inf").</summary>
    public static string Inf(string constraintName)
    {
        var dash = constraintName.LastIndexOf('-');
        return dash >= 0 ? constraintName[(dash + 1)..] : constraintName;
    }

    /// <summary>"AMD", "NVIDIA", "Intel", "Realtek", or the provider's own name.</summary>
    public static string Vendor(string constraintName)
    {
        var provider = Provider(constraintName);
        if (provider.Contains("Advanced Micro Devices", StringComparison.OrdinalIgnoreCase) || provider.StartsWith("AMD", StringComparison.OrdinalIgnoreCase)) return "AMD";
        foreach (var known in (string[])["NVIDIA", "Intel", "Realtek", "Qualcomm"])
        {
            if (provider.StartsWith(known, StringComparison.OrdinalIgnoreCase)) return known;
        }
        foreach (var suffix in (string[])[", Inc.", ", Inc", " Inc.", " Inc", " Corporation", " Corp.", " Ltd."])
        {
            if (provider.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) return provider[..^suffix.Length].Trim();
        }
        return provider;
    }

    /// <summary>"AMD graphics driver", "Realtek audio driver", or "Contoso driver".</summary>
    public static string Describe(string constraintName)
    {
        var vendor = Vendor(constraintName);
        var inf = Inf(constraintName);
        var kind = vendor switch
        {
            "AMD" when inf.StartsWith("UWPPair", StringComparison.OrdinalIgnoreCase) => "graphics ",
            "NVIDIA" => "graphics ",
            "Intel" when inf.StartsWith("igd", StringComparison.OrdinalIgnoreCase) || inf.StartsWith("iigd", StringComparison.OrdinalIgnoreCase) => "graphics ",
            "Realtek" when inf.Contains("HSA", StringComparison.OrdinalIgnoreCase) => "audio ",
            _ => "",
        };
        return $"{vendor} {kind}driver";
    }

    /// <summary>32.2620.0.0 → "32.2620"; 11.0.6000.399 stays as it is.</summary>
    public static string Short(Version v) =>
        v.Revision > 0 ? v.ToString(4) : v.Build > 0 ? v.ToString(3) : v.ToString(2);

    public static string Day(DateTime date) => date.ToString("d MMM yyyy", CultureInfo.InvariantCulture);

    public static string Family(string family) => family switch
    {
        "Windows.Xbox" => "Xbox",
        "Windows.Desktop" => "PCs",
        "Windows.Universal" => "any Windows device",
        _ => family.StartsWith("Windows.", StringComparison.Ordinal) ? family["Windows.".Length..] : family,
    };
}
