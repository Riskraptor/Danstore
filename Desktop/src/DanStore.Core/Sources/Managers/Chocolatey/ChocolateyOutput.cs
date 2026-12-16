namespace DanStore.Core.Sources.Managers.Chocolatey;

/// <summary>
/// Reads what Chocolatey prints. With -r (--limit-output) its lists are one
/// package per line, separated by "|": "git|2.45.2", and for "outdated"
/// "git|2.45.1|2.45.2|false". Other lines (a banner, a warning that an
/// option is old) are left out, so any line that isn't a package is skipped.
/// "choco info" has no such form; its page-like text is read by its labels.
/// </summary>
public static class ChocolateyOutput
{
    /// <summary>Search and list rows: id|version.</summary>
    public static IReadOnlyList<PackageInfo> Packages(string output, Func<string, PackageRef> reference) =>
        Rows(output, 2).Select(r => new PackageInfo { Ref = reference(r[0]), Name = r[0], Version = r[1] }).ToList();

    /// <summary>Outdated rows: id|installed|available|pinned. A pinned package is held on purpose, so it isn't offered.</summary>
    public static IReadOnlyList<PackageUpdate> Updates(string output, Func<string, PackageRef> reference) =>
        Rows(output, 4).Where(r => !r[3].Equals("true", StringComparison.OrdinalIgnoreCase) && r[1] != r[2])
            .Select(r => new PackageUpdate(new PackageInfo { Ref = reference(r[0]), Name = r[0], Version = r[2] }, r[1], r[2])).ToList();

    private static IEnumerable<string[]> Rows(string output, int columns) =>
        output.Replace("\r", "").Split('\n')
            .Select(l => l.Split('|'))
            .Where(r => r.Length == columns && Process.SafeText.IsPackageId(r[0].Trim()) && Process.SafeText.IsVersion(r[1].Trim()))
            .Select(r => r.Select(x => x.Trim()).ToArray());

    /// <summary>
    /// "choco info": "git 2.45.2 [Approved]", then " Label: value" lines
    /// (" Title: Git | Published: 6/14/2024"), with long texts continuing on
    /// lines indented one step more.
    /// </summary>
    public static PackageDetails? Details(string output, string id, Func<string, PackageRef> reference)
    {
        var lines = output.Replace("\r", "").Split('\n');
        var head = lines.FirstOrDefault(l => l.StartsWith(id + " ", StringComparison.OrdinalIgnoreCase) && l.TrimEnd().EndsWith(']'));
        if (head is null) return null;
        var fields = Fields(lines.SkipWhile(l => l != head).Skip(1));
        string? Get(string key) => fields.TryGetValue(key, out var v) && v.Length > 0 ? v : null;
        var title = Get("Title")?.Split(" | ")[0].Trim();
        var package = new PackageInfo
        {
            Ref = reference(id),
            Name = title ?? id,
            Version = head.Split(' ', StringSplitOptions.RemoveEmptyEntries).ElementAtOrDefault(1),
            Summary = Get("Summary"),
            Homepage = Get("Software Site"),
        };
        return new PackageDetails
        {
            Package = package,
            Description = Get("Description"),
            License = Get("Software License") is { } license && Uri.TryCreate(license, UriKind.Absolute, out _) ? null : Get("Software License"),
            LicenseUrl = Get("Software License") is { } url && Uri.TryCreate(url, UriKind.Absolute, out _) ? url : null,
            ReleaseNotes = Get("Release Notes"),
            Tags = Get("Tags")?.Split(' ', StringSplitOptions.RemoveEmptyEntries) ?? [],
        };
    }

    private static Dictionary<string, string> Fields(IEnumerable<string> lines)
    {
        var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string? key = null;
        foreach (var raw in lines)
        {
            if (raw.Trim().Length == 0) continue;
            var label = raw.StartsWith(' ') && !raw.StartsWith("  ") ? raw.Trim() : null;
            var colon = label?.IndexOf(": ", StringComparison.Ordinal) ?? -1;
            if (label is not null && colon > 0 && label[..colon].All(c => char.IsLetter(c) || c == ' '))
            {
                key = label[..colon];
                fields.TryAdd(key, label[(colon + 2)..].Trim());
            }
            else if (key is not null && raw.StartsWith("  "))
            {
                fields[key] = fields[key].Length == 0 ? raw.Trim() : fields[key] + "\n" + raw.Trim();
            }
        }
        return fields;
    }
}
