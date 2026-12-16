using DanStore.Core;
using DanStore.Core.Downloads;
using DanStore.Core.Platform;
using DanStore.Core.Settings;
using DanStore.Core.Sources;
using DanStore.Core.Sources.Catalog;
using DanStore.Core.Sources.Process;
using DanStore.Core.Store;

namespace DanStore.App.Services;

/// <summary>Builds every source for this OS, for the app and the command line alike.</summary>
public static class SourceHubFactory
{
    /// <param name="settings">Read each time a source's on/off is asked, so Settings changes apply at once.</param>
    public static SourceHub Create(AppPaths paths, AppSettings settings, IPlatform platform, Downloader downloader, TimeProvider? time = null)
    {
        var http = new HttpClient(StoreHttp.CreateHandler(), disposeHandler: true) { Timeout = TimeSpan.FromSeconds(60) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"DanStore/{AppInfo.VersionText}");
        var runner = new ProcessRunner();
        var finder = ExecutableFinder.ForThisComputer;
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        IInstallerRunner installer = HostOs.Current switch
        {
            OsKind.Windows => new WindowsInstallerRunner(platform, time),
            OsKind.MacOS => new MacInstallerRunner(runner),
            _ => new LinuxInstallerRunner(runner, finder, home),
        };
        // The maker's catalogue is used only when it carries the release key's signature.
        var feed = new CatalogFeed(http, Path.Combine(paths.Root, "Cache", "Catalog"), AppInfo.ReleaseKeys);
        var kavangi = new KavangiSource(feed, new DownloaderFetcher(downloader), installer, HostOs.Current, HostOs.Architecture, paths.DownloadsFor(settings));
        var registry = new SourceRegistry(DefaultSources.Create(kavangi, runner, finder, http), HostOs.Current, id => DefaultSources.IsOn(id, settings.Sources));
        return new SourceHub(registry, kavangi);
    }
}
