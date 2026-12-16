namespace DanStore.Core.Sources.Process;

/// <summary>
/// Finds a command-line tool the way a terminal would (the folders on PATH),
/// plus the places tools install themselves that PATH sometimes misses
/// until the next sign-in.
/// </summary>
public sealed class ExecutableFinder(OsKind os, Func<string, string?> environment, Func<string, bool> fileExists)
{
    public static ExecutableFinder ForThisComputer { get; } = new(HostOs.Current, Environment.GetEnvironmentVariable, File.Exists);

    /// <summary>Windows runs these; PowerShell scripts (.ps1) are left out on purpose.</summary>
    private static readonly string[] WindowsExtensions = [".exe", ".cmd", ".bat"];

    /// <summary>The full path of the first of the names found, or null.</summary>
    /// <param name="extraFolders">Where this tool installs itself, besides PATH ("%USERPROFILE%\scoop\shims").</param>
    public string? Find(IEnumerable<string> names, IEnumerable<string>? extraFolders = null, Func<string, bool>? accept = null)
    {
        var folders = PathFolders().Concat((extraFolders ?? []).Select(Expand)).Where(f => f.Length > 0).ToList();
        foreach (var name in names)
        {
            foreach (var folder in folders)
            {
                foreach (var candidate in Candidates(folder, name))
                {
                    if (fileExists(candidate) && (accept?.Invoke(candidate) ?? true)) return candidate;
                }
            }
        }
        return null;
    }

    public string? Find(params string[] names) => Find(names, null);

    private IEnumerable<string> PathFolders()
    {
        var separator = os == OsKind.Windows ? ';' : ':';
        return (environment("PATH") ?? "").Split(separator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    private IEnumerable<string> Candidates(string folder, string name)
    {
        if (os != OsKind.Windows || Path.HasExtension(name))
        {
            yield return Join(folder, name);
            yield break;
        }
        foreach (var extension in WindowsExtensions) yield return Join(folder, name + extension);
    }

    /// <summary>The folder and file with the separator of the OS being searched (not necessarily this one's).</summary>
    private string Join(string folder, string file)
    {
        var separator = os == OsKind.Windows ? '\\' : '/';
        return folder.EndsWith('/') || folder.EndsWith('\\') ? folder + file : folder + separator + file;
    }

    /// <summary>Fills in %VARIABLE% and a leading ~ (the home folder).</summary>
    private string Expand(string folder)
    {
        var home = environment(os == OsKind.Windows ? "USERPROFILE" : "HOME") ?? "";
        if (folder.StartsWith('~')) folder = home + folder[1..];
        var start = folder.IndexOf('%');
        while (start >= 0)
        {
            var end = folder.IndexOf('%', start + 1);
            if (end < 0) break;
            var value = environment(folder[(start + 1)..end]);
            if (value is null) return "";
            folder = folder[..start] + value + folder[(end + 1)..];
            start = folder.IndexOf('%', start + value.Length);
        }
        return folder;
    }
}
