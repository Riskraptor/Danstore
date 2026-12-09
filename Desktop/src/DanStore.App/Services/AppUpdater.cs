using System.Diagnostics;
using DanStore.Core;
using DanStore.Core.Downloads;

namespace DanStore.App.Services;

/// <summary>Keeps DanStore itself current, from the release list on the website.</summary>
public sealed class AppUpdater(AppServices services)
{
    /// <summary>Installed with the setup program (it leaves its uninstaller next to the app).</summary>
    public static bool IsInstalledCopy => OperatingSystem.IsWindows() && File.Exists(Path.Combine(AppContext.BaseDirectory, "unins000.exe"));

    public Task<AvailableRelease?> CheckAsync(CancellationToken ct) =>
        SelfUpdate.CheckAsync(services.Http, services.Platform.SystemArchitecture, ct);

    /// <summary>
    /// Downloads and verifies the new setup, then runs it quietly; it closes
    /// DanStore, replaces it, and starts the new version. With
    /// <paramref name="background"/> (nobody at the window: the update
    /// schedule's run) nothing shows at all and DanStore isn't started again.
    /// </summary>
    public async Task<bool> InstallAsync(AvailableRelease release, IProgress<DownloadProgress>? progress, CancellationToken ct, bool background = false)
    {
        if (!IsInstalledCopy)
        {
            services.Platform.OpenUri(AppInfo.Website + "/windows");
            return false;
        }
        var folder = Path.Combine(Path.GetTempPath(), "DanStoreUpdate");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, $"DanStore-{release.Version}-setup.exe");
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
            throw new DanStore.Core.Store.StoreServiceException($"The new version isn't signed by {publisher}, who signed this copy of DanStore, so DanStore won't install it.");
        }
#endif
        Log.Info($"Starting DanStore {release.Version} setup");
        var arguments = background
            ? "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /CLOSEAPPLICATIONS /UPDATE=1 /BACKGROUND=1"
            : "/SILENT /SUPPRESSMSGBOXES /NORESTART /CLOSEAPPLICATIONS /UPDATE=1";
        Process.Start(new ProcessStartInfo(path, arguments)
        {
            UseShellExecute = true,
        });
        return true;
    }
}
