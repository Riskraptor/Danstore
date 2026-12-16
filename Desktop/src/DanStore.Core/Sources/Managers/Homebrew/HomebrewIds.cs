namespace DanStore.Core.Sources.Managers.Homebrew;

/// <summary>
/// How DanStore names Homebrew packages. Homebrew has two kinds, and the
/// same word can be both ("firefox" is a cask, "wget" a formula), so the id
/// says which:
///
///   wget                         a formula (a command-line tool or library)
///   python@3.12                  a formula, with its version in the name
///   someone/tap/tool             a formula from a third-party tap
///   cask/visual-studio-code      a cask (a macOS app); everything after "cask/" is the cask's own name
///
/// A formula never starts with "cask/", so the first part decides.
/// </summary>
public static class HomebrewIds
{
    public const string CaskPrefix = "cask/";

    /// <summary>The id DanStore uses for a cask Homebrew calls "visual-studio-code".</summary>
    public static string ForCask(string token) => CaskPrefix + token;

    public static bool IsCask(string id) => id.StartsWith(CaskPrefix, StringComparison.Ordinal) && id.Length > CaskPrefix.Length;

    /// <summary>The name Homebrew itself knows the package by (without "cask/").</summary>
    public static string BrewName(string id) => IsCask(id) ? id[CaskPrefix.Length..] : id;

    /// <summary>"--cask" or "--formula": the flag that tells Homebrew which kind the name is.</summary>
    public static string KindFlag(string id) => IsCask(id) ? "--cask" : "--formula";
}
