using Avalonia.Threading;
using DanStore.App.Platform;
using DanStore.Core;
using DanStore.Core.Downloads;
using DanStore.Core.Jobs;
using DanStore.Core.Library;
using DanStore.Core.Packages;
using DanStore.Core.Platform;
using DanStore.Core.Settings;
using DanStore.Core.Store;

namespace DanStore.App.Services;

/// <summary>Everything the app shares, created once at start-up.</summary>
public sealed class AppServices : IDisposable
{
    private static AppServices? _current;

    public static AppServices Current => _current ?? throw new InvalidOperationException("Services aren't ready yet.");

    public AppServices(AppPaths paths, IPlatform? platform = null)
    {
        Paths = paths;
        Log.Initialize(paths.LogFile);
        Settings = JsonFile.LoadSettings(paths);
        Platform = platform ?? CreatePlatform(paths);
        Http = new StoreHttp();
        Store = new StoreService(Http, Platform, () => string.IsNullOrWhiteSpace(Settings.Market)
            ? StoreMarket.FromSystem()
            : StoreMarket.Parse(Settings.Market, StoreMarket.FromSystem().Language));
        Downloader = new Downloader();
        ApplyDownloadSettings();
        Library = new LibraryStore(paths);
        var device = DeviceFor(Platform);
        Installs = new InstallManager(Store, Platform, Downloader, Library, () => Settings, paths, Post)
        {
            // Bundles are taken apart only where Windows installs the parts (not in the simulated platform).
            Slicer = device is null ? null : new BundleSlicer(),
            Device = device,
        };
        Updates = new UpdateChecker(Store, Platform, Library);
        Images = new ImageLoader(paths.ImageCache);
        State = new InstalledState(this);
        _current = this;
        _ = Task.Run(Images.Trim);
        Log.Info($"DanStore {AppInfo.VersionText} on {Platform.OsDescription}");
    }

    public AppPaths Paths { get; }
    public AppSettings Settings { get; }
    public IPlatform Platform { get; }
    public StoreHttp Http { get; }
    public StoreService Store { get; }
    public Downloader Downloader { get; }
    public LibraryStore Library { get; }
    public InstallManager Installs { get; }
    public UpdateChecker Updates { get; }
    public ImageLoader Images { get; }
    public InstalledState State { get; }

    public void SaveSettings() => JsonFile.SaveSettings(Paths, Settings);

    public void ApplyDownloadSettings()
    {
        Downloader.Connections = Math.Clamp(Settings.ConnectionsPerDownload, 1, 16);
        Downloader.SpeedLimit = Math.Max(0, Settings.SpeedLimitKBps) * 1024L;
    }

    private static IPlatform CreatePlatform(AppPaths paths)
    {
#if WINDOWS
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 17763)) return new WindowsPlatform(Path.Combine(paths.Root, "Cache", "Icons"));
#endif
        return new SimulatedPlatform();
    }

    /// <summary>This PC's processor, display scales and languages, read each time a bundle is planned.</summary>
    internal static Func<DeviceProfile>? DeviceFor(IPlatform platform)
    {
#if WINDOWS
        if (platform is WindowsPlatform windows) return () => WindowsDevice.Read(windows.SystemArchitecture, windows.OsVersion);
#endif
        return null;
    }

    /// <summary>Runs on the UI thread (now, if already there).</summary>
    public static void Post(Action action)
    {
        if (Dispatcher.UIThread.CheckAccess()) action();
        else Dispatcher.UIThread.Post(action);
    }

    public void Dispose()
    {
        try
        {
            Installs.Shutdown(TimeSpan.FromSeconds(3));
        }
        catch (Exception ex)
        {
            Log.Error("Couldn't stop the downloads cleanly", ex);
        }
        Installs.Slicer?.Dispose();
        Downloader.Dispose();
        Http.Dispose();
    }
}
