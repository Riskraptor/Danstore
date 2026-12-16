using System.Globalization;
using DanStore.Core.Sources.Process;

namespace DanStore.Core.Sources.Managers.Flatpak;

/// <summary>
/// Reads what flatpak prints. Asked for "--columns=", and with its output
/// going to a program rather than a screen, it prints one row per line with
/// the columns split by tab characters and no header, so no column can be
/// mistaken for another. The columns are the ones FlatpakSource asks for.
/// </summary>
public static class FlatpakOutput
{
    /// <summary>"--columns=name,application,version,remotes": search results (an app listed by two remotes appears once).</summary>
    public static IReadOnlyList<PackageInfo> Search(string output, Func<string, PackageRef> reference) =>
        Rows(output, minimum: 2).DistinctBy(r => r[1]).Select(r => new PackageInfo { Ref = reference(r[1]), Name = Name(r), Version = Value(r, 2) }).ToList();

    /// <summary>"--columns=name,application,version,origin,installation": what's installed.</summary>
    public static IReadOnlyList<PackageInfo> Installed(string output, Func<string, PackageRef> reference) =>
        Rows(output, minimum: 2).DistinctBy(r => r[1]).Select(r => new PackageInfo { Ref = reference(r[1]), Name = Name(r), Version = Value(r, 2) }).ToList();

    /// <summary>
    /// "remote-ls --updates --columns=name,application,version,origin": apps with a
    /// newer version. flatpak doesn't say which version is installed, so it's
    /// taken from the installed list; apps that aren't installed are left out.
    /// Many apps publish no version number: those versions are "".
    /// </summary>
    public static IReadOnlyList<PackageUpdate> Updates(string output, IReadOnlyList<PackageInfo> installed, Func<string, PackageRef> reference)
    {
        var have = installed.ToDictionary(p => p.Id, StringComparer.Ordinal);
        return Rows(output, minimum: 2)
            .DistinctBy(r => r[1])
            .Where(r => have.ContainsKey(r[1]))
            .Select(r => new PackageUpdate(new PackageInfo { Ref = reference(r[1]), Name = Name(r), Version = Value(r, 2) }, have[r[1]].Version ?? "", Value(r, 2) ?? ""))
            .ToList();
    }

    /// <summary>
    /// "remote-info flathub id": a first line "Name - summary", then right-aligned
    /// "Key: value" lines (ID, Version, License, Origin, Download, Installed…).
    /// </summary>
    public static PackageDetails? Details(string output, Func<string, PackageRef> reference)
    {
        var lines = output.Replace("\r\n", "\n").Split('\n');
        var title = lines.FirstOrDefault(l => l.Trim().Length > 0)?.Trim();
        var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        // The widest key ("Installation:") has no indent, so keys can't be told by their indent; the title line is skipped by position.
        foreach (var line in lines.SkipWhile(l => l.Trim().Length == 0).Skip(1))
        {
            var colon = line.IndexOf(':');
            if (colon <= 0) continue;
            fields.TryAdd(line[..colon].Trim(), line[(colon + 1)..].Trim());
        }
        if (title is null || !fields.TryGetValue("ID", out var id) || !SafeText.IsPackageId(id)) return null;
        var split = title.IndexOf(" - ", StringComparison.Ordinal);
        var name = split > 0 ? title[..split] : title;
        var summary = split > 0 ? title[(split + 3)..] : null;
        string? Get(string key) => fields.TryGetValue(key, out var v) && v.Length > 0 ? v : null;
        var package = new PackageInfo { Ref = reference(id), Name = name, Version = Get("Version"), Summary = summary };
        return new PackageDetails
        {
            Package = package,
            Description = summary,
            License = Get("License"),
            Size = Get("Download") is { } download ? Bytes(download) : null,
            DownloadsFrom = Get("Origin") is { } origin ? (origin.Equals("flathub", StringComparison.OrdinalIgnoreCase) ? "Flathub" : origin) : null,
        };
    }

    /// <summary>"73.2 MB", "512 bytes", "1.5 kB" (decimal units, as flatpak writes them) in bytes.</summary>
    public static long? Bytes(string text)
    {
        var parts = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 2 || !double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var number)) return null;
        var unit = parts[1].ToLowerInvariant() switch
        {
            "bytes" or "byte" or "b" => 1d,
            "kb" => 1e3,
            "mb" => 1e6,
            "gb" => 1e9,
            "tb" => 1e12,
            _ => 0d,
        };
        return unit == 0 ? null : (long)Math.Round(number * unit);
    }

    /// <summary>Search words safe to hand to flatpak: cleaned by SafeText, no word starting with "-" (it would read as an option).</summary>
    public static string SearchWords(string? query) =>
        string.Join(' ', SafeText.Query(query).Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w => w.TrimStart('-')).Where(w => w.Length > 0));

    /// <summary>
    /// The rows that are apps: tab-separated, with a reverse-DNS id in the
    /// second column. A header (if a version prints one) and messages such as
    /// "No matches found" fail that test and are left out.
    /// </summary>
    private static IEnumerable<string[]> Rows(string output, int minimum) =>
        output.Replace("\r\n", "\n").Split('\n')
            .Select(l => l.Split('\t').Select(c => c.Trim()).ToArray())
            .Where(r => r.Length >= minimum && r[1].Contains('.') && SafeText.IsPackageId(r[1]));

    private static string Name(string[] row) => row[0].Length > 0 ? row[0] : row[1];

    private static string? Value(string[] row, int index) => index < row.Length && row[index].Length > 0 ? row[index] : null;
}
