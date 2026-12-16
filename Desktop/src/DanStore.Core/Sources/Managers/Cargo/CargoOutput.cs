using System.Text.Json;
using DanStore.Core.Sources.Process;

namespace DanStore.Core.Sources.Managers.Cargo;

/// <summary>
/// Reads what Cargo and crates.io say: "cargo install --list", the crates.io
/// API (search and one crate), and the sparse index that lists a crate's versions.
/// </summary>
public static class CargoOutput
{
    /// <summary>A crate that "cargo install --list" found, and where it was built from.</summary>
    public sealed record InstalledCrate(string Name, string Version, string? Source);

    /// <summary>
    /// "cargo install --list" prints "name v1.2.3:" (or "name v1.2.3 (source):"
    /// for crates built from git, a folder, or another registry), then each
    /// program it installed on an indented line.
    /// </summary>
    public static IReadOnlyList<InstalledCrate> InstalledCrates(string output)
    {
        var crates = new List<InstalledCrate>();
        foreach (var raw in output.Replace("\r\n", "\n").Split('\n'))
        {
            if (raw.Length == 0 || char.IsWhiteSpace(raw[0]) || !raw.TrimEnd().EndsWith(':')) continue;
            var line = raw.TrimEnd().TrimEnd(':');
            var space = line.IndexOf(" v", StringComparison.Ordinal);
            if (space <= 0) continue;
            var name = line[..space];
            var rest = line[(space + 2)..];
            var paren = rest.IndexOf(" (", StringComparison.Ordinal);
            var version = paren < 0 ? rest : rest[..paren];
            var source = paren < 0 ? null : rest[(paren + 2)..].TrimEnd(')');
            if (SafeText.IsPackageId(name) && SafeText.IsVersion(version)) crates.Add(new InstalledCrate(name, version, source));
        }
        return crates;
    }

    /// <summary>crates.io's own crates (no source shown), or ones from its registry by name.</summary>
    public static bool IsFromCratesIo(InstalledCrate crate) => crate.Source is null || crate.Source.Contains("crates-io", StringComparison.Ordinal) || crate.Source.Contains("crates.io", StringComparison.Ordinal);

    public static IReadOnlyList<PackageInfo> Installed(string output, Func<string, PackageRef> reference) =>
        InstalledCrates(output)
            .Select(c => new PackageInfo
            {
                Ref = reference(c.Name),
                Name = c.Name,
                Version = c.Version,
                Summary = IsFromCratesIo(c) ? null : $"Built from {c.Source}.",
            })
            .ToList();

    /// <summary>crates.io "/api/v1/crates?q=": {"crates": [{name, max_stable_version, description, …}]}.</summary>
    public static IReadOnlyList<PackageInfo> Search(string json, Func<string, PackageRef> reference)
    {
        using var document = Parse(json);
        if (document is null || !document.RootElement.TryGetProperty("crates", out var crates) || crates.ValueKind != JsonValueKind.Array) return [];
        return crates.EnumerateArray().Select(c => Crate(c, reference)).OfType<PackageInfo>().ToList();
    }

    /// <summary>crates.io "/api/v1/crates/&lt;name&gt;": {crate, versions, keywords, categories}.</summary>
    public static PackageDetails? Details(string json, Func<string, PackageRef> reference)
    {
        using var document = Parse(json);
        if (document is null || !document.RootElement.TryGetProperty("crate", out var crate) || Crate(crate, reference) is not { } package) return null;
        var newest = Text(crate, "max_stable_version") ?? Text(crate, "max_version");
        JsonElement version = default;
        if (document.RootElement.TryGetProperty("versions", out var versions) && versions.ValueKind == JsonValueKind.Array)
        {
            version = versions.EnumerateArray().FirstOrDefault(v => Text(v, "num") == newest);
            if (version.ValueKind != JsonValueKind.Object) version = versions.EnumerateArray().FirstOrDefault();
        }
        return new PackageDetails
        {
            Package = package,
            Description = Text(crate, "description"),
            License = Text(version, "license"),
            Tags = Names(document.RootElement, "keywords", "keyword"),
            Size = version.ValueKind == JsonValueKind.Object && version.TryGetProperty("crate_size", out var size) && size.ValueKind == JsonValueKind.Number ? size.GetInt64() : null,
            DownloadsFrom = "crates.io",
        };
    }

    /// <summary>The newest version that isn't withdrawn or a pre-release, from the sparse index (one JSON object per line).</summary>
    public static string? NewestVersion(string index)
    {
        string? newest = null;
        foreach (var line in index.Replace("\r\n", "\n").Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                using var entry = JsonDocument.Parse(line);
                var root = entry.RootElement;
                if (root.TryGetProperty("yanked", out var yanked) && yanked.ValueKind == JsonValueKind.True) continue;
                if (Text(root, "vers") is not { } version || version.Contains('-')) continue;
                if (newest is null || PackageVersion.Compare(version, newest) > 0) newest = version;
            }
            catch (JsonException)
            {
                // A damaged line is skipped; the rest still tell the newest.
            }
        }
        return newest;
    }

    private static PackageInfo? Crate(JsonElement crate, Func<string, PackageRef> reference)
    {
        if (Text(crate, "name") is not { } name || !SafeText.IsPackageId(name)) return null;
        return new PackageInfo
        {
            Ref = reference(name),
            Name = name,
            Version = Text(crate, "max_stable_version") ?? Text(crate, "max_version") ?? Text(crate, "newest_version"),
            Summary = Text(crate, "description") is { } d ? string.Join(' ', d.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)) : null,
            Homepage = Text(crate, "homepage") ?? Text(crate, "repository") ?? Text(crate, "documentation"),
        };
    }

    private static IReadOnlyList<string> Names(JsonElement root, string array, string field) =>
        root.TryGetProperty(array, out var items) && items.ValueKind == JsonValueKind.Array
            ? items.EnumerateArray().Select(i => Text(i, field)).OfType<string>().ToList()
            : [];

    private static JsonDocument? Parse(string json)
    {
        try
        {
            return JsonDocument.Parse(json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? Text(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && value.GetString()?.Trim() is { Length: > 0 } text
            ? text
            : null;
}
