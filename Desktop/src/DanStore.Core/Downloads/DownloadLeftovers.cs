using DanStore.Core.Store;

namespace DanStore.Core.Downloads;

/// <summary>
/// Files DanStore left behind and nothing will use again: download folders
/// of apps no line on the Downloads page refers to any more (a line taken
/// off the list, or one past the 100 kept), and setups of DanStore's own
/// updates. Only folders DanStore made, named after a Store product, in its
/// own download folder: a folder the user picked for "Download installer
/// files…" is never touched.
/// </summary>
public static class DownloadLeftovers
{
    /// <summary>How long a download folder is left alone after anything in it last changed.</summary>
    public static readonly TimeSpan Age = TimeSpan.FromDays(7);

    /// <summary>What a download is in the middle of: with "Keep installer files" on, only these go.</summary>
    private static readonly string[] PartialExtensions = [".part", ".dstate", ".lock", ".tmp"];

    /// <summary>What DanStore saves in an app's download folder. A folder holding anything else isn't touched.</summary>
    private static readonly string[] OwnExtensions =
    [
        .. PartialExtensions,
        ".msix", ".msixbundle", ".appx", ".appxbundle", ".emsix", ".emsixbundle", ".eappx", ".eappxbundle",
        ".exe", ".msi", ".msp", ".zip",
    ];

    public sealed record Result(IReadOnlyList<string> Removed, long Freed);

    /// <summary>
    /// Removes the download folders under <paramref name="downloads"/> that no
    /// line refers to (by product, or by the folder its files went to) and
    /// that haven't changed for <see cref="Age"/>. With
    /// <paramref name="keepInstallers"/> on, finished installer files stay (the
    /// user keeps them for reinstalling) and only half-downloaded ones go.
    /// </summary>
    public static Result Clean(string downloads, IEnumerable<string> productIds, IEnumerable<string> folders, bool keepInstallers, DateTime utcNow)
    {
        var removed = new List<string>();
        long freed = 0;
        try
        {
            if (!Directory.Exists(downloads)) return new Result(removed, 0);
            var ids = productIds.ToHashSet(StringComparer.OrdinalIgnoreCase);
            var used = folders.Select(Full).OfType<string>().ToList();
            foreach (var dir in Directory.EnumerateDirectories(downloads))
            {
                var name = Path.GetFileName(dir);
                // Only a folder DanStore made for an app: named after its Store product.
                if (!string.Equals(StoreIds.AsDirectProductId(name), name, StringComparison.OrdinalIgnoreCase) || ids.Contains(name)) continue;
                var full = Full(dir);
                if (full is null || used.Any(u => Inside(u, full) || Inside(full, u))) continue;
                try
                {
                    var info = new DirectoryInfo(dir);
                    // Never follow a link out of the download folder.
                    if (info.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
                    if (utcNow - LastChange(info) < Age) continue;
                    var files = info.EnumerateFiles("*", SearchOption.AllDirectories).ToList();
                    if (!files.All(f => OwnExtensions.Contains(f.Extension, StringComparer.OrdinalIgnoreCase)))
                    {
                        Log.Info($"Left {dir} alone: it holds files DanStore didn't download");
                        continue;
                    }
                    if (keepInstallers)
                    {
                        var partial = files.Where(f => PartialExtensions.Contains(f.Extension, StringComparer.OrdinalIgnoreCase)).ToList();
                        if (partial.Count == 0) continue;
                        foreach (var file in partial)
                        {
                            var size = file.Length;
                            file.Delete();
                            freed += size;
                        }
                        if (!info.EnumerateFileSystemInfos().Any()) info.Delete();
                    }
                    else
                    {
                        var size = files.Sum(f => f.Length);
                        info.Delete(recursive: true);
                        freed += size;
                    }
                    removed.Add(name);
                    Log.Info($"Removed the leftover download folder {dir}");
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    Log.Warn($"Couldn't remove the leftover download folder {dir}: {ex.Message}");
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            Log.Warn($"Couldn't look for leftover downloads in {downloads}: {ex.Message}");
        }
        if (removed.Count > 0)
            Log.Info($"Removed {removed.Count} leftover download folder(s) ({string.Join(", ", removed)}), freeing {PackageNames.FormatSize(freed)}");
        return new Result(removed, freed);
    }

    /// <summary>
    /// Deletes the files in <paramref name="folder"/> (where DanStore's own
    /// update is downloaded) older than <paramref name="age"/>, and the folder
    /// once it's empty. A setup still running can't be deleted and stays.
    /// </summary>
    public static long CleanOldFiles(string folder, DateTime utcNow, TimeSpan age)
    {
        long freed = 0;
        try
        {
            if (!Directory.Exists(folder)) return 0;
            var info = new DirectoryInfo(folder);
            if (info.Attributes.HasFlag(FileAttributes.ReparsePoint)) return 0;
            foreach (var file in info.EnumerateFiles())
            {
                if (utcNow - file.LastWriteTimeUtc < age) continue;
                try
                {
                    var size = file.Length;
                    file.Delete();
                    freed += size;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Still in use (a setup running): next time.
                }
            }
            if (!info.EnumerateFileSystemInfos().Any()) info.Delete();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"Couldn't clean {folder}: {ex.Message}");
        }
        if (freed > 0) Log.Info($"Removed old DanStore setups from {folder}, freeing {PackageNames.FormatSize(freed)}");
        return freed;
    }

    /// <summary>When anything in the folder last changed: the folder itself, or any file or folder in it.</summary>
    private static DateTime LastChange(DirectoryInfo dir)
    {
        var latest = dir.LastWriteTimeUtc;
        foreach (var entry in dir.EnumerateFileSystemInfos("*", SearchOption.AllDirectories))
        {
            if (entry.LastWriteTimeUtc > latest) latest = entry.LastWriteTimeUtc;
        }
        return latest;
    }

    private static string? Full(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        try
        {
            return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    /// <summary>Whether <paramref name="path"/> is <paramref name="folder"/> or inside it.</summary>
    private static bool Inside(string path, string folder) =>
        path.Equals(folder, StringComparison.OrdinalIgnoreCase)
        || path.StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
}
