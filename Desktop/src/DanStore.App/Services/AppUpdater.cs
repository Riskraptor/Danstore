using System.ComponentModel;
using System.Diagnostics;
using DanStore.App.Platform;
using DanStore.Core;
using DanStore.Core.Downloads;
using DanStore.Core.Platform;
using DanStore.Core.Settings;
using DanStore.Core.Sources;

namespace DanStore.App.Services;

/// <summary>DanStore's own update couldn't go ahead; the message says why and what to do.</summary>
public sealed class AppUpdateException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Keeps DanStore itself current, from its own OS's signed release list on
/// the website: on Windows through its setup program, on Linux and macOS by
/// replacing its own files (see <see cref="UnixSelfUpdate"/>).
/// </summary>
public sealed class AppUpdater(AppServices services)
{
    /// <summary>How this copy was installed, so what it updates itself from (fixed while it runs).</summary>
    public static UpdatePackage Package { get; } =
        SelfInstall.Detect(BuildTarget.Os, Environment.GetEnvironmentVariable("APPIMAGE"), Environment.ProcessPath, File.Exists);

    /// <summary>
    /// A copy that can replace itself: on Windows, installed with the setup
    /// program (it leaves its uninstaller next to the app); on Linux, the
    /// AppImage or the .deb; on macOS, the app. Others (a portable zip, the
    /// .tar.gz) get the download page.
    /// </summary>
    public static bool IsInstalledCopy => BuildTarget.Os == OsKind.Windows
        ? OperatingSystem.IsWindows() && File.Exists(Path.Combine(AppContext.BaseDirectory, "unins000.exe"))
        : Package is UpdatePackage.AppImage or UpdatePackage.Deb or UpdatePackage.MacApp;

    /// <summary>A copy that can update itself with nobody there: not the .deb, whose update asks for a password.</summary>
    public static bool UpdatesUnattended => IsInstalledCopy && Package != UpdatePackage.Deb;

    /// <summary>Where the new setup is downloaded: the temporary folder, cleaned at start-up (see <see cref="CleanOldSetups"/>).</summary>
    public static string SetupFolder => Path.Combine(Path.GetTempPath(), "DanStoreUpdate");

    /// <summary>Where to download DanStore for Windows by hand when its setup won't start.</summary>
    public const string DownloadPage = "danstore.kavangi.co.ke/windows";

    /// <summary>Where to download this OS's DanStore by hand.</summary>
    public static string DownloadPageHere => AppInfo.DownloadPageFor(BuildTarget.Os);

    public const string SetupWontStart = "Windows wouldn't start DanStore's setup. You can download it from " + DownloadPage + " instead.";

    /// <summary>Starts the setup; replaceable in tests, which never start one.</summary>
    internal Func<ProcessStartInfo, Process?> StartProcess { get; set; } = Process.Start;

    public Task<AvailableRelease?> CheckAsync(CancellationToken ct) =>
        SelfUpdate.CheckAsync(services.Http, Package, services.Platform.SystemArchitecture, ct);

    /// <summary>
    /// Downloads and verifies the new version, then installs it; Windows'
    /// setup closes DanStore, replaces it, and starts the new version (Linux
    /// and macOS do the same themselves). With <paramref name="background"/>
    /// (nobody at the window: the update schedule's run) nothing shows at all
    /// and DanStore isn't started again.
    /// </summary>
    public async Task<bool> InstallAsync(AvailableRelease release, IProgress<DownloadProgress>? progress, CancellationToken ct, bool background = false)
    {
        if (await DownloadAsync(release, progress, ct) is not { } setup) return false;
        await StartSetupAsync(release, setup, background);
        return true;
    }

    /// <summary>
    /// Downloads the new version and checks it (the SHA-256 the signed release
    /// list gives, and on Windows the publisher's signature); null when this
    /// copy can't replace itself, which gets the download page instead.
    /// </summary>
    public async Task<string?> DownloadAsync(AvailableRelease release, IProgress<DownloadProgress>? progress, CancellationToken ct)
    {
        if (!IsInstalledCopy)
        {
            services.Platform.OpenUri("https://" + DownloadPageHere);
            return null;
        }
        // Said before a byte is downloaded: an app in a folder it can't write to, say.
        if (BuildTarget.IsLinuxOrMac) UnixSelfUpdate.EnsureCanReplace(Package, Environment.ProcessPath);
        var folder = SetupFolder;
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, DownloadName(release.Version, Package));
        await services.Downloader.DownloadAsync(new DownloadRequest(new Uri(release.File.Url), path)
        {
            ExpectedSize = release.File.Size > 0 ? release.File.Size : null,
            Sha256 = release.File.Sha256,
        }, progress, ct);
#if WINDOWS
        // Once DanStore is code-signed, it only runs a setup signed by the same
        // publisher: a check on top of the release key and SHA-256 above.
        var publisher = Platform.Authenticode.SignerOf(Environment.ProcessPath);
        if (!SelfUpdate.AcceptsPublisher(publisher, Platform.Authenticode.SignerOf(path)))
        {
            File.Delete(path);
            throw new DanStore.Core.Store.StoreServiceException($"DanStore didn't install the new version. It isn't signed by {publisher}, who signed this copy of DanStore.");
        }
#endif
        return path;
    }

    /// <summary>The downloaded file's name: what it is, so a leftover in the temporary folder explains itself.</summary>
    public static string DownloadName(Version version, UpdatePackage package) => package switch
    {
        UpdatePackage.AppImage => $"DanStore-{version}.AppImage",
        UpdatePackage.Deb => $"DanStore-{version}.deb",
        UpdatePackage.MacApp => $"DanStore-{version}-app.zip",
        _ => $"DanStore-{version}-setup.exe",
    };

    /// <summary>
    /// Installs the downloaded, checked update: on Windows starts its setup
    /// (see <see cref="StartSetup"/>); on Linux and macOS puts the new version
    /// in place and starts it, so the caller only has to close DanStore. A
    /// failure is an <see cref="AppUpdateException"/> in plain words, and the
    /// old version is left as it was.
    /// </summary>
    public Task StartSetupAsync(AvailableRelease release, string setup, bool background)
    {
        if (BuildTarget.IsLinuxOrMac) return new UnixSelfUpdate(services.Paths).ApplyAsync(Package, release, setup, background);
        StartSetup(release, setup, background);
        return Task.CompletedTask;
    }

    /// <summary>
    /// Starts the downloaded setup. The update is written down first, so if
    /// the setup closes DanStore and then stops, the next start says so
    /// (see <see cref="UpdateAttempt"/>). A setup Windows won't start is said
    /// in plain words, and DanStore stays open.
    /// </summary>
    public void StartSetup(AvailableRelease release, string setup, bool background)
    {
        Log.Info($"Starting DanStore {release.Version} setup");
        var arguments = background
            ? "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /CLOSEAPPLICATIONS /UPDATE=1 /BACKGROUND=1"
            : "/SILENT /SUPPRESSMSGBOXES /NORESTART /CLOSEAPPLICATIONS /UPDATE=1";
        var note = services.Paths.UpdateAttemptFile;
        UpdateAttempt.Record(note, AppInfo.Version, release.Version, DateTime.UtcNow);
        try
        {
            // No process back (the shell handed it on) still means it started, as before.
            using var process = StartProcess(new ProcessStartInfo(setup, arguments)
            {
                UseShellExecute = true,
            });
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            UpdateAttempt.Forget(note);
            Log.Error($"Couldn't start DanStore {release.Version} setup", ex);
            throw new AppUpdateException(SetupWontStart, ex);
        }
    }

    /// <summary>
    /// What DanStore's setup holds while it runs (SetupMutex in
    /// installer/DanStore.iss). The setup opens DanStore again just before it
    /// closes, and someone may open it by hand halfway: either way, what the
    /// update did is only known once the setup is done.
    /// </summary>
    public const string SetupMutexName = "DanStoreSetup";

    /// <summary>Whether DanStore's setup is running now.</summary>
    public static bool SetupIsRunning()
    {
        try
        {
            if (!Mutex.TryOpenExisting(SetupMutexName, out var mutex)) return false;
            mutex.Dispose();
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            // There, just not ours to open.
            return true;
        }
        catch (Exception ex) when (ex is IOException or WaitHandleCannotBeOpenedException or PlatformNotSupportedException)
        {
            return false;
        }
    }

    /// <summary>Setups of earlier updates: gone at start-up (one still running stays).</summary>
    public static void CleanOldSetups() => DownloadLeftovers.CleanOldFiles(SetupFolder, DateTime.UtcNow, TimeSpan.FromHours(1));
}
