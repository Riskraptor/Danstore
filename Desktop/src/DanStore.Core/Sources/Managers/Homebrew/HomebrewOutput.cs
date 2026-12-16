using DanStore.Core.Sources.Process;

namespace DanStore.Core.Sources.Managers.Homebrew;

/// <summary>Reads what "brew search" prints: names, one or several to a line, under optional "==> Formulae" and "==> Casks" headings.</summary>
public static class HomebrewOutput
{
    /// <summary>
    /// Search words that are safe to hand to brew: cleaned by SafeText, and with
    /// any leading "-" dropped from each word, so a word is never read as an option.
    /// </summary>
    public static string SearchWords(string? query) =>
        string.Join(' ', SafeText.Query(query).Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w => w.TrimStart('-')).Where(w => w.Length > 0));

    /// <param name="output">What "brew search" printed.</param>
    /// <param name="defaultIsCask">The kind of the names that come before any heading (we ask for one kind at a time).</param>
    public static IReadOnlyList<PackageInfo> Search(string output, bool defaultIsCask, Func<string, PackageRef> reference)
    {
        var isCask = defaultIsCask;
        var found = new List<PackageInfo>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var raw in output.Replace("\r\n", "\n").Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith("==>", StringComparison.Ordinal))
            {
                isCask = line.Contains("Cask", StringComparison.OrdinalIgnoreCase);
                continue;
            }
            // A line of names, or one name with "✔" after it for an installed one.
            foreach (var word in line.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries))
            {
                if (!SafeText.IsPackageId(word)) continue;
                var id = isCask ? HomebrewIds.ForCask(word) : word;
                if (seen.Add(id)) found.Add(new PackageInfo { Ref = reference(id), Name = word });
            }
        }
        return found;
    }
}
