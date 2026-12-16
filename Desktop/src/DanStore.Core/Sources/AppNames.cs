using System.Text.RegularExpressions;

namespace DanStore.Core.Sources;

/// <summary>
/// App names as people say them. Windows lists many programs with their
/// version in the name ("Antigravity 2.35.2", "CodeMeter Runtime Kit v8.30",
/// "Microsoft Visual C++ 2013 Redistributable (x86) - 12.0.30501"), and
/// winget passes those names on; after an update the name in the list is
/// out of date, so the version is taken out.
/// </summary>
public static partial class AppNames
{
    [GeneratedRegex(@"^\(?v?(\d+(?:\.\d+)+)\)?$", RegexOptions.IgnoreCase)]
    private static partial Regex VersionToken();

    [GeneratedRegex(@"^\d+(?:\.\d+){2,}$")]
    private static partial Regex LongVersion();

    /// <summary>The name without the version in it ("Antigravity 2.35.2", version "2.35.2" → "Antigravity").</summary>
    public static string CleanTitle(string name, string? version)
    {
        if (string.IsNullOrWhiteSpace(name)) return name;
        var words = name.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        for (var i = words.Count - 1; i >= 1; i--)
        {
            var match = VersionToken().Match(words[i]);
            if (!match.Success) continue;
            var number = match.Groups[1].Value;
            var isThisVersion = version is { Length: > 0 } v && (Starts(v, number) || Starts(number, v.TrimStart('v', 'V')));
            var looksLikeOne = i == words.Count - 1 && LongVersion().IsMatch(number);
            if (!isThisVersion && !looksLikeOne) continue;
            words.RemoveAt(i);
            // "… - 12.0.30501", "… version 2.4.4": the word before goes too.
            if (i - 1 >= 1 && (words[i - 1] is "-" or "–" || words[i - 1].Equals("version", StringComparison.OrdinalIgnoreCase)))
            {
                words.RemoveAt(i - 1);
                i--;
            }
        }
        var cleaned = string.Join(' ', words).Trim().TrimEnd('-', '–').Trim();
        return cleaned.Length == 0 ? name.Trim() : cleaned;
    }

    /// <summary>
    /// What two names of the same app have in common, for matching a
    /// package to its shortcut or program: lower case, letters and digits
    /// only, without versions or "(64-bit)", "(x64)" notes.
    /// </summary>
    public static string Key(string name) => string.Concat(Words(name));

    /// <summary>The words of <see cref="Key"/>, one by one ("Adobe Acrobat (64-bit)" → adobe, acrobat).</summary>
    public static IReadOnlyList<string> Words(string name) =>
        CleanTitle(name, null).Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(w => !IsArchitectureNote(w) && !VersionToken().IsMatch(w))
            .Select(w => new string(w.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray()))
            .Where(w => w.Length > 0)
            .ToList();

    private static bool IsArchitectureNote(string word) =>
        word.Trim('(', ')', '[', ']').ToLowerInvariant() is "x64" or "x86" or "arm64" or "64-bit" or "32-bit" or "64bit" or "32bit" or "amd64";

    /// <summary>"2.35.2" starts "2.35" at a dot boundary: "2.3" doesn't start "2.35".</summary>
    private static bool Starts(string whole, string start) =>
        whole.StartsWith(start, StringComparison.OrdinalIgnoreCase) && (whole.Length == start.Length || whole[start.Length] == '.');
}
