using System.Globalization;
using System.Text.RegularExpressions;

namespace DanStore.Core.Store;

public enum RequirementState
{
    Met,
    NotMet,
    NotChecked,
}

/// <summary>A line of the requirements, and whether this PC meets it.</summary>
/// <param name="Need">What it needs, said after "needs" ("16 GB of memory"), when this PC falls short.</param>
public sealed record CheckedRequirement(RequirementItem Item, RequirementState State, string? Need = null);

/// <summary>The requirements checked against this PC, with a line that sums them up.</summary>
/// <param name="Summary">"This PC meets the requirements", or "This PC may not run it well: needs 8 GB of memory".</param>
/// <param name="NotChecked">"Not checked: processor and graphics processor.", so the summary claims no more than was checked.</param>
/// <param name="Overall">NotMet when it falls short of the minimum, NotChecked when only of the recommended.</param>
public sealed record RequirementsVerdict(
    IReadOnlyList<CheckedRequirement> Minimum,
    IReadOnlyList<CheckedRequirement> Recommended,
    string Summary,
    string? NotChecked,
    RequirementState Overall);

/// <summary>What this PC has, to check requirements against.</summary>
public sealed record PcFacts(string Architecture, Version OsVersion, long? Memory);

/// <summary>
/// Checks a product's listed requirements against this PC. What DanStore can
/// read here (Windows build, processor type, memory) it checks itself, as the
/// Store doesn't know this PC; for anything else it goes by the Store's own
/// pass or fail when the listing has one, and otherwise says "not checked".
/// </summary>
public static partial class RequirementsCheck
{
    [GeneratedRegex(@"\b(\d{5})(?:\.\d+)?\b")]
    private static partial Regex WindowsBuild();

    // m04, m08, m16, mA0: memory. Not mse (mouse), mrc (headset) or mct (motion controller).
    [GeneratedRegex("^m[0-9A-Fa-f]{2}$")]
    private static partial Regex MemoryCode();

    [GeneratedRegex(@"(\d+(?:\.\d+)?)\s*(GB|MB|TB)", RegexOptions.IgnoreCase)]
    private static partial Regex Amount();

    public static RequirementsVerdict Check(SystemRequirements requirements, PcFacts pc)
    {
        var minimum = requirements.Minimum.Select(i => CheckOne(i, pc)).ToList();
        var recommended = requirements.Recommended.Select(i => CheckOne(i, pc)).ToList();

        static string Needs(IEnumerable<CheckedRequirement> failed) =>
            string.Join(" and ", failed.Select(f => f.Need).OfType<string>().Distinct().Take(2));

        var shortOfMinimum = minimum.Where(r => r.State == RequirementState.NotMet).ToList();
        var shortOfRecommended = recommended.Where(r => r.State == RequirementState.NotMet).ToList();
        var notChecked = minimum.Concat(recommended)
            // "nts" is the publisher's own notes, not something to check.
            .Where(r => r.State == RequirementState.NotChecked && r.Item.Code != "nts")
            .Select(r => Lower(r.Item.Name))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        string summary;
        RequirementState overall;
        if (shortOfMinimum.Count > 0)
        {
            summary = $"This PC may not run it: needs {Needs(shortOfMinimum)}";
            overall = RequirementState.NotMet;
        }
        else if (shortOfRecommended.Count > 0)
        {
            summary = $"This PC may not run it well: needs {Needs(shortOfRecommended)}";
            overall = RequirementState.NotChecked;
        }
        else
        {
            summary = notChecked.Count == 0 ? "This PC meets the requirements" : "This PC meets every requirement DanStore can check";
            overall = RequirementState.Met;
        }
        var note = notChecked.Count == 0 ? null : $"Not checked: {JoinAnd(notChecked)}.";
        return new RequirementsVerdict(minimum, recommended, summary, note, overall);
    }

    private static CheckedRequirement CheckOne(RequirementItem item, PcFacts pc)
    {
        // Windows: "Windows 10 version 19044.0 or higher" names a build.
        if (item.Code == "ops" && WindowsBuild().Match(item.Value) is { Success: true } build)
        {
            var needed = int.Parse(build.Groups[1].Value, CultureInfo.InvariantCulture);
            return pc.OsVersion.Build >= needed
                ? new(item, RequirementState.Met)
                : new(item, RequirementState.NotMet, $"Windows build {needed} or later");
        }

        // Processor type: "x86, x64, Arm64". This PC may run more than its own kind (x86 on x64, x64 on Arm64).
        if (item.Code == "X86")
        {
            var listed = item.Value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .Select(a => a.ToLowerInvariant())
                .Where(a => a is "x86" or "x64" or "arm64" or "arm" or "neutral")
                .ToList();
            if (listed.Count > 0)
            {
                var runnable = PackageNames.RunnableArchitectures(pc.Architecture);
                return listed.Any(a => a == "neutral" || runnable.Contains(a))
                    ? new(item, RequirementState.Met)
                    : new(item, RequirementState.NotMet, $"a {JoinOr(listed.Select(PackagePlanner.DescribeArchitecture).Distinct().ToList())} PC");
            }
        }

        if (MemoryCode().IsMatch(item.Code) && pc.Memory is { } have && Bytes(item.Value) is { } need)
        {
            // A little slack: a "16 GB" PC can report a few megabytes less.
            return have >= need * 0.97
                ? new(item, RequirementState.Met)
                : new(item, RequirementState.NotMet, $"{item.Value} of memory");
        }

        return item.StorePassed switch
        {
            true => new(item, RequirementState.Met),
            false => new(item, RequirementState.NotMet, item.Code == "dvc" ? $"a device it's made for ({item.Value})" : $"{Lower(item.Name)}: {item.Value}"),
            null => new(item, RequirementState.NotChecked),
        };
    }

    private static double? Bytes(string text)
    {
        if (Amount().Match(text) is not { Success: true } m) return null;
        var number = double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
        return m.Groups[2].Value.ToUpperInvariant() switch
        {
            "TB" => number * (1L << 40),
            "GB" => number * (1L << 30),
            _ => number * (1L << 20),
        };
    }

    /// <summary>"Video Memory" → "video memory", but "DirectX" stays as it is.</summary>
    private static string Lower(string name) => string.Join(' ', name.Split(' ').Select(w =>
        w.Length > 1 && w.Skip(1).All(c => !char.IsUpper(c)) ? w.ToLowerInvariant() : w));

    private static string JoinAnd(IReadOnlyList<string> items) => Join(items, "and");

    private static string JoinOr(IReadOnlyList<string> items) => Join(items, "or");

    private static string Join(IReadOnlyList<string> items, string word) => items.Count switch
    {
        0 => "",
        1 => items[0],
        _ => $"{string.Join(", ", items.Take(items.Count - 1))} {word} {items[^1]}",
    };
}
