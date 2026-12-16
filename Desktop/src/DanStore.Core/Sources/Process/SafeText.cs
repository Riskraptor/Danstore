using System.Text.RegularExpressions;

namespace DanStore.Core.Sources.Process;

/// <summary>
/// Keeps what reaches a command line to plain names and words. Package ids
/// and search words come from web pages and other people's catalogues, so
/// nothing that a shell could read as a command ever gets through.
/// </summary>
public static partial class SafeText
{
    /// <summary>Package ids as managers write them: "Microsoft.PowerToys", "@angular/cli", "python-dateutil", "extras/vlc".</summary>
    [GeneratedRegex(@"^[A-Za-z0-9@][A-Za-z0-9._+\-@/~]{0,199}$")]
    private static partial Regex PackageIdPattern();

    /// <summary>Versions: "1.2.3", "2024.10.1-beta+5", "1:2.3-1ubuntu1".</summary>
    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._+\-:~]{0,63}$")]
    private static partial Regex VersionPattern();

    public static bool IsPackageId(string? id) => id is not null && PackageIdPattern().IsMatch(id) && !id.Contains("..", StringComparison.Ordinal);

    public static bool IsVersion(string? version) => version is not null && VersionPattern().IsMatch(version);

    /// <summary>Search words with anything but letters, digits, spaces and . _ - + taken out, and no word starting with a dash.</summary>
    public static string Query(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var kept = new string(text.Where(c => char.IsLetterOrDigit(c) || c is ' ' or '.' or '_' or '-' or '+').ToArray());
        // A word starting with "-" would be read as an option ("-rf", "--force"), so dashes lead nothing.
        var squeezed = string.Join(' ', kept.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w => w.TrimStart('-')).Where(w => w.Length > 0));
        return squeezed.Length > 80 ? squeezed[..80] : squeezed;
    }

    /// <summary>Whether cmd.exe would read this argument as plain text (for tools that are .cmd scripts).</summary>
    public static bool IsPlainForCmd(string argument) =>
        argument.Length > 0 && argument.All(c => !char.IsControl(c) && c is not ('&' or '|' or '<' or '>' or '^' or '%' or '!' or '"' or '(' or ')' or ','));
}
