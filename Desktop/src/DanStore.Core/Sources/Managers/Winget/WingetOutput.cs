namespace DanStore.Core.Sources.Managers.Winget;

/// <summary>Reads what winget prints: its tables (search, list, upgrade) and "winget show".</summary>
public static class WingetOutput
{
    /// <summary>Search and list rows: Name, Id, Version first, in every language.</summary>
    public static IReadOnlyList<PackageInfo> Packages(string output, Func<string, PackageRef> reference) =>
        Rows(output)
            .Select(r => new PackageInfo { Ref = reference(r[1]), Name = AppNames.CleanTitle(r[0], NullIfUnknown(r[2])), Version = NullIfUnknown(r[2]) })
            .ToList();

    /// <summary>Upgrade rows: Name, Id, Version, Available.</summary>
    public static IReadOnlyList<PackageUpdate> Updates(string output, Func<string, PackageRef> reference) =>
        Rows(output)
            .Where(r => r.Length >= 4 && r[3].Length > 0 && NullIfUnknown(r[2]) is not null)
            .Select(r => new PackageUpdate(new PackageInfo { Ref = reference(r[1]), Name = AppNames.CleanTitle(r[0], r[2]), Version = r[3] }, r[2], r[3]))
            .ToList();

    /// <summary>
    /// The rows that are packages DanStore can act on: a table's footer
    /// ("3 upgrades available.") and ids winget cut short ("Microsoft.Pow…")
    /// are left out.
    /// </summary>
    private static IEnumerable<string[]> Rows(string output) =>
        TextTable.Parse(output).Where(r => r.Length >= 3 && Process.SafeText.IsPackageId(r[1]) && !r[1].EndsWith('…') && r[0].Length > 0);

    private static string? NullIfUnknown(string version) => version.Length == 0 || version.Equals("Unknown", StringComparison.OrdinalIgnoreCase) ? null : version;

    /// <summary>
    /// "winget show": a first line "Found Git [Git.Git]", then "Key: value"
    /// lines, with long values indented on the lines that follow.
    /// </summary>
    public static PackageDetails? Details(string output, Func<string, PackageRef> reference)
    {
        var lines = output.Replace("\r\n", "\n").Split('\n');
        var found = lines.FirstOrDefault(l => l.TrimEnd().EndsWith(']') && l.Contains(" ["));
        if (found is null) return null;
        var open = found.LastIndexOf(" [", StringComparison.Ordinal);
        var name = found[..open].Trim();
        name = name.Contains(' ') ? name[(name.IndexOf(' ') + 1)..] : name;
        var id = found[(open + 2)..found.TrimEnd().Length].TrimEnd(']');
        var fields = Fields(lines.SkipWhile(l => l != found).Skip(1));
        string? Get(string key) => fields.TryGetValue(key, out var value) && value.Length > 0 ? value : null;
        var package = new PackageInfo
        {
            Ref = reference(id),
            Name = name,
            Version = Get("Version"),
            Publisher = Get("Publisher"),
            Summary = Get("Description")?.Split('\n')[0],
            Homepage = Get("Homepage") ?? Get("Publisher Url"),
        };
        return new PackageDetails
        {
            Package = package,
            Description = Get("Description"),
            License = Get("License"),
            LicenseUrl = Get("License Url"),
            ReleaseNotes = Get("Release Notes"),
            ReleaseNotesUrl = Get("Release Notes Url"),
            Tags = Get("Tags")?.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) ?? [],
            DownloadsFrom = Get("Installer Url") is { } url && Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri.Host : null,
        };
    }

    /// <summary>"Key: value" pairs; a key with its value on the indented lines below gets those lines.</summary>
    private static Dictionary<string, string> Fields(IEnumerable<string> lines)
    {
        var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string? key = null;
        foreach (var raw in lines)
        {
            if (raw.Length == 0) continue;
            var indented = raw.StartsWith(' ');
            var line = raw.Trim();
            var colon = line.IndexOf(": ", StringComparison.Ordinal);
            if (line.EndsWith(':') && !line.Contains(": "))
            {
                key = line.TrimEnd(':');
                fields.TryAdd(key, "");
                continue;
            }
            if (colon > 0 && (!indented || key is null || IsSubsectionField(raw)))
            {
                var name = line[..colon];
                fields.TryAdd(name, line[(colon + 2)..].Trim());
                if (!indented) key = null;
                continue;
            }
            if (key is not null) fields[key] = fields[key].Length == 0 ? line : fields[key] + "\n" + line;
        }
        return fields;
    }

    /// <summary>"  Installer Url: …" under "Installer:" is a field of its own, not text of the section.</summary>
    private static bool IsSubsectionField(string raw) => raw.StartsWith("  ") && !raw.StartsWith("    ") && raw.TrimStart().Split(": ")[0].All(c => char.IsLetter(c) || c == ' ');
}
