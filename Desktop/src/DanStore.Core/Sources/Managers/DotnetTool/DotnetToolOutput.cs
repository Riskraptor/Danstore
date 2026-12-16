using System.Text.Json;
using DanStore.Core.Sources.Process;

namespace DanStore.Core.Sources.Managers.DotnetTool;

/// <summary>
/// Reads "dotnet tool search", "dotnet tool search --detail" and "dotnet tool
/// list -g", plus NuGet's list of a package's versions. The tables are read
/// word by word (id, then version) instead of by column, because author names
/// in other scripts take two columns each and push every later column out of line.
/// </summary>
public static class DotnetToolOutput
{
    /// <summary>"dotnet tool search": Package ID, Latest Version, Authors, Downloads, Verified.</summary>
    public static IReadOnlyList<PackageInfo> Search(string output, Func<string, PackageRef> reference) =>
        Rows(output)
            .Select(words => new PackageInfo
            {
                Ref = reference(words[0]),
                Name = words[0],
                Version = words[1],
                Publisher = Authors(words) is { Length: > 0 } authors ? authors : null,
            })
            .ToList();

    /// <summary>"dotnet tool list -g": Package Id, Version, Commands.</summary>
    public static IReadOnlyList<PackageInfo> Installed(string output, Func<string, PackageRef> reference) =>
        Rows(output).Select(words => new PackageInfo { Ref = reference(words[0]), Name = words[0], Version = words[1] }).ToList();

    /// <summary>The rows under the dashed line: at least an id and a version, and the id fit to act on.</summary>
    private static IEnumerable<string[]> Rows(string output) =>
        output.Replace("\r\n", "\n").Split('\n')
            .SkipWhile(l => !IsRule(l)).Skip(1)
            .Select(l => l.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries))
            .Where(words => words.Length >= 2 && SafeText.IsPackageId(words[0]) && SafeText.IsVersion(words[1]));

    private static bool IsRule(string line) => line.Trim().Length >= 5 && line.Trim().All(c => c == '-');

    /// <summary>What lies between the version and the download count: the authors, whatever they're called.</summary>
    private static string Authors(string[] words)
    {
        var end = words.Length;
        if (end > 2 && words[end - 1] == "x") end--;
        if (end > 2 && words[end - 1].All(char.IsDigit)) end--;
        return string.Join(' ', words[2..Math.Max(2, end)]);
    }

    /// <summary>
    /// "dotnet tool search &lt;id&gt; --detail": blocks that start with a dashed line
    /// and the id, then "Key: value" lines (a description runs over several
    /// lines), then "Versions:". Returns the block of exactly this id.
    /// </summary>
    public static PackageDetails? Details(string output, string id, Func<string, PackageRef> reference)
    {
        var lines = output.Replace("\r\n", "\n").Split('\n');
        var start = Array.FindIndex(lines, l => l.Trim().Equals(id, StringComparison.OrdinalIgnoreCase));
        if (start <= 0 || !IsRule(lines[start - 1])) return null;
        var block = lines.Skip(start + 1).TakeWhile(l => !IsRule(l) && !l.StartsWith("Versions:", StringComparison.Ordinal)).ToList();
        string? Field(string key) => block.FirstOrDefault(l => l.StartsWith(key + ":", StringComparison.Ordinal))?[(key.Length + 1)..].Trim() is { Length: > 0 } v ? v : null;
        var description = Description(block);
        var package = new PackageInfo
        {
            Ref = reference(lines[start].Trim()),
            Name = lines[start].Trim(),
            Version = Field("Latest Version"),
            Publisher = Field("Authors"),
            Summary = description?.Split('\n')[0],
        };
        return new PackageDetails
        {
            Package = package,
            Description = description,
            Tags = Field("Tags")?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) ?? [],
            DownloadsFrom = "nuget.org",
        };
    }

    /// <summary>The "Description:" text and the indented lines after it, dedented.</summary>
    private static string? Description(List<string> block)
    {
        var first = block.FindIndex(l => l.StartsWith("Description:", StringComparison.Ordinal));
        if (first < 0) return null;
        var lines = new List<string> { block[first]["Description:".Length..].Trim() };
        lines.AddRange(block.Skip(first + 1).Select(l => l.Trim()));
        var text = string.Join('\n', lines).Trim();
        return text.Length > 0 ? text : null;
    }

    /// <summary>
    /// NuGet's flat container index ({"versions": [...]}): the newest ordinary
    /// version (no pre-releases), or null.
    /// </summary>
    public static string? NewestVersion(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            if (!document.RootElement.TryGetProperty("versions", out var versions) || versions.ValueKind != JsonValueKind.Array) return null;
            string? newest = null;
            foreach (var item in versions.EnumerateArray())
            {
                if (item.GetString() is not { } version || version.Contains('-')) continue;
                if (newest is null || PackageVersion.Compare(version, newest) > 0) newest = version;
            }
            return newest;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
