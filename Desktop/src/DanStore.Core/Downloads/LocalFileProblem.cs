namespace DanStore.Core.Downloads;

/// <summary>What on this PC stopped a file from being saved, moved or opened.</summary>
public enum LocalFileKind
{
    /// <summary>Not a problem with files on this PC (a network failure, a bug).</summary>
    None,
    /// <summary>Another program has the file open, often antivirus checking it.</summary>
    Locked,
    /// <summary>Windows doesn't let DanStore write there.</summary>
    AccessDenied,
    /// <summary>The folder or its drive is gone (a USB drive taken out).</summary>
    FolderMissing,
    /// <summary>The drive is full.</summary>
    DiskFull,
}

/// <summary>Where the folder a file went to was chosen, so a message can say where to choose another.</summary>
public enum FolderChoice
{
    /// <summary>Settings' "Download folder".</summary>
    Settings,
    /// <summary>"Download the app's files…" on the app's page.</summary>
    AppPage,
    /// <summary>A folder of DanStore's own the user doesn't choose (where its own update goes).</summary>
    None,
}

/// <summary>
/// Says in plain words why a file on this PC couldn't be saved, moved or
/// opened, told by the Windows error behind it rather than its wording: a
/// file another program holds, a folder DanStore may not write to, a folder
/// or drive that's gone, a full drive. Anything else isn't a problem with
/// files here and is left to the caller.
/// </summary>
public static class LocalFileProblem
{
    private const int SharingViolation = unchecked((int)0x80070020);
    private const int LockViolation = unchecked((int)0x80070021);
    private const int AccessDenied = unchecked((int)0x80070005);
    private const int PathNotFound = unchecked((int)0x80070003);
    private const int InvalidDrive = unchecked((int)0x8007000F);
    private const int NotReady = unchecked((int)0x80070015);
    private const int DiskFull = unchecked((int)0x80070070);
    private const int HandleDiskFull = unchecked((int)0x80070027);
    /// <summary>Elsewhere than Windows, a file another program has locked comes back as the error number EWOULDBLOCK.</summary>
    private static readonly int WouldBlock = OperatingSystem.IsMacOS() ? 35 : 11;

    public const string Locked = "Another program is using the downloaded file. It's often antivirus checking it. Wait a moment, then try again.";

    /// <summary>Windows Security (SmartScreen or Defender) refused to start a downloaded installer: Windows error 225.</summary>
    public const string InstallerBlocked = "Windows Security blocked this installer as unsafe. DanStore didn't run it.";

    /// <summary>The installer was downloaded and checked, then disappeared before it ran.</summary>
    public const string InstallerGone = "The downloaded installer is gone. Antivirus may have removed it. Try again to get a fresh copy.";

    /// <summary>
    /// For anything DanStore didn't expect: the full error goes to the log, and this to the user.
    /// Its line reads "Something went wrong. Try again."; the rest is under Details, next to
    /// "Report this problem", which sends the log with the report.
    /// </summary>
    public const string Unexpected = "Something went wrong. Try again. " + KeepsHappening;

    /// <summary>The end of <see cref="Unexpected"/>: it points at the button under the line's Details.</summary>
    public const string KeepsHappening = "If it keeps happening, select Report this problem.";

    /// <summary><see cref="KeepsHappening"/> in a console, which has no such button (and whose jobs have no Downloads line).</summary>
    public const string KeepsHappeningInConsole = "If it keeps happening, open DanStore and use Report a problem in Settings.";

    /// <summary>
    /// Why Windows wouldn't start a program (an installer, an uninstaller),
    /// from its error: Windows Security refusing it as unsafe (225), the file
    /// not found (2, 3; whoever downloaded it can say more, see
    /// InstallManager), or another, by number only: Windows' own words name
    /// paths and working folders, and go to the log.
    /// </summary>
    public static string InstallerWontStart(string fileName, int error) => error switch
    {
        225 => InstallerBlocked,
        2 or 3 => $"Windows couldn't find {NameOf(fileName)} to start it.",
        _ => $"Windows wouldn't start {NameOf(fileName)} (error {error}). Try again.",
    };

    /// <summary>The file's own name, whichever way its folders are written.</summary>
    private static string NameOf(string path) => path[(path.LastIndexOfAny(['\\', '/']) + 1)..];

    /// <summary>Which local file problem stopped it, looking through the errors it was wrapped in.</summary>
    public static LocalFileKind Classify(Exception? ex)
    {
        for (var depth = 0; ex is not null && depth < 5; ex = ex.InnerException, depth++)
        {
            var kind = ex switch
            {
                UnauthorizedAccessException => LocalFileKind.AccessDenied,
                DirectoryNotFoundException or DriveNotFoundException => LocalFileKind.FolderMissing,
                IOException io => io.HResult switch
                {
                    SharingViolation or LockViolation => LocalFileKind.Locked,
                    var other when other == WouldBlock && !OperatingSystem.IsWindows() => LocalFileKind.Locked,
                    AccessDenied => LocalFileKind.AccessDenied,
                    PathNotFound or InvalidDrive or NotReady => LocalFileKind.FolderMissing,
                    DiskFull or HandleDiskFull => LocalFileKind.DiskFull,
                    _ => LocalFileKind.None,
                },
                _ => LocalFileKind.None,
            };
            if (kind != LocalFileKind.None) return kind;
        }
        return LocalFileKind.None;
    }

    /// <summary>A problem with files on this PC, not with the network.</summary>
    public static bool IsLocal(Exception? ex) => Classify(ex) != LocalFileKind.None;

    /// <summary>
    /// What to tell the user when saving to <paramref name="folder"/> failed
    /// for a reason on this PC, with what to do next; null when it wasn't
    /// one (a network failure, a bug), for the caller to explain.
    /// </summary>
    public static string? Describe(Exception ex, string folder, FolderChoice choice = FolderChoice.Settings) => Classify(ex) switch
    {
        LocalFileKind.Locked => Locked,
        LocalFileKind.AccessDenied => choice switch
        {
            FolderChoice.Settings => $"Can't save to the download folder. DanStore isn't allowed to save to {folder}. Choose another download folder in Settings, then try again.",
            FolderChoice.AppPage => $"Can't save to that folder. DanStore isn't allowed to save to {folder}. Choose another folder with \"Download the app's files\" on the app's page.",
            _ => $"Can't save to that folder. DanStore isn't allowed to save to {folder}. Check that your account may save files there, then try again.",
        },
        LocalFileKind.FolderMissing => choice switch
        {
            FolderChoice.Settings => $"The download folder is missing. DanStore can't find {folder}. If it was on a drive that was removed, reconnect it or choose another folder in Settings.",
            FolderChoice.AppPage => $"That folder is missing. DanStore can't find {folder}. If it was on a drive that was removed, reconnect it or choose another folder with \"Download the app's files\" on the app's page.",
            _ => $"That folder is missing. DanStore can't find {folder}. Try again in a moment.",
        },
        LocalFileKind.DiskFull => $"There isn't enough free space on {DriveOf(folder)}. Free up some space, then try again.",
        _ => null,
    };

    /// <summary>"drive C:", or "the drive" when the folder has no drive letter (a network share).</summary>
    public static string DriveOf(string path)
    {
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(path))?.TrimEnd('\\', '/');
            return root is { Length: 2 } && root[1] == ':' ? $"drive {char.ToUpperInvariant(root[0])}:" : "the drive";
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return "the drive";
        }
    }
}
