using System.Text.Json;
using DanStore.Core.Sources.Process;

namespace DanStore.Core.Sources.Managers.Pip;

/// <summary>
/// Reads pip's "list --format=json" and "list --outdated --format=json", and
/// the PyPI project JSON ("https://pypi.org/pypi/&lt;name&gt;/json") that search
/// and details come from.
/// </summary>
public static class PipOutput
{
    /// <summary>"pip list --format=json": [{"name", "version"}].</summary>
    public static IReadOnlyList<PackageInfo> Installed(string output, Func<string, PackageRef> reference) =>
        Entries(output).Select(e => (Name: Text(e, "name"), Version: Text(e, "version")))
            .Where(e => e.Name is not null && e.Version is not null && SafeText.IsPackageId(e.Name))
            .Select(e => new PackageInfo { Ref = reference(e.Name!), Name = e.Name!, Version = e.Version })
            .ToList();

    /// <summary>"pip list --outdated --format=json": [{"name", "version", "latest_version"}].</summary>
    public static IReadOnlyList<PackageUpdate> Updates(string output, Func<string, PackageRef> reference) =>
        Entries(output).Select(e => (Name: Text(e, "name"), Current: Text(e, "version"), Latest: Text(e, "latest_version")))
            .Where(e => e.Name is not null && e.Current is not null && e.Latest is not null && SafeText.IsPackageId(e.Name) && PackageVersion.IsNewer(e.Latest, e.Current))
            .Select(e => new PackageUpdate(new PackageInfo { Ref = reference(e.Name!), Name = e.Name!, Version = e.Latest }, e.Current!, e.Latest!))
            .ToList();

    /// <summary>The objects of the array pip printed; pip may print a warning line before the JSON.</summary>
    private static List<JsonElement> Entries(string output)
    {
        var start = output.IndexOf('[');
        if (start < 0) return [];
        try
        {
            using var document = JsonDocument.Parse(output[start..]);
            return document.RootElement.ValueKind == JsonValueKind.Array ? document.RootElement.EnumerateArray().Select(e => e.Clone()).ToList() : [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    /// <summary>A PyPI project as a list row.</summary>
    public static PackageInfo? Project(JsonElement root, Func<string, PackageRef> reference)
    {
        if (!root.TryGetProperty("info", out var info) || Text(info, "name") is not { } name || !SafeText.IsPackageId(name)) return null;
        return new PackageInfo
        {
            Ref = reference(name),
            Name = name,
            Version = Text(info, "version"),
            Summary = Text(info, "summary"),
            Publisher = Text(info, "author") ?? Text(info, "maintainer"),
            Homepage = Link(info, "Homepage", "Home") ?? Text(info, "home_page") ?? Text(info, "package_url"),
        };
    }

    /// <summary>A PyPI project as a page.</summary>
    public static PackageDetails? Details(JsonElement root, Func<string, PackageRef> reference)
    {
        if (Project(root, reference) is not { } package) return null;
        var info = root.GetProperty("info");
        return new PackageDetails
        {
            Package = package,
            Description = package.Summary,
            License = License(info),
            ReleaseNotesUrl = Link(info, "Changelog", "Change Log", "Changes", "Release notes", "Release Notes", "History", "What's New"),
            Tags = Keywords(info),
            Size = FileSize(root),
            DownloadsFrom = "the Python Package Index",
        };
    }

    /// <summary>
    /// The licence in a few words. Many projects paste the whole licence text
    /// into the field, so a long one gives way to the trove classifier
    /// ("License :: OSI Approved :: MIT License").
    /// </summary>
    private static string? License(JsonElement info)
    {
        if (Text(info, "license_expression") is { } expression) return expression;
        if (Text(info, "license") is { Length: <= 60 } text && !text.Contains('\n')) return text;
        if (!info.TryGetProperty("classifiers", out var classifiers) || classifiers.ValueKind != JsonValueKind.Array) return null;
        return classifiers.EnumerateArray()
            .Select(c => c.GetString() ?? "")
            .Where(c => c.StartsWith("License :: ", StringComparison.Ordinal))
            .Select(c => c[(c.LastIndexOf(" :: ", StringComparison.Ordinal) + 4)..])
            .FirstOrDefault();
    }

    private static IReadOnlyList<string> Keywords(JsonElement info) =>
        Text(info, "keywords")?.Split([',', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) ?? [];

    /// <summary>The size of the first file of the newest release, preferring a wheel (what pip downloads).</summary>
    private static long? FileSize(JsonElement root)
    {
        if (!root.TryGetProperty("urls", out var urls) || urls.ValueKind != JsonValueKind.Array) return null;
        var files = urls.EnumerateArray().Where(f => f.TryGetProperty("size", out var s) && s.ValueKind == JsonValueKind.Number).ToList();
        var chosen = files.FirstOrDefault(f => Text(f, "packagetype") == "bdist_wheel");
        if (chosen.ValueKind != JsonValueKind.Object && files.Count > 0) chosen = files[0];
        return chosen.ValueKind == JsonValueKind.Object ? chosen.GetProperty("size").GetInt64() : null;
    }

    /// <summary>One of the project's named links ("Homepage", "Changelog"), by any of these names.</summary>
    private static string? Link(JsonElement info, params string[] names)
    {
        if (!info.TryGetProperty("project_urls", out var urls) || urls.ValueKind != JsonValueKind.Object) return null;
        foreach (var name in names)
        {
            if (Text(urls, name) is { } url) return url;
        }
        return null;
    }

    private static string? Text(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && value.GetString()?.Trim() is { Length: > 0 } text
            ? text
            : null;
}
