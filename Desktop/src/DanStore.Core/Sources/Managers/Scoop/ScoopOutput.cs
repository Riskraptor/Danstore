using System.Text.Json;
using DanStore.Core.Sources.Process;

namespace DanStore.Core.Sources.Managers.Scoop;

/// <summary>
/// Reads what Scoop prints: its tables (search, list, status) and the
/// manifest "scoop cat" shows. Scoop pads its columns with PowerShell, and
/// a column can be empty or hold several words ("Installed Version"), so a
/// row is read as words from the left instead of by column position: the
/// first columns of every table are single words (name, version, bucket).
/// </summary>
public static class ScoopOutput
{
    /// <summary>"scoop search": Name, Version, Source rows. Older Scoops print "'main' bucket:" then "    git (2.45.2)".</summary>
    public static IReadOnlyList<PackageInfo> Search(string output, Func<string, PackageRef> reference)
    {
        var table = Rows(output);
        if (table.Count > 0)
        {
            return table.Where(r => r.Length >= 3 && SafeText.IsPackageId(r[2]))
                .Select(r => Package(r[0], r[1], $"{r[2]}/{r[0]}", reference)).ToList();
        }
        return OldSearch(output, reference);
    }

    /// <summary>"scoop list": Name, Version, Source, Updated, Info. A Source that is a link or "&lt;auto-generated&gt;" isn't a bucket.</summary>
    public static IReadOnlyList<PackageInfo> Installed(string output, Func<string, PackageRef> reference) =>
        Rows(output).Where(r => r.Length >= 3)
            .Select(r => Package(r[0], r[1], IsBucket(r[2]) ? $"{r[2]}/{r[0]}" : r[0], reference)).ToList();

    /// <summary>
    /// "scoop status": Name, Installed Version, Latest Version, then notes. A row whose
    /// latest version is missing (a failed install, a held app) has words
    /// there instead of a number, and isn't an update.
    /// </summary>
    public static IReadOnlyList<PackageUpdate> Updates(string output, Func<string, PackageRef> reference) =>
        Rows(output).Where(r => r.Length >= 3 && char.IsDigit(r[1][0]) && char.IsDigit(r[2][0]) && r[1] != r[2])
            .Select(r => new PackageUpdate(Package(r[0], r[2], r[0], reference), r[1], r[2])).ToList();

    /// <summary>"scoop cat": the app's manifest, which is JSON.</summary>
    public static PackageDetails? Details(string output, string id, Func<string, PackageRef> reference)
    {
        var text = Clean(output);
        var open = text.IndexOf('{');
        var close = text.LastIndexOf('}');
        if (open < 0 || close < open) return null;
        try
        {
            using var document = JsonDocument.Parse(text[open..(close + 1)]);
            var root = document.RootElement;
            var name = id[(id.LastIndexOf('/') + 1)..];
            var description = Lines(root, "description");
            var license = License(root, out var licenseUrl);
            var notes = Lines(root, "notes");
            var package = new PackageInfo
            {
                Ref = reference(id),
                Name = name,
                Version = Text(root, "version"),
                Summary = description?.Split('\n')[0],
                Homepage = Text(root, "homepage"),
            };
            return new PackageDetails
            {
                Package = package,
                Description = description,
                License = license,
                LicenseUrl = licenseUrl,
                ReleaseNotes = notes,
                DownloadsFrom = Host(root),
            };
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Whether "Source" names a bucket (main, extras) rather than a link or file.</summary>
    private static bool IsBucket(string source) => SafeText.IsPackageId(source) && !source.Contains('/') && !source.Contains('.');

    private static PackageInfo Package(string name, string version, string id, Func<string, PackageRef> reference) =>
        new() { Ref = reference(id), Name = name, Version = version };

    /// <summary>The words of each line under the table's rule of dashes, up to the first blank line.</summary>
    private static List<string[]> Rows(string output)
    {
        var lines = Clean(output).Split('\n');
        var rule = Array.FindIndex(lines, l => l.Trim() is { Length: >= 4 } t && t.StartsWith('-') && t.All(c => c is '-' or ' '));
        if (rule < 0) return [];
        return lines.Skip(rule + 1).TakeWhile(l => !string.IsNullOrWhiteSpace(l))
            .Select(l => l.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries))
            .Where(r => r.Length >= 2 && SafeText.IsPackageId(r[0])).ToList();
    }

    private static List<PackageInfo> OldSearch(string output, Func<string, PackageRef> reference)
    {
        var found = new List<PackageInfo>();
        string? bucket = null;
        foreach (var line in Clean(output).Split('\n'))
        {
            var trimmed = line.Trim();
            if (trimmed.StartsWith('\'') && trimmed.EndsWith("' bucket:", StringComparison.Ordinal)) { bucket = trimmed.Trim('\'', ' ', ':').Replace("' bucket", ""); continue; }
            var open = trimmed.IndexOf(" (", StringComparison.Ordinal);
            if (bucket is null || open <= 0 || !trimmed.EndsWith(')') || !SafeText.IsPackageId(trimmed[..open])) continue;
            found.Add(Package(trimmed[..open], trimmed[(open + 2)..^1], $"{bucket}/{trimmed[..open]}", reference));
        }
        return found;
    }

    /// <summary>Output without colour codes and carriage returns.</summary>
    private static string Clean(string output)
    {
        var text = output.Replace("\r\n", "\n").Replace("\r", "\n");
        var result = new System.Text.StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] != '\u001b') { result.Append(text[i]); continue; }
            i++;
            if (i < text.Length && text[i] == '[') while (i + 1 < text.Length && !char.IsLetter(text[i])) i++;
        }
        return result.ToString();
    }

    private static string? Text(JsonElement root, string key) =>
        root.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 } s ? s : null;

    /// <summary>A manifest's text that may be one string or a list of lines ("description", "notes").</summary>
    private static string? Lines(JsonElement root, string key)
    {
        if (!root.TryGetProperty(key, out var value)) return null;
        var text = value.ValueKind == JsonValueKind.Array
            ? string.Join('\n', value.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString()))
            : value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        return string.IsNullOrWhiteSpace(text) ? null : text.Trim();
    }

    /// <summary>"license" is "MIT", or {"identifier": "MIT", "url": "…"}.</summary>
    private static string? License(JsonElement root, out string? url)
    {
        url = null;
        if (!root.TryGetProperty("license", out var value)) return null;
        if (value.ValueKind == JsonValueKind.String) return value.GetString();
        if (value.ValueKind != JsonValueKind.Object) return null;
        url = Text(value, "url");
        return Text(value, "identifier");
    }

    /// <summary>The host of the first download link ("url" at the top, or under "architecture").</summary>
    private static string? Host(JsonElement root)
    {
        var link = First(root, "url");
        if (link is null && root.TryGetProperty("architecture", out var architecture) && architecture.ValueKind == JsonValueKind.Object)
        {
            foreach (var entry in architecture.EnumerateObject()) { link = First(entry.Value, "url"); if (link is not null) break; }
        }
        return link is not null && Uri.TryCreate(link, UriKind.Absolute, out var uri) ? uri.Host : null;
    }

    private static string? First(JsonElement element, string key)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(key, out var value)) return null;
        if (value.ValueKind == JsonValueKind.String) return value.GetString();
        return value.ValueKind == JsonValueKind.Array && value.GetArrayLength() > 0 && value[0].ValueKind == JsonValueKind.String ? value[0].GetString() : null;
    }
}
