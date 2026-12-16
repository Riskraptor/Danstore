using System.Text.Json;

namespace DanStore.Core.Sources.Managers.Homebrew;

/// <summary>
/// Reads the JSON Homebrew prints with "--json=v2": one object with a
/// "formulae" list and a "casks" list, for "brew info" and "brew outdated".
/// (JsonDocument, not a serializer, so it stays safe for trimmed builds.)
/// </summary>
public static class HomebrewJson
{
    /// <summary>"brew info --json=v2 --installed": every installed formula and cask.</summary>
    public static IReadOnlyList<PackageInfo> Installed(string json, Func<string, PackageRef> reference)
    {
        using var doc = Open(json);
        if (doc is null) return [];
        var list = new List<PackageInfo>();
        foreach (var f in Items(doc, "formulae")) AddIfNamed(list, Formula(f, reference, installed: true));
        foreach (var c in Items(doc, "casks")) AddIfNamed(list, Cask(c, reference, installed: true));
        return list;
    }

    /// <summary>"brew outdated --json=v2": formulae and casks with a newer version. Pinned formulae are left out (brew won't upgrade them).</summary>
    public static IReadOnlyList<PackageUpdate> Updates(string json, Func<string, PackageRef> reference)
    {
        using var doc = Open(json);
        if (doc is null) return [];
        var list = new List<PackageUpdate>();
        foreach (var kind in new[] { "formulae", "casks" })
        {
            foreach (var item in Items(doc, kind))
            {
                var name = Text(item, "name");
                var current = Text(item, "current_version");
                var installed = FirstVersion(item, "installed_versions");
                if (name is null || current is null || installed is null) continue;
                if (item.TryGetProperty("pinned", out var pinned) && pinned.ValueKind == JsonValueKind.True) continue;
                var id = kind == "casks" ? HomebrewIds.ForCask(name) : name;
                list.Add(new PackageUpdate(new PackageInfo { Ref = reference(id), Name = name, Version = current }, installed, current));
            }
        }
        return list;
    }

    /// <summary>"brew info --json=v2 --formula|--cask name": the one package's page.</summary>
    public static PackageDetails? Details(string json, Func<string, PackageRef> reference)
    {
        using var doc = Open(json);
        if (doc is null) return null;
        var formula = Items(doc, "formulae").FirstOrDefault();
        var cask = Items(doc, "casks").FirstOrDefault();
        var package = formula.ValueKind == JsonValueKind.Object ? Formula(formula, reference, installed: false)
            : cask.ValueKind == JsonValueKind.Object ? Cask(cask, reference, installed: false) : null;
        if (package is null) return null;
        var item = formula.ValueKind == JsonValueKind.Object ? formula : cask;
        return new PackageDetails
        {
            Package = package,
            Description = package.Summary,
            License = Text(item, "license"),
            DownloadsFrom = DownloadHost(item),
            Tags = Tags(item),
        };
    }

    private static PackageInfo? Formula(JsonElement f, Func<string, PackageRef> reference, bool installed)
    {
        // "full_name" carries the tap for third-party formulae ("someone/tap/tool").
        var id = Text(f, "full_name") ?? Text(f, "name");
        if (id is null) return null;
        return new PackageInfo
        {
            Ref = reference(id),
            Name = Text(f, "name") ?? id,
            Version = installed ? InstalledFormulaVersion(f) : LatestFormulaVersion(f),
            Summary = Text(f, "desc"),
            Homepage = Text(f, "homepage"),
        };
    }

    private static PackageInfo? Cask(JsonElement c, Func<string, PackageRef> reference, bool installed)
    {
        var token = Text(c, "full_token") ?? Text(c, "token");
        if (token is null) return null;
        // "name" is a list of the app's names ("Visual Studio Code"); "installed" a version string.
        var title = c.TryGetProperty("name", out var names) && names.ValueKind == JsonValueKind.Array && names.GetArrayLength() > 0 ? names[0].GetString() : null;
        return new PackageInfo
        {
            Ref = reference(HomebrewIds.ForCask(token)),
            Name = title ?? token,
            Version = installed ? Text(c, "installed") ?? Text(c, "version") : Text(c, "version"),
            Summary = Text(c, "desc"),
            Homepage = Text(c, "homepage"),
        };
    }

    /// <summary>The version that is linked and in use; else the last one installed (a formula can have several kegs).</summary>
    private static string? InstalledFormulaVersion(JsonElement f)
    {
        if (Text(f, "linked_keg") is { Length: > 0 } linked) return linked;
        if (!f.TryGetProperty("installed", out var kegs) || kegs.ValueKind != JsonValueKind.Array || kegs.GetArrayLength() == 0) return null;
        return Text(kegs[kegs.GetArrayLength() - 1], "version");
    }

    /// <summary>"1.25.0", or "1.25.0_1" when the formula has been rebuilt (its revision).</summary>
    private static string? LatestFormulaVersion(JsonElement f)
    {
        if (!f.TryGetProperty("versions", out var versions) || Text(versions, "stable") is not { } stable) return null;
        return f.TryGetProperty("revision", out var revision) && revision.ValueKind == JsonValueKind.Number && revision.GetInt32() > 0
            ? $"{stable}_{revision.GetInt32()}" : stable;
    }

    /// <summary>Homebrew has written the installed versions as a list ("formulae") and as a single text ("casks").</summary>
    private static string? FirstVersion(JsonElement item, string property)
    {
        if (!item.TryGetProperty(property, out var value)) return null;
        return value.ValueKind switch
        {
            JsonValueKind.Array => value.GetArrayLength() > 0 ? value[value.GetArrayLength() - 1].GetString() : null,
            JsonValueKind.String => value.GetString(),
            _ => null,
        };
    }

    private static string? DownloadHost(JsonElement item)
    {
        var url = item.TryGetProperty("urls", out var urls) && urls.TryGetProperty("stable", out var stable) ? Text(stable, "url") : Text(item, "url");
        return url is not null && Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri.Host : null;
    }

    /// <summary>What a formula needs, as tags people can search by ("openssl@3").</summary>
    private static IReadOnlyList<string> Tags(JsonElement item) =>
        item.TryGetProperty("dependencies", out var deps) && deps.ValueKind == JsonValueKind.Array
            ? deps.EnumerateArray().Select(d => d.GetString()).OfType<string>().ToList() : [];

    private static IEnumerable<JsonElement> Items(JsonDocument doc, string property) =>
        doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty(property, out var list) && list.ValueKind == JsonValueKind.Array
            ? list.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.Object).ToList() : [];

    private static string? Text(JsonElement item, string property) =>
        item.ValueKind == JsonValueKind.Object && item.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 } text ? text : null;

    private static void AddIfNamed(List<PackageInfo> list, PackageInfo? package)
    {
        if (package is not null && Process.SafeText.IsPackageId(package.Id)) list.Add(package);
    }

    /// <summary>The JSON, or null when the tool printed something else (a warning, an error).</summary>
    private static JsonDocument? Open(string json)
    {
        // Homebrew can print a warning line before the JSON; the JSON starts at the first "{".
        var start = json.IndexOf('{');
        if (start < 0) return null;
        try { return JsonDocument.Parse(json[start..]); }
        catch (JsonException) { return null; }
    }
}
