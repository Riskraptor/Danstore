namespace DanStore.Core.Platform;

/// <summary>
/// DanStore as an AppImage: one file the person keeps wherever they like. Its
/// update is written next to it under another name, then renamed over it in
/// one step, so a power cut or a full disk leaves either the old file or the
/// new one, never half of one. (The running copy keeps its old file open
/// until it closes; Linux allows that.)
/// </summary>
public static class AppImageFile
{
    /// <summary>An absolute path, as the AppImage runtime sets $APPIMAGE.</summary>
    public static bool IsUsable(string? appImage) =>
        appImage is { Length: > 1 } && appImage.StartsWith('/') && !appImage.EndsWith('/');

    /// <summary>
    /// Where the new file is written first: hidden, next to the AppImage, so
    /// the rename stays on one disk (a rename across disks isn't one step).
    /// </summary>
    public static string StagingPath(string appImage)
    {
        var folder = Path.GetDirectoryName(appImage) ?? "/";
        return Path.Combine(folder, "." + Path.GetFileName(appImage) + ".update");
    }

    /// <summary>
    /// Puts <paramref name="downloaded"/> (already checked against the signed
    /// SHA-256) in place of <paramref name="appImage"/>: copied next to it,
    /// given the old file's permissions (and always run permission for its
    /// owner), then renamed over it.
    /// </summary>
    public static void Replace(string downloaded, string appImage)
    {
        var staging = StagingPath(appImage);
        try
        {
            File.Copy(downloaded, staging, overwrite: true);
            if (!OperatingSystem.IsWindows())
            {
                var mode = File.Exists(appImage) ? File.GetUnixFileMode(appImage) : UnixFileMode.None;
                File.SetUnixFileMode(staging, mode | UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
            File.Move(staging, appImage, overwrite: true);
        }
        finally
        {
            // Gone already when the rename worked; a leftover from a failure is removed.
            try { File.Delete(staging); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }
}
