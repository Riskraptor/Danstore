namespace DanStore.Core.Platform;

/// <summary>
/// DanStore on macOS: the DanStore.app folder (usually in Applications). An
/// update is unpacked next to it, then the two are swapped by renaming, so the
/// app is never left half replaced; if the second rename fails, the first is
/// undone.
/// </summary>
public static class MacBundle
{
    /// <summary>
    /// The .app folder a program runs from ("/Applications/DanStore.app" for
    /// "/Applications/DanStore.app/Contents/MacOS/DanStore"), or null when it
    /// isn't in one.
    /// </summary>
    public static string? Of(string? processPath)
    {
        if (string.IsNullOrEmpty(processPath)) return null;
        const string marker = ".app/Contents/MacOS/";
        var at = processPath.LastIndexOf(marker, StringComparison.Ordinal);
        if (at <= 0 || processPath.IndexOf('/', at + marker.Length) >= 0) return null;
        return processPath[..(at + 4)];
    }

    /// <summary>
    /// macOS runs the app from a read-only copy: straight from the disk image,
    /// or (for an app not yet moved out of Downloads) from a hidden translocated
    /// folder. Either way it can't replace itself until it is in Applications.
    /// </summary>
    public static bool RunsFromReadOnlyCopy(string bundle) =>
        bundle.StartsWith("/Volumes/", StringComparison.Ordinal) || bundle.Contains("/AppTranslocation/", StringComparison.Ordinal);

    /// <summary>The hidden folder next to the app that the new version is unpacked into.</summary>
    public static string StagingFolder(string bundle, string id) => Sibling(bundle, $".{Path.GetFileNameWithoutExtension(bundle)}-update-{id}");

    /// <summary>Where the old version goes for the moment of the swap.</summary>
    public static string OldPath(string bundle, string id) => Sibling(bundle, $".{Path.GetFileNameWithoutExtension(bundle)}-old-{id}.app");

    /// <summary>
    /// Puts <paramref name="staged"/> (the new DanStore.app) where
    /// <paramref name="bundle"/> is: the old one is renamed aside, the new one
    /// renamed in, then the old one deleted. If the new one can't be renamed in,
    /// the old one goes back and the error is passed on.
    /// </summary>
    public static void Swap(string staged, string bundle, string oldPath)
    {
        Directory.Move(bundle, oldPath);
        try
        {
            Directory.Move(staged, bundle);
        }
        catch
        {
            Directory.Move(oldPath, bundle);
            throw;
        }
        try
        {
            Directory.Delete(oldPath, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The running copy may still hold a file; it's hidden and tried again next time.
            Log.Warn($"Couldn't remove the old DanStore at {oldPath}: {ex.Message}");
        }
    }

    private static string Sibling(string bundle, string name) => Path.Combine(Path.GetDirectoryName(bundle.TrimEnd('/')) ?? "/", name);
}
