using System.Globalization;

namespace DanStore.Core.Packages;

/// <summary>What Windows looks at when it picks packages out of a bundle.</summary>
/// <param name="Architecture">The processor: "x64", "arm64" or "x86".</param>
/// <param name="Scales">Display scales in percent (one per monitor); empty when unknown.</param>
/// <param name="Languages">The user's Windows display languages (BCP-47), most preferred first.</param>
/// <param name="OsVersion">Windows' version, for the packages' minimum versions; null to skip that check.</param>
public sealed record DeviceProfile(string Architecture, IReadOnlyList<int> Scales, IReadOnlyList<string> Languages, Version? OsVersion = null)
{
    /// <summary>What .NET knows on its own: the UI language, no display scales.</summary>
    public static DeviceProfile Basic(string architecture, Version? osVersion) =>
        new(architecture, [], [CultureInfo.CurrentUICulture.Name], osVersion);
}

/// <summary>The packages of a bundle this PC needs, as Windows would choose them.</summary>
public sealed record PackageSelection(BundlePackage Application, IReadOnlyList<BundlePackage> Resources)
{
    public IEnumerable<BundlePackage> All => Resources.Prepend(Application);
    public long Size => All.Sum(p => p.Size);
}

/// <summary>
/// Picks, from a bundle's signed manifest, the packages Windows itself would
/// install on this PC: the application package for its processor, plus the
/// resource packages for its display scales and its languages. Stubs are
/// never taken. Whenever the choice isn't clear-cut (DirectX levels, an Arm
/// PC without an Arm64 build, two candidates for one slot), the answer is
/// null and the whole bundle is downloaded, so Windows chooses.
/// </summary>
public static class PackageApplicability
{
    public static PackageSelection? Select(BundleManifest manifest, DeviceProfile device)
    {
        var packages = manifest.Packages.Where(p => !p.IsStub).ToList();
        var application = PickApplication(packages.Where(p => p.IsApplication).Where(p => FitsDevice(p, device.OsVersion)).ToList(), device.Architecture);
        if (application is null) return null;

        var resources = packages.Where(p => p.IsResource).ToList();
        // Qualifiers DanStore doesn't choose by: let Windows choose.
        if (resources.Any(r => r.OtherQualifiers.Count > 0 || r.Languages.Count == 0 && r.Scales.Count == 0)) return null;
        if (packages.Any(p => !p.IsApplication && !p.IsResource)) return null;

        var wantedScales = WantedScales(device.Scales, resources.SelectMany(r => r.Scales).Concat(application.Scales).Distinct().ToList());
        var languages = device.Languages.Where(l => !string.IsNullOrWhiteSpace(l)).Select(l => l.Trim().ToLowerInvariant()).Distinct().ToList();

        var chosen = resources.Where(r =>
                (r.Languages.Count == 0 || r.Languages.Any(l => languages.Any(u => LanguageMatches(u, l))))
                && (r.Scales.Count == 0 || r.Scales.Any(wantedScales.Contains)))
            .OrderBy(r => r.Offset)
            .ToList();

        // The default language lives in the application package; with no
        // language at all there to fall back on and none of the user's
        // matching, it's unclear what Windows would add.
        var anyLanguage = application.Languages.Count > 0
                          || chosen.Any(r => r.Languages.Count > 0)
                          || resources.All(r => r.Languages.Count == 0);
        return anyLanguage ? new PackageSelection(application, chosen) : null;
    }

    /// <summary>
    /// x64 PCs take an x64 package, else an x86 one, else a neutral one; x86
    /// PCs x86 or neutral. Arm64 PCs only when there is an Arm64 package (or
    /// only a neutral one): which emulated build Windows would pick otherwise
    /// depends on the Windows version.
    /// </summary>
    private static BundlePackage? PickApplication(List<BundlePackage> applications, string architecture)
    {
        string[] order = architecture.ToLowerInvariant() switch
        {
            "x64" => ["x64", "x86", "neutral"],
            "x86" => ["x86", "neutral"],
            "arm64" => applications.Any(a => a.Architecture is not ("arm64" or "neutral")) ? ["arm64"] : ["arm64", "neutral"],
            _ => [],
        };
        foreach (var arch in order)
        {
            var matches = applications.Where(a => a.Architecture == arch).ToList();
            if (matches.Count == 1) return matches[0];
            if (matches.Count > 1) return null;
        }
        return null;
    }

    /// <summary>Desktop Windows runs Windows.Universal and Windows.Desktop packages, from their minimum version.</summary>
    private static bool FitsDevice(BundlePackage package, Version? os)
    {
        if (package.DeviceFamilies.Count == 0) return true;
        return package.DeviceFamilies.Any(f =>
            (string.Equals(f.Name, "Windows.Universal", StringComparison.OrdinalIgnoreCase) || string.Equals(f.Name, "Windows.Desktop", StringComparison.OrdinalIgnoreCase))
            && (os is null || f.MinVersion is null || f.MinVersion <= os));
    }

    /// <summary>
    /// For each display: its own scale when the bundle has it, and the next
    /// larger one (what Windows installs: 125% gets scale-125 and scale-150);
    /// without an exact match, the nearest on both sides. Unknown displays get
    /// every scale.
    /// </summary>
    internal static HashSet<int> WantedScales(IReadOnlyList<int> displays, IReadOnlyList<int> available)
    {
        if (displays.Count == 0) return available.ToHashSet();
        var wanted = new HashSet<int>();
        foreach (var scale in displays)
        {
            if (available.Contains(scale)) wanted.Add(scale);
            var larger = available.Where(a => a > scale).DefaultIfEmpty(0).Min();
            if (larger > 0) wanted.Add(larger);
            if (!available.Contains(scale) && available.Where(a => a < scale).DefaultIfEmpty(0).Max() is > 0 and var smaller) wanted.Add(smaller);
        }
        return wanted;
    }

    /// <summary>
    /// Generous on purpose: a missing language pack shows the app in the
    /// wrong language, an extra one costs a few kilobytes. Same language
    /// (en-US takes en, en-GB…), unless both name different scripts
    /// (zh-Hans and zh-Hant, sr-Latn and sr-Cyrl).
    /// </summary>
    internal static bool LanguageMatches(string user, string package)
    {
        var u = user.ToLowerInvariant().Split('-');
        var p = package.ToLowerInvariant().Split('-');
        if (u[0] != p[0]) return false;
        var us = Script(u);
        var ps = Script(p);
        return us is null || ps is null || us == ps;
    }

    private static string? Script(string[] parts)
    {
        var script = parts.Skip(1).FirstOrDefault(s => s.Length == 4 && s.All(char.IsAsciiLetter));
        if (script is not null) return script;
        // Chinese regions imply their script.
        if (parts[0] == "zh" && parts.Length > 1)
            return parts[1] switch { "cn" or "sg" => "hans", "tw" or "hk" or "mo" => "hant", _ => null };
        return null;
    }
}
