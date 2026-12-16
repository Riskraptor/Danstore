using Avalonia.Threading;
using DanStore.App.Platform;
using DanStore.App.ViewModels;
using DanStore.Core;
using DanStore.Core.Downloads;
using DanStore.Core.Feedback;
using DanStore.Core.Jobs;
using DanStore.Core.Library;
using DanStore.Core.Packages;
using DanStore.Core.Platform;
using DanStore.Core.Settings;
using DanStore.Core.Store;
using DanStore.Core.Sources;
using DanStore.Core.Sources.Catalog;
using DanStore.Core.Sources.Process;

namespace DanStore.App.Services;

/// <summary>Everything the app shares, created once at start-up.</summary>
public sealed class AppServices : IDisposable
{
    private static AppServices? _current;

    public static AppServices Current => _current ?? throw new InvalidOperationException("Services aren't ready yet.");

    /// <summary>The services once they're made; null before (a control shown on its own, in a designer).</summary>
    internal static AppServices? CurrentOrNull => _current;

    /// <param name="desktop">The desktop integration; a given (test) platform gets the simulated one, so tests never touch the real system.</param>
    /// <param name="http">The Store connection; tests pass one with a fake server behind it.</param>
    /// <param name="time">The clock for waits counted in hours and days (saved reports); tests pass one they move.</param>
    public AppServices(AppPaths paths, IPlatform? platform = null, IDesktop? desktop = null, StoreHttp? http = null, TimeProvider? time = null, SourceHub? sources = null)
    {
        Paths = paths;
        Time = time ?? TimeProvider.System;
        Log.Initialize(paths.LogFile);
        Settings = JsonFile.LoadSettings(paths);
        Desktop = desktop ?? (platform is null ? CreateDesktop() : new SimulatedDesktop());
        Platform = platform ?? CreatePlatform(paths);
        Http = http ?? new StoreHttp();
        Store = new StoreService(Http, Platform, () => string.IsNullOrWhiteSpace(Settings.Market)
            ? StoreMarket.FromSystem()
            : StoreMarket.Parse(Settings.Market, StoreMarket.FromSystem().Language), paths.Fe3SessionFile)
        {
            Cache = new ResponseCache(Path.Combine(paths.Root, "Cache", "Store")),
        };
        Details = new DetailsCache(Store.GetDetailsAsync);
        Downloader = new Downloader { Internet = Internet };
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
        // Reports go to the DanStore site only, over the same connection as the Store's.
        // Not the Store client's 45 s limit: the report's own 70 s is the one in charge.
        FeedbackClient = new FeedbackClient(Http.UntimedClient);
        FeedbackOutbox = new FeedbackOutbox(Path.Combine(paths.Root, "feedback-outbox.json"), FeedbackClient, Time);
        State = new InstalledState(this);
        // The other sources (winget, Scoop, Homebrew, the maker's apps…): built
        // for the real app; previews and tests that inject a platform pass their own, or none.
        var hub = sources ?? (platform is null ? CreateSources(paths) : null);
        if (hub is not null)
        {
            Sources = new SourceState(hub, Post);
            Installs.RunPackage = hub.RunAsync;
            Installs.PackageFinished += (_, _) => _ = Sources.RefreshAsync();
        }
        _current = this;
        _ = Task.Run(Images.Trim);
        Log.Info($"DanStore {AppInfo.VersionText} on {Platform.OsDescription}");
    }

    public AppPaths Paths { get; }

    /// <summary>The clock for waits counted in hours and days (see the constructor).</summary>
    public TimeProvider Time { get; }
    public AppSettings Settings { get; }
    public IPlatform Platform { get; }
    public IDesktop Desktop { get; }

    /// <summary>Windows is shutting down or signing out: close quickly and never hold it up.</summary>
    public bool WindowsIsShuttingDown { get; set; }
    public StoreHttp Http { get; }
    public StoreService Store { get; }
    public Downloader Downloader { get; }
    public LibraryStore Library { get; }
    public InstallManager Installs { get; }
    public UpdateChecker Updates { get; }
    /// <summary>Pictures: icons, screenshots, banners (tests put one with a pretend picture server here).</summary>
    public ImageLoader Images { get; internal set; }
    public InstalledState State { get; }

    /// <summary>The other sources and what they say is installed; null where they aren't used (most previews and tests).</summary>
    public SourceState? Sources { get; }

    /// <summary>Sends reports and suggestions, and keeps the ones that can't go yet (see MainViewModel.OpenFeedback).</summary>
    public FeedbackOutbox FeedbackOutbox { get; }

    /// <summary>What <see cref="FeedbackOutbox"/> sends with.</summary>
    internal FeedbackClient FeedbackClient { get; }

    /// <summary>App pages fetched a moment ago or being fetched now (search results and hovers prefetch).</summary>
    public DetailsCache Details { get; }

    /// <summary>Says when the network comes back, so pages that failed try again.</summary>
    public Connectivity Connectivity { get; } = new();

    /// <summary>Whether Windows says the PC is online: downloads and installs wait for it instead of failing.</summary>
    public InternetState Internet { get; } = new();

    private HomeFeed? _homeFeed;

    /// <summary>
    /// Starts reading Home's saved copy and fetching a fresh one. Called at
    /// start-up before the window is set up, so both are ready sooner.
    /// </summary>
    public void StartHomeFeed() => _homeFeed ??= new HomeFeed(Store, CancellationToken.None);

    /// <summary>The feed <see cref="StartHomeFeed"/> began, once (Home's first load uses it).</summary>
    public HomeFeed? TakeHomeFeed() => Interlocked.Exchange(ref _homeFeed, null);

    public void SaveSettings() => JsonFile.SaveSettings(Paths, Settings);

    public void ApplyDownloadSettings()
    {
        Downloader.Connections = Math.Clamp(Settings.ConnectionsPerDownload, 1, 16);
        Downloader.SpeedLimit = Math.Max(0, Settings.SpeedLimitKBps) * 1024L;
    }

    /// <summary>Every source for this OS, with the maker's catalogue checked against the release key.</summary>
    private SourceHub CreateSources(AppPaths paths)
    {
        var http = new HttpClient(StoreHttp.CreateHandler(), disposeHandler: true) { Timeout = TimeSpan.FromSeconds(60) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"DanStore/{AppInfo.VersionText}");
        var runner = new ProcessRunner();
        var finder = ExecutableFinder.ForThisComputer;
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        IInstallerRunner installer = HostOs.Current switch
        {
            OsKind.Windows => new WindowsInstallerRunner(Platform, Time),
            OsKind.MacOS => new MacInstallerRunner(runner),
            _ => new LinuxInstallerRunner(runner, finder, home),
        };
        var feed = new CatalogFeed(http, Path.Combine(paths.Root, "Cache", "Catalog"), AppInfo.ReleaseKeys);
        var kavangi = new KavangiSource(feed, new DownloaderFetcher(Downloader), installer, HostOs.Current, HostOs.Architecture, paths.DownloadsFor(Settings));
        var registry = new SourceRegistry(DefaultSources.Create(kavangi, runner, finder, http), HostOs.Current, id => DefaultSources.IsOn(id, Settings.Sources));
        return new SourceHub(registry, kavangi);
    }

    private static IPlatform CreatePlatform(AppPaths paths)
    {
#if WINDOWS
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 17763)) return new WindowsPlatform(Path.Combine(paths.Root, "Cache", "Icons"));
#endif
        return new SimulatedPlatform();
    }

    private static IDesktop CreateDesktop()
    {
#if WINDOWS
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 17763)) return new WindowsDesktop();
#endif
        return new SimulatedDesktop();
    }

    /// <summary>
    /// With "Finish unfinished downloads when I sign in" on and work left
    /// that carries on at the next start, DanStore starts (hidden) at sign-in;
    /// otherwise the entry is removed.
    /// </summary>
    public void UpdateSignInStart()
    {
        if (Environment.ProcessPath is not { } exe || Paths.SideBySide) return;
        SignInStart.Update(Desktop.SignIn, Settings.FinishAtSignIn, Installs.Jobs.Any(BackgroundWork.ResumesOnStart), exe);
    }

    /// <summary>
    /// At start-up in the window (not the command line or a hidden run):
    /// removes download folders no line on the Downloads page refers to that
    /// haven't changed for a week, and setups of DanStore's earlier updates.
    /// Call on the UI thread once the queue is back; the files go on another.
    /// </summary>
    public Task CleanUpLeftoversAsync()
    {
        var jobs = Installs.Jobs.ToList();
        var ids = jobs.Select(j => j.ProductId).OfType<string>().ToList();
        var folders = jobs.SelectMany(j => new[] { j.Request.TargetFolder, j.OutputFolder }).OfType<string>().ToList();
        var downloads = Paths.DownloadsFor(Settings);
        var keepInstallers = Settings.KeepInstallers;
        return Task.Run(() =>
        {
            try
            {
                DownloadLeftovers.Clean(downloads, ids, folders, keepInstallers, DateTime.UtcNow);
                AppUpdater.CleanOldSetups();
            }
            catch (Exception ex)
            {
                Log.Error("Couldn't clean up old downloads", ex);
            }
        });
    }

    private readonly object _scheduleLock = new();

    /// <summary>Apps are kept up to date while DanStore is closed: updates are both looked for and installed automatically.</summary>
    public bool UpdatesWhileClosed => Settings.CheckUpdatesAutomatically && Settings.InstallUpdatesAutomatically;

    /// <summary>
    /// Adds the task that keeps apps up to date while DanStore is closed, or
    /// removes it, to match the settings. It asks Task Scheduler, so call it
    /// off the UI thread.
    /// </summary>
    public void SyncUpdateSchedule()
    {
        if (Environment.ProcessPath is not { } exe || Paths.SideBySide) return;
        lock (_scheduleLock) UpdateSchedule.Update(Desktop.Schedule, UpdatesWhileClosed, exe);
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
            // Windows gives a closing app only a few seconds; pausing keeps the bytes either way.
            Installs.Shutdown(WindowsIsShuttingDown ? TimeSpan.FromSeconds(1) : TimeSpan.FromSeconds(3));
        }
        catch (Exception ex)
        {
            Log.Error("Couldn't stop the downloads cleanly", ex);
        }
        try
        {
            UpdateSignInStart();
        }
        catch (Exception ex)
        {
            Log.Error("Couldn't update the sign-in start", ex);
        }
        FeedbackOutbox.Dispose();
        Desktop.Dispose();
        Installs.Slicer?.Dispose();
        Connectivity.Dispose();
        Downloader.Dispose();
        Http.Dispose();
    }
}
