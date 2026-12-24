namespace DanStore.Core.Sources;

/// <summary>Something on the computer that opens an app: a Start menu shortcut, a .desktop entry, a .app bundle.</summary>
public sealed record LaunchCandidate(string Name, string Target);

/// <summary>
/// Finds what opens an installed package. Package managers don't say where
/// an app went, so it's matched by name against the shortcuts and app
/// entries the computer already has, the way a person would look for it.
/// </summary>
public static class LaunchMatch
{
    /// <summary>Words that make a shortcut something other than the app itself.</summary>
    private static readonly string[] NotTheApp = ["uninstall", "readme", "help", "manual", "website", "license", "licence", "release notes", "changelog", "documentation", "repair", "settings"];

    /// <summary>
    /// What opens an installed program that has this very name ("Adobe Acrobat"
    /// for "Adobe Acrobat (64-bit)"), or null. Only the same name counts: a
    /// program that can't be opened is better than one that opens another.
    /// </summary>
    public static LaunchCandidate? Named(IEnumerable<LaunchCandidate> candidates, string name)
    {
        var key = AppNames.Key(name);
        return key.Length < 2 ? null : candidates.FirstOrDefault(c => IsTheApp(c) && AppNames.Key(c.Name) == key);
    }

    private static bool IsTheApp(LaunchCandidate candidate) => !NotTheApp.Any(w => candidate.Name.Contains(w, StringComparison.OrdinalIgnoreCase));

    /// <summary>The best candidate for the package, or null when nothing is clearly it.</summary>
    public static LaunchCandidate? Best(IEnumerable<LaunchCandidate> candidates, PackageInfo package)
    {
        var names = Keys(package);
        if (names.Count == 0) return null;
        LaunchCandidate? best = null;
        var bestScore = 0;
        foreach (var candidate in candidates)
        {
            if (!IsTheApp(candidate)) continue;
            var key = AppNames.Key(candidate.Name);
            if (key.Length < 2) continue;
            var score = names.Max(n => Score(key, n));
            // A shorter name wins a tie: "Docker Desktop" over "Docker Desktop Installer".
            if (score > bestScore || (score == bestScore && score > 0 && best is not null && candidate.Name.Length < best.Name.Length))
                (best, bestScore) = (candidate, score);
        }
        return bestScore > 0 ? best : null;
    }

    /// <summary>3 for the same name, 2 when one starts with the other (at least 4 letters), 0 otherwise.</summary>
    private static int Score(string candidate, string wanted)
    {
        if (candidate == wanted) return 3;
        var shorter = Math.Min(candidate.Length, wanted.Length);
        if (shorter >= 4 && (candidate.StartsWith(wanted, StringComparison.Ordinal) || wanted.StartsWith(candidate, StringComparison.Ordinal))) return 2;
        return 0;
    }

    /// <summary>The names the app may go by: its name, and the last part of its id ("Google.Antigravity" → "Antigravity").</summary>
    private static List<string> Keys(PackageInfo package)
    {
        var keys = new List<string> { AppNames.Key(package.Name) };
        var last = package.Id.Split('.', '/', ':').LastOrDefault(p => p.Length > 0);
        if (last is not null) keys.Add(AppNames.Key(last));
        return keys.Where(k => k.Length >= 2).Distinct().ToList();
    }
}
