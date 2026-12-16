using DanStore.Core.Sources;

namespace DanStore.Core.Platform;

/// <summary>
/// How this copy of DanStore was installed on Linux and macOS, which decides
/// how it updates itself (see <see cref="UpdatePackage"/>). Read from where it
/// runs, never from a note it could get wrong.
/// </summary>
public static class SelfInstall
{
    /// <summary>Where the .deb puts DanStore.</summary>
    public const string DebFolder = "/opt/danstore";

    /// <summary>The package name the .deb installs as.</summary>
    public const string DebPackage = "danstore";

    /// <param name="appImage">$APPIMAGE: the AppImage file this copy runs from, set by the AppImage's own runtime.</param>
    /// <param name="processPath">The running program.</param>
    /// <param name="fileExists">Whether a file is there (dpkg's list of the package's files).</param>
    public static UpdatePackage Detect(OsKind os, string? appImage, string? processPath, Func<string, bool> fileExists)
    {
        switch (os)
        {
            case OsKind.Windows:
                return UpdatePackage.WindowsSetup;
            case OsKind.MacOS:
                // Only an app bundle can be swapped for the new one; a bare
                // program (run from a terminal) is updated by hand.
                return MacBundle.Of(processPath) is not null ? UpdatePackage.MacApp : UpdatePackage.Tarball;
            default:
                if (AppImageFile.IsUsable(appImage) && fileExists(appImage!)) return UpdatePackage.AppImage;
                if (processPath is not null && processPath.StartsWith(DebFolder + "/", StringComparison.Ordinal) && InstalledByDpkg(fileExists))
                    return UpdatePackage.Deb;
                return UpdatePackage.Tarball;
        }
    }

    /// <summary>dpkg knows the package: its file list is there (named with the processor on some systems).</summary>
    private static bool InstalledByDpkg(Func<string, bool> fileExists) =>
        fileExists($"/var/lib/dpkg/info/{DebPackage}.list")
        || fileExists($"/var/lib/dpkg/info/{DebPackage}:amd64.list")
        || fileExists($"/var/lib/dpkg/info/{DebPackage}:arm64.list");

    /// <summary>
    /// The program to start this copy again: the AppImage file itself rather
    /// than the program inside it (that one is in a folder that goes away when
    /// DanStore closes); otherwise the running program.
    /// </summary>
    public static string? LaunchPath(string? appImage, string? processPath) =>
        AppImageFile.IsUsable(appImage) ? appImage : processPath;
}
