using DanStore.App.Platform;
using DanStore.Core;
using DanStore.Core.Platform;
using DanStore.Core.Settings;
using DanStore.Core.Sources.Process;

namespace DanStore.App.Services;

/// <summary>
/// DanStore replacing itself on Linux and macOS, once the new version is
/// downloaded and its SHA-256 matches the one in the signed release list:
///   AppImage   the new file is written next to the old one and renamed over it;
///   .deb       apt installs it, after the system asks for the password;
///   macOS      the new app is unpacked next to the old one and the two swapped.
/// Then the new version starts, waiting for this one to close. If anything
/// fails, the old version stays exactly as it was and the person is told,
/// in plain words, what to do.
/// </summary>
public sealed class UnixSelfUpdate(AppPaths paths)
{
    private static string Page => AppUpdater.DownloadPageHere;

    /// <summary>
    /// Says, before anything is downloaded, when this copy can't replace
    /// itself: a folder this account can't write to, a Mac app still on its
    /// disk image, a system without apt.
    /// </summary>
    public static void EnsureCanReplace(UpdatePackage package, string? processPath)
    {
        switch (package)
        {
            case UpdatePackage.AppImage:
                var appImage = AppImagePath();
                var folder = Path.GetDirectoryName(appImage) ?? "/";
                if (!CanWriteTo(folder))
                    throw new AppUpdateException($"DanStore can't save its update in {folder}, where it is kept. Download the new version from {Page} instead.");
                break;
            case UpdatePackage.Deb:
                if (UnixProcess.Find("pkexec") is null || UnixProcess.Find("apt-get") is null)
                    throw new AppUpdateException($"To update itself, DanStore needs apt and pkexec, which this system doesn't have. Download the new version from {Page} instead.");
                break;
            case UpdatePackage.MacApp:
                var bundle = MacBundle.Of(processPath) ?? throw new AppUpdateException($"Download the new version from {Page} instead.");
                if (MacBundle.RunsFromReadOnlyCopy(bundle))
                    throw new AppUpdateException("Drag DanStore into your Applications folder first, then open it from there to update it.");
                var parent = Path.GetDirectoryName(bundle) ?? "/Applications";
                if (!CanWriteTo(parent) || !CanWriteTo(Path.Combine(bundle, "Contents")))
                    throw new AppUpdateException($"DanStore can't replace itself in {parent} from this account. Download the new version from {Page} and drag it into Applications.");
                break;
            default:
                throw new AppUpdateException($"Download the new version from {Page}.");
        }
    }

    /// <summary>Puts the downloaded <paramref name="file"/> in place, then (unless <paramref name="background"/>) starts the new version.</summary>
    public async Task ApplyAsync(UpdatePackage package, AvailableRelease release, string file, bool background)
    {
        Log.Info($"Updating DanStore to {release.Version} from the {package} file");
        // Written down first, as on Windows: if DanStore closes and the new
        // version never opens, the next start says the update didn't happen.
        var note = paths.UpdateAttemptFile;
        UpdateAttempt.Record(note, AppInfo.Version, release.Version, DateTime.UtcNow);
        (string Program, IReadOnlyList<string> Arguments) start;
        try
        {
            start = package switch
            {
                UpdatePackage.AppImage => ReplaceAppImage(file),
                UpdatePackage.Deb => await InstallDebAsync(file).ConfigureAwait(false),
                UpdatePackage.MacApp => await ReplaceMacAppAsync(file).ConfigureAwait(false),
                _ => throw new AppUpdateException($"Download the new version from {Page}."),
            };
        }
        catch (Exception ex)
        {
            UpdateAttempt.Forget(note);
            Log.Error($"Couldn't update DanStore to {release.Version}", ex);
            if (ex is AppUpdateException) throw;
            throw new AppUpdateException("DanStore couldn't put its new version in place, so nothing changed. Try again.", ex);
        }
        Log.Info($"DanStore {release.Version} is in place.");
        if (background) return;
        if (!UnixProcess.StartDetached(start.Program, start.Arguments))
            Log.Warn($"DanStore {release.Version} is installed but didn't start; it opens next time.");
    }

    private static (string, IReadOnlyList<string>) ReplaceAppImage(string file)
    {
        var appImage = AppImagePath();
        AppImageFile.Replace(file, appImage);
        return (appImage, Relaunch.Arguments(Environment.ProcessId));
    }

    private static async Task<(string, IReadOnlyList<string>)> InstallDebAsync(string file)
    {
        var pkexec = UnixProcess.Find("pkexec");
        var apt = UnixProcess.Find("apt-get");
        if (pkexec is null || apt is null) throw new AppUpdateException($"To update itself, DanStore needs apt and pkexec. Download the new version from {Page} instead.");
        // pkexec asks for the password in the desktop's own window; apt then
        // installs exactly this file (a path, never a name it could look up).
        var result = await new ProcessRunner().RunAsync(new CommandSpec(pkexec, [apt, "install", "-y", Path.GetFullPath(file)]) { Timeout = TimeSpan.FromMinutes(20) }, null, CancellationToken.None).ConfigureAwait(false);
        if (result.ExitCode is 126 or 127) throw new AppUpdateException("The password wasn't given, so DanStore wasn't updated. Try again when you're ready.");
        if (!result.Succeeded)
        {
            Log.Warn($"apt-get install: {result.Error.Trim()}");
            throw new AppUpdateException($"DanStore's update couldn't be installed (apt stopped with code {result.ExitCode}). Try again, or download it from {Page}.");
        }
        // dpkg put the new program where this one was.
        return (Path.Combine(SelfInstall.DebFolder, "DanStore"), Relaunch.Arguments(Environment.ProcessId));
    }

    private static async Task<(string, IReadOnlyList<string>)> ReplaceMacAppAsync(string file)
    {
        var bundle = MacBundle.Of(Environment.ProcessPath) ?? throw new AppUpdateException($"Download the new version from {Page} instead.");
        var id = Guid.NewGuid().ToString("N")[..8];
        var staging = MacBundle.StagingFolder(bundle, id);
        Directory.CreateDirectory(staging);
        try
        {
            // ditto unpacks it as Finder would: permissions, the code signature and all.
            var unzip = await new ProcessRunner().RunAsync(new CommandSpec("/usr/bin/ditto", ["-x", "-k", file, staging]) { Timeout = TimeSpan.FromMinutes(5) }, null, CancellationToken.None).ConfigureAwait(false);
            if (!unzip.Succeeded) throw new AppUpdateException("DanStore couldn't unpack its update. Check there's free space and try again.");
            var staged = Directory.EnumerateDirectories(staging, "*.app").FirstOrDefault();
            if (staged is null || !File.Exists(Path.Combine(staged, "Contents", "MacOS", "DanStore")))
                throw new AppUpdateException($"DanStore's update didn't have the app in it. Download the new version from {Page} instead.");
            MacBundle.Swap(staged, bundle, MacBundle.OldPath(bundle, id));
        }
        finally
        {
            try { Directory.Delete(staging, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        // A new copy even though this one is still open: it waits for this one to close.
        return ("/usr/bin/open", ["-n", bundle, "--args", .. Relaunch.Arguments(Environment.ProcessId)]);
    }

    private static string AppImagePath() =>
        Environment.GetEnvironmentVariable("APPIMAGE") is { } appImage && AppImageFile.IsUsable(appImage)
            ? appImage
            : throw new AppUpdateException($"Download the new version from {Page} instead.");

    /// <summary>Whether this account can make a file in <paramref name="folder"/> (tried, not guessed from permissions).</summary>
    public static bool CanWriteTo(string folder)
    {
        var probe = Path.Combine(folder, $".danstore-write-test-{Guid.NewGuid():N}");
        try
        {
            using (File.Create(probe, 1, FileOptions.DeleteOnClose)) { }
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
