using System.Text.Json;
using DanStore.Core.Sources.Process;

namespace DanStore.Core.Sources.Managers.Npm;

/// <summary>
/// Reads npm's JSON: "npm search --json", "npm ls -g --json", "npm outdated -g --json"
/// and "npm view --json". JSON is used everywhere because npm's tables change
/// between versions and its JSON doesn't. Anything that isn't the JSON expected
/// reads as "nothing", never as a crash.
/// </summary>
public static class NpmOutput
{
    /// <summary>"npm search --json": an array of packages, newest-first by relevance.</summary>
    public static IReadOnlyList<PackageInfo> Search(string output, Func<string, PackageRef> reference)
    {
        using var document = Open(output);
        if (document is not { RootElement.ValueKind: JsonValueKind.Array } root) return [];
        var found = new List<PackageInfo>();
        foreach (var item in root.RootElement.EnumerateArray())
        {
            if (Text(item, "name") is not { } id || !SafeText.IsPackageId(id)) continue;
            var links = item.TryGetProperty("links", out var l) && l.ValueKind == JsonValueKind.Object ? l : default;
            found.Add(new PackageInfo
            {
                Ref = reference(id),
                Name = id,
                Version = Text(item, "version"),
                Summary = Text(item, "description"),
                Publisher = item.TryGetProperty("publisher", out var p) ? Text(p, "username") : null,
                Homepage = links.ValueKind == JsonValueKind.Object ? Text(links, "homepage") ?? Text(links, "npm") : null,
            });
        }
        return found;
    }

    /// <summary>"npm ls -g --json --depth=0": a "dependencies" object, one entry per global package.</summary>
    public static IReadOnlyList<PackageInfo> Installed(string output, Func<string, PackageRef> reference)
    {
        using var document = Open(output);
        if (document is null || !document.RootElement.TryGetProperty("dependencies", out var dependencies) || dependencies.ValueKind != JsonValueKind.Object) return [];
        var found = new List<PackageInfo>();
        foreach (var entry in dependencies.EnumerateObject())
        {
            // A package npm lists as missing or broken has no version and can't be acted on.
            if (!SafeText.IsPackageId(entry.Name) || Text(entry.Value, "version") is not { } version) continue;
            found.Add(new PackageInfo { Ref = reference(entry.Name), Name = entry.Name, Version = version });
        }
        return found;
    }

    /// <summary>"npm outdated -g --json": {"name": {"current", "wanted", "latest"}} (npm exits 1 when there are any).</summary>
    public static IReadOnlyList<PackageUpdate> Updates(string output, Func<string, PackageRef> reference)
    {
        using var document = Open(output);
        if (document is not { RootElement.ValueKind: JsonValueKind.Object } root) return [];
        var found = new List<PackageUpdate>();
        foreach (var entry in root.RootElement.EnumerateObject())
        {
            if (!SafeText.IsPackageId(entry.Name) || entry.Value.ValueKind != JsonValueKind.Object) continue;
            if (Text(entry.Value, "current") is not { } current || Text(entry.Value, "latest") is not { } latest) continue;
            if (!PackageVersion.IsNewer(latest, current)) continue;
            found.Add(new PackageUpdate(new PackageInfo { Ref = reference(entry.Name), Name = entry.Name, Version = latest }, current, latest));
        }
        return found;
    }

    /// <summary>The fields asked of "npm view" (npm answers a flat object with exactly these keys).</summary>
    public static readonly string[] ViewFields = ["name", "version", "description", "license", "homepage", "keywords", "author.name", "repository.url"];

    public static PackageDetails? Details(string output, Func<string, PackageRef> reference)
    {
        using var document = Open(output);
        if (document is not { RootElement.ValueKind: JsonValueKind.Object } root) return null;
        var view = root.RootElement;
        if (Text(view, "name") is not { } id) return null;
        var package = new PackageInfo
        {
            Ref = reference(id),
            Name = id,
            Version = Text(view, "version"),
            Publisher = Text(view, "author.name") ?? Text(view, "author"),
            Summary = Text(view, "description"),
            Homepage = Text(view, "homepage"),
        };
        return new PackageDetails
        {
            Package = package,
            Description = package.Summary,
            License = Text(view, "license"),
            Tags = view.TryGetProperty("keywords", out var k) && k.ValueKind == JsonValueKind.Array
                ? k.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString()!).ToList()
                : [],
            DownloadsFrom = "the npm registry",
        };
    }

    /// <summary>The JSON part of the output: npm sometimes prints a notice line before it.</summary>
    private static JsonDocument? Open(string output)
    {
        var start = output.IndexOfAny(['{', '[']);
        if (start < 0) return null;
        try
        {
            return JsonDocument.Parse(output[start..]);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? Text(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 } text
            ? text
            : null;
}
