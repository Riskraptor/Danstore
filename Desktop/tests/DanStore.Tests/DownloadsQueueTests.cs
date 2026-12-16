using System.Collections.Concurrent;
using System.Net;
using DanStore.Core;
using DanStore.Core.Downloads;
using DanStore.Core.Jobs;
using DanStore.Core.Library;
using DanStore.Core.Platform;
using DanStore.Core.Serialization;
using DanStore.Core.Settings;
using DanStore.Core.Store;

namespace DanStore.Tests;

/// <summary>
/// The Downloads page's list: one line per app (as the Microsoft Store shows),
/// a line of waiting downloads the user can reorder (which the Microsoft Store
/// can't), and honest words while an app's own installer runs and after it stops.
/// </summary>
[Collection(LogCollection)]
public sealed class DownloadsQueueTests : IDisposable
{
    /// <summary>Tests that read the log they point DanStore's log at: one at a time, so none points it elsewhere meanwhile.</summary>
    internal const string LogCollection = "Installer log";

    private const string VsCode = "XP9KHM4BK9FZ7Q";
    private const string StickyNotes = "9NBLGGH4QGHW";
    private const string ToDo = "9NBLGGH5R558";

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "danstore-tests", Guid.NewGuid().ToString("N"));

    public DownloadsQueueTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    internal sealed class FakePlatform : IPlatform
    {
        /// <summary>The package files whose install started, in order (by name).</summary>
        public ConcurrentQueue<string> Entered { get; } = new();
        /// <summary>What each package install was asked to do.</summary>
        public ConcurrentQueue<PackageInstallOptions> Options { get; } = new();
        /// <summary>When set, each package install waits for one release.</summary>
        public SemaphoreSlim? Proceed { get; init; }
        public Queue<Exception> InstallFailures { get; } = new();
        public bool RepairThrows { get; set; }
        /// <summary>The app is open: unless Windows may close it, its new version waits for it to close.</summary>
        public bool AppInUse { get; set; }

        /// <summary>When set, an app's own installer runs until it completes (or DanStore cancels it).</summary>
        public TaskCompletionSource? InstallerGate { get; set; }
        public int ExitCode { get; set; }
        public ConcurrentQueue<(string File, string? Arguments)> Installers { get; } = new();
        /// <summary>The program an app's own installer puts in Installed apps (none when null).</summary>
        public string? InstallsProgram { get; set; } = "Visual Studio Code";
        private readonly List<InstalledApp> _programs = [];

        /// <summary>A program that was in Installed apps before anything ran.</summary>
        public void AlreadyInstalled(InstalledApp program)
        {
            lock (_programs) _programs.Add(program);
        }

        public string SystemArchitecture => "x64";
        public Version OsVersion { get; } = new(10, 0, 22631, 0);
        public string OsDescription => "Test";
        public bool IsElevated => false;
        public bool CanInstall => true;
        public string DeviceFamily => PcProfile.Desktop;
        public IReadOnlyList<InstalledDriver>? GetInstalledDrivers() => [];

        /// <summary>
        /// Called each time DanStore reads Installed apps. It does so just
        /// before it starts an app's own installer, once that is downloaded.
        /// </summary>
        public Action? ReadingInstalledApps { get; set; }

        public Task<IReadOnlyList<InstalledApp>> GetInstalledAppsAsync(CancellationToken ct)
        {
            ReadingInstalledApps?.Invoke();
            lock (_programs) return Task.FromResult<IReadOnlyList<InstalledApp>>(_programs.ToList());
        }

        public Version? GetFrameworkVersion(string identityName, string architecture) => null;
        public Version? GetPackageVersion(string packageFamilyName) => null;

        public async Task InstallPackageAsync(string packagePath, IReadOnlyList<string> dependencyPaths, PackageInstallOptions options, InstallProgress progress, CancellationToken ct)
        {
            Entered.Enqueue(Path.GetFileNameWithoutExtension(packagePath));
            Options.Enqueue(options);
            if (Proceed is { } proceed) await proceed.WaitAsync(ct).ConfigureAwait(false);
            lock (InstallFailures)
                if (InstallFailures.TryDequeue(out var failure)) throw failure;
            if (AppInUse && !options.ForceAppShutdown) options.FinishesOnClose?.Invoke();
            progress(1);
        }

        /// <summary>What Windows says instead of starting the installer.</summary>
        public Exception? InstallerThrows { get; set; }

        public async Task<int> RunInstallerAsync(string fileName, string? arguments, bool elevate, CancellationToken ct)
        {
            Installers.Enqueue((fileName, arguments));
            if (InstallerThrows is { } fails) throw fails;
            if (InstallerGate is { } gate) await gate.Task.WaitAsync(ct).ConfigureAwait(false);
            if (InstallsProgram is { } name)
            {
                lock (_programs)
                    _programs.Add(new InstalledApp { Id = $"{name}_{_programs.Count}", Name = name, Version = "1.113.0", Kind = InstalledKind.Program });
            }
            return ExitCode;
        }

        public Task UninstallAsync(InstalledApp app, CancellationToken ct) => Task.CompletedTask;
        public Task LaunchAsync(InstalledApp app) => Task.CompletedTask;
        public void OpenFolder(string path) { }
        public void OpenUri(string uri) { }
        public Task<IReadOnlyList<SystemCheckItem>> CheckAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<SystemCheckItem>>([]);

        public Task<RepairResult> RepairAsync(IReadOnlyCollection<WindowsFix> fixes, CancellationToken ct) =>
            RepairThrows ? throw new InvalidOperationException("The repair helper couldn't start.") : Task.FromResult(new RepairResult(true, false, "Fixed."));
    }

    /// <summary>No Store at all: nothing in these tests may need one.</summary>
    private sealed class NoStore : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("") });
    }

    /// <summary>A clock the test moves on by hand.</summary>
    private sealed class TestClock : TimeProvider
    {
        private long _ticks;
        public void Advance(TimeSpan by) => Interlocked.Add(ref _ticks, by.Ticks);
        public override long GetTimestamp() => Interlocked.Read(ref _ticks);
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    }

    private string QueueFile => Path.Combine(_dir, "jobs.json");

    private InstallManager Manager(FakePlatform platform, AppSettings? settings = null)
    {
        settings ??= new AppSettings();
        var paths = new AppPaths(_dir);
        var store = new StoreService(new StoreHttp(new NoStore()), platform, () => StoreMarket.UnitedStates);
        var cdn = new FastDownloadTests.ScriptedServer(new byte[4096]);
        return new InstallManager(store, platform, new Downloader(cdn), new LibraryStore(paths), () => settings, paths, a => a())
        {
            BusyRetryDelay = TimeSpan.FromMilliseconds(10),
            Network = new NetworkCheck(resolve: (_, _) => Task.FromResult(new[] { IPAddress.Parse("23.45.67.89") }), readHosts: () => null),
        };
    }

    private JobRequest LocalPackage(string name, string? folder = null)
    {
        var dir = folder is null ? _dir : Path.Combine(_dir, folder);
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, name + ".msix");
        File.WriteAllText(path, "package");
        return new JobRequest { Title = name, Kind = JobKind.LocalPackage, LocalPath = path };
    }

    /// <summary>The log as written so far. Other tests may be writing to it at the same moment, so it's read without locking them out.</summary>
    private static string ReadLog(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private static async Task Until(Func<bool> condition, int seconds = 20,
        [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(condition))] string what = "")
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException($"Still waiting after {seconds} s for: {what}");
            await Task.Delay(10);
        }
    }

    private void SaveQueue(params SavedJob[] jobs) => JsonFile.Save(QueueFile, new SavedQueue { Jobs = [.. jobs] }, CoreJson.Default.SavedQueue);

    private SavedQueue LoadQueue() => JsonFile.Load(QueueFile, CoreJson.Default.SavedQueue, () => new SavedQueue());

    private static SavedJob Finished(string title, string? productId, JobState state, int hoursAgo, JobKind kind = JobKind.Install, string? family = null) => new()
    {
        Request = new JobRequest { Title = title, ProductId = productId, Kind = kind },
        State = state,
        StatusText = state == JobState.Completed ? "Installed" : null,
        Error = state == JobState.Failed ? "Couldn't reach Microsoft's servers." : null,
        QueuedAt = DateTime.Now.AddHours(-hoursAgo),
        FinishedAt = DateTime.Now.AddHours(-hoursAgo),
        InstalledFamilyName = family,
    };

    /// <summary>A plan that is never found: the job waits for it until cancelled, and never asks a Store.</summary>
    private static void NeverFound(InstallManager manager, string productId, AppSettings settings)
    {
        var never = new TaskCompletionSource<InstallSource>();
        _ = manager.Plans.GetAsync(ResolvedPlanCache.Key(productId, StoreMarket.UnitedStates, "x64", settings.PreferUserScope), _ => never.Task, CancellationToken.None);
    }

    // ── 1. One line per app ────────────────────────────────────────────

    [Fact]
    public async Task A_queue_saved_with_every_attempt_comes_back_with_one_line_per_app_and_stays_that_way()
    {
        // What the owner's list showed: Sticky Notes twice, To Do three times.
        SaveQueue(
            Finished("Microsoft Sticky Notes", StickyNotes, JobState.Completed, 1),
            Finished("Microsoft Sticky Notes", StickyNotes, JobState.Completed, 5),
            Finished("Microsoft To Do", ToDo, JobState.Failed, 2),
            Finished("Microsoft To Do", ToDo, JobState.Cancelled, 3),
            Finished("Microsoft To Do", ToDo, JobState.Completed, 4),
            // Saved installer files are a line of their own: they have Show files.
            Finished("Microsoft To Do", ToDo, JobState.Completed, 6, JobKind.Download),
            Finished("Spotify", "9NCBCSZSJRSB", JobState.Completed, 7));
        var settings = new AppSettings();
        var manager = Manager(new FakePlatform(), settings);
        manager.EnablePersistence(QueueFile);

        string Lines() => string.Join(", ", manager.Jobs.Select(j => $"{j.Title} {j.Kind} {j.State}"));
        Assert.Equal("Microsoft Sticky Notes Install Completed, Microsoft To Do Install Failed, Microsoft To Do Download Completed, Spotify Install Completed", Lines());
        Assert.Equal(4, LoadQueue().Jobs.Count);

        // Updating Sticky Notes: its old line goes as the new one is queued.
        NeverFound(manager, StickyNotes, settings);
        var update = manager.Enqueue(new JobRequest { Title = "Microsoft Sticky Notes", ProductId = StickyNotes, Kind = JobKind.Update });
        Assert.Equal([update], manager.Jobs.Where(j => j.ProductId == StickyNotes));
        manager.Cancel(update);
        await Until(() => update.State == JobState.Cancelled);
        Assert.Equal("Cancelled", update.StatusText);

        // Installing To Do again replaces its failed line, not its saved files.
        NeverFound(manager, ToDo, settings);
        var again = manager.Enqueue(new JobRequest { Title = "Microsoft To Do", ProductId = ToDo });
        Assert.Equal([again], manager.Jobs.Where(j => j.ProductId == ToDo && j.Kind != JobKind.Download));
        Assert.Single(manager.Jobs, j => j.ProductId == ToDo && j.Kind == JobKind.Download);
        manager.Cancel(again);
        await Until(() => again.State == JobState.Cancelled);

        // After a restart the old lines don't come back.
        var next = Manager(new FakePlatform());
        next.EnablePersistence(QueueFile);
        Assert.Single(next.Jobs, j => j.ProductId == StickyNotes);
        Assert.Single(next.Jobs, j => j.ProductId == ToDo && j.Kind != JobKind.Download);
        Assert.Equal(4, next.Jobs.Count);
    }

    [Fact]
    public async Task Installing_the_same_file_again_or_the_same_app_from_a_file_keeps_one_line()
    {
        var manager = Manager(new FakePlatform());
        var first = manager.Enqueue(LocalPackage("Sample app"));
        await Until(() => first.IsCompleted);
        var second = manager.Enqueue(LocalPackage("Sample app"));
        Assert.DoesNotContain(first, manager.Jobs);
        await Until(() => second.IsCompleted);
        Assert.Equal([second], manager.Jobs);

        // A file named like its package is the same app as the Store's To Do.
        SaveQueue(Finished("Microsoft To Do", ToDo, JobState.Completed, 2, family: "Microsoft.Todos_8wekyb3d8bbwe"));
        var restored = Manager(new FakePlatform());
        restored.EnablePersistence(QueueFile);
        var file = restored.Enqueue(LocalPackage("Microsoft.Todos_2.1.2.0_neutral_~_8wekyb3d8bbwe", "files"));
        await Until(() => file.IsCompleted && !restored.Jobs.Any(j => j.ProductId == ToDo));
        Assert.Equal("Microsoft.Todos_8wekyb3d8bbwe", file.InstalledFamilyName);
        Assert.Equal([file], restored.Jobs);
    }

    // ── 2. Reordering the line ─────────────────────────────────────────

    private static string Titles(IEnumerable<InstallJob> jobs) => string.Join(" ", jobs.Select(j => j.Title));

    [Fact]
    public async Task Waiting_downloads_move_up_down_and_to_the_top_and_the_top_one_starts_next()
    {
        var platform = new FakePlatform { Proceed = new SemaphoreSlim(0) };
        var manager = Manager(platform);
        manager.EnablePersistence(QueueFile);
        // A takes the free install slot first. Jobs queued at the same moment
        // race each other to a free slot; only those already waiting are
        // handed it in line order, which is what this test is about.
        var a = manager.Enqueue(LocalPackage("A"));
        await Until(() => platform.Entered.Count == 1 && a.State == JobState.Installing);
        var b = manager.Enqueue(LocalPackage("B"));
        var c = manager.Enqueue(LocalPackage("C"));
        var d = manager.Enqueue(LocalPackage("D"));
        // Each says why it waits.
        await Until(() => new[] { b, c, d }.All(j => j.StatusText == ProgressText.WaitingForInstall));

        // First come, first served; the running one keeps its place at the top.
        Assert.Equal("B C D", Titles(manager.Waiting()));
        Assert.Equal("A B C D", Titles(InstallManager.ListOrder(manager.Jobs)));
        Assert.False(a.CanReorder);
        Assert.False(b.CanMoveUp);
        Assert.True(b.CanMoveDown);
        Assert.True(d.CanMoveUp);
        Assert.False(d.CanMoveDown);

        Assert.True(manager.Move(d, QueueMove.ToTop));
        Assert.Equal("A D B C", Titles(InstallManager.ListOrder(manager.Jobs)));
        Assert.True(manager.Move(b, QueueMove.Down));
        Assert.Equal("D C B", Titles(manager.Waiting()));
        Assert.True(manager.Move(c, QueueMove.Up));
        Assert.Equal("C D B", Titles(manager.Waiting()));
        Assert.True(manager.Move(c, QueueMove.Down));
        Assert.Equal("D C B", Titles(manager.Waiting()));
        // Nowhere to go: nothing changes. A running job isn't in the line to move.
        Assert.False(manager.Move(d, QueueMove.Up));
        Assert.False(manager.Move(d, QueueMove.ToTop));
        Assert.False(manager.Move(b, QueueMove.Down));
        Assert.False(manager.Move(a, QueueMove.Down));
        Assert.True(d.CanMoveDown && !d.CanMoveUp && b.CanMoveUp && !b.CanMoveDown);

        // A finishes: D, now at the top, installs next, though it was queued last.
        platform.Proceed.Release();
        await Until(() => platform.Entered.Count == 2);
        Assert.Equal("A D", string.Join(" ", platform.Entered));
        await Until(() => a.IsCompleted);
        Assert.Equal("D C B A", Titles(InstallManager.ListOrder(manager.Jobs)));

        // A paused one stays in the line and can move too.
        manager.Pause(b);
        await Until(() => b.State == JobState.Paused);
        Assert.True(manager.Move(b, QueueMove.ToTop));
        Assert.Equal("B C", Titles(manager.Waiting()));

        // The order survives a restart.
        Assert.Equal([2, 3, 4], LoadQueue().Jobs.Where(j => j.State != JobState.Completed).Select(j => j.Position).Order());
        manager.Shutdown(TimeSpan.FromSeconds(10));
        var next = Manager(new FakePlatform { Proceed = new SemaphoreSlim(0) });
        next.EnablePersistence(QueueFile);
        Assert.Equal("D B C A", Titles(InstallManager.ListOrder(next.Jobs)));
        foreach (var job in next.Jobs.Where(j => j.CanCancel).ToList()) next.Cancel(job);
        foreach (var job in manager.Jobs.Where(j => j.CanCancel).ToList()) manager.Cancel(job);
        platform.Proceed.Release(4);
    }

    [Fact]
    public async Task A_free_slot_goes_to_the_waiter_highest_in_the_line_even_one_moved_while_waiting()
    {
        var gate = new SlotGate(1);
        Assert.True(gate.TryTake());
        var places = new ConcurrentDictionary<string, int> { ["B"] = 2, ["C"] = 3, ["D"] = 4 };
        var order = new ConcurrentQueue<string>();
        async Task Wait(string name)
        {
            await gate.WaitAsync(CancellationToken.None, () => places[name]);
            order.Enqueue(name);
        }
        var waiting = new[] { Wait("B"), Wait("C"), Wait("D") };
        places["D"] = 1;

        gate.Release();
        await Until(() => order.Count == 1);
        gate.Release();
        await Until(() => order.Count == 2);
        gate.Release();
        await Task.WhenAll(waiting);
        Assert.Equal(["D", "B", "C"], order);
    }

    // ── 3. An app's own installer ──────────────────────────────────────

    private static Win32Source VsCodeInstaller()
    {
        // What the Store's manifest gives: no silent options, and 2 said to mean "cancelled by the user".
        var installer = new Win32Installer("https://github.test/vscode-winsta11er-x64.exe", "x64", "exe", "user", null, null, null, null, null,
            [], new Dictionary<int, string> { [2] = "cancelledByUser" }, [], []);
        var manifest = new Win32Manifest(VsCode, "Visual Studio Code", "Microsoft Corporation", "1.113.0", [installer], 0);
        return new Win32Source(VsCode, "Visual Studio Code", manifest, new Win32InstallChoice(installer, "vscode-winsta11er-x64.exe", null, false, false));
    }

    private static async Task<InstallJob> StartVsCode(InstallManager manager, AppSettings settings)
    {
        await manager.Plans.GetAsync(ResolvedPlanCache.Key(VsCode, StoreMarket.UnitedStates, "x64", settings.PreferUserScope),
            _ => Task.FromResult<InstallSource>(VsCodeInstaller()), CancellationToken.None);
        return manager.Enqueue(new JobRequest { Title = "Visual Studio Code", ProductId = VsCode });
    }

    [Fact]
    public void The_installer_line_promises_no_window_and_from_a_minute_on_says_how_long_it_has_run()
    {
        Assert.Equal("Installing… If the installer opens a window, finish setup there.", ProgressText.OwnInstaller(false, TimeSpan.Zero));
        Assert.Equal("Installing… If the installer opens a window, finish setup there.", ProgressText.OwnInstaller(false, TimeSpan.FromSeconds(59)));
        Assert.Equal("Installing · 1 min. If the installer opens a window, finish setup there.", ProgressText.OwnInstaller(false, TimeSpan.FromSeconds(60)));
        Assert.Equal("Installing · 3 min. If the installer opens a window, finish setup there.", ProgressText.OwnInstaller(false, TimeSpan.FromSeconds(190)));
        Assert.Equal("Installing · 1 h. If the installer opens a window, finish setup there.", ProgressText.OwnInstaller(false, TimeSpan.FromMinutes(60)));
        Assert.Equal("Installing · 1 h 15 min. If the installer opens a window, finish setup there.", ProgressText.OwnInstaller(false, TimeSpan.FromMinutes(75.5)));
    }

    [Fact]
    public void An_updates_installer_line_says_Updating()
    {
        Assert.Equal("Updating… If the installer opens a window, finish setup there.", ProgressText.OwnInstaller(true, TimeSpan.Zero));
        Assert.Equal("Updating · 3 min. If the installer opens a window, finish setup there.", ProgressText.OwnInstaller(true, TimeSpan.FromSeconds(190)));
    }

    [Fact]
    public async Task While_its_own_installer_runs_the_line_says_so_with_the_time_and_the_bar_keeps_moving()
    {
        var settings = new AppSettings();
        var platform = new FakePlatform { InstallerGate = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        var manager = Manager(platform, settings);
        var clock = new TestClock();
        manager.Clock = clock;
        manager.InstallerClockTick = TimeSpan.FromMilliseconds(15);
        var log = Path.Combine(_dir, "danstore.log");
        Log.Initialize(log);
        var said = new ConcurrentQueue<string>();

        var job = await StartVsCode(manager, settings);
        job.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(InstallJob.StatusText)) said.Enqueue(job.StatusText); };
        // The line says so just before the installer starts.
        await Until(() => job.State == JobState.Installing && job.StatusText == ProgressText.OwnInstaller(false, TimeSpan.Zero) && !platform.Installers.IsEmpty);
        Assert.True(job.IsIndeterminate);
        var (file, arguments) = Assert.Single(platform.Installers);
        Assert.EndsWith("vscode-winsta11er-x64.exe", file);
        Assert.Null(arguments);

        clock.Advance(TimeSpan.FromSeconds(190));
        await Until(() => job.StatusText == "Installing · 3 min. If the installer opens a window, finish setup there.");
        Assert.True(job.IsIndeterminate);

        platform.InstallerGate.SetResult();
        await Until(() => job.IsCompleted);
        await Task.Delay(100);
        Assert.Equal("Installed", job.StatusText);
        Assert.DoesNotContain(said, s => s.Contains("installer window", StringComparison.Ordinal));
        // Which installer, when, how long and what it said, for the next failure to explain.
        Assert.Matches(@"Visual Studio Code: vscode-winsta11er-x64\.exe ran \d\d:\d\d:\d\d–\d\d:\d\d:\d\d \(190 s\) and exited with code 0", ReadLog(log));
    }

    [Fact]
    public async Task An_installer_antivirus_took_away_before_it_ran_is_not_run_and_retry_downloads_it_again()
    {
        var settings = new AppSettings();
        var removed = 0;
        // Antivirus removes the downloaded installer just as it's about to run. Set up before
        // the job starts, so a fast PC can't reach the installer before it is in place.
        var platform = new FakePlatform
        {
            ReadingInstalledApps = () =>
            {
                foreach (var file in Directory.GetFiles(_dir, "vscode-winsta11er-x64.exe", SearchOption.AllDirectories))
                    if (Interlocked.Exchange(ref removed, 1) == 0) File.Delete(file);
            },
        };
        var manager = Manager(platform, settings);
        var job = await StartVsCode(manager, settings);

        await Until(() => job.IsFinished);

        Assert.Equal(1, removed);
        Assert.Equal(JobState.Failed, job.State);
        Assert.Equal("The downloaded installer is gone. Antivirus may have removed it. Try again to get a fresh copy.", job.Error);
        Assert.Empty(platform.Installers);
    }

    [Fact]
    public async Task An_installer_windows_cannot_find_when_starting_it_is_said_plainly()
    {
        var settings = new AppSettings();
        var platform = new FakePlatform { InstallerThrows = new InstallFailedException("Windows couldn't find vscode-winsta11er-x64.exe to start it.", 2) };
        var manager = Manager(platform, settings);

        var job = await StartVsCode(manager, settings);
        await Until(() => job.IsFinished);

        Assert.Equal(JobState.Failed, job.State);
        Assert.Equal(LocalFileProblem.InstallerGone, job.Error);
    }

    [Fact]
    public async Task An_installer_that_says_cancelled_on_its_own_is_told_plainly_and_while_one_runs_DanStore_offers_no_Cancel()
    {
        var settings = new AppSettings();
        var platform = new FakePlatform { ExitCode = 2 };
        var manager = Manager(platform, settings);
        var log = Path.Combine(_dir, "danstore.log");
        Log.Initialize(log);

        // Visual Studio Code's installer shows no window, and exits with 2 when anything goes wrong.
        var job = await StartVsCode(manager, settings);
        await Until(() => job.IsFinished);
        Assert.Equal(JobState.Failed, job.State);
        Assert.Equal("The installer stopped without installing. If you closed its window, try again.", job.Error);
        Assert.Equal(job.Error, job.StatusText);
        Assert.False(job.ShowStatus);
        Assert.Equal("Exit code 2", job.ErrorDetails);
        Assert.Contains("exited with code 2 (cancelledByUser)", ReadLog(log));

        // Only the installer can stop itself, so there's no Cancel (and its line replaces the failed one).
        platform.InstallerGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var again = await StartVsCode(manager, settings);
        Assert.Equal([again], manager.Jobs);
        await Until(() => again.State == JobState.Installing && platform.Installers.Count == 2 && again.StopHint is not null);
        Assert.False(again.CanCancel);
        Assert.True(again.IsUnderway);
        Assert.Equal("The installer is running. Close its window to stop it.", again.StopHint);

        // Stopped anyway (DanStore closing): the installer may still finish, so its file stays.
        manager.Cancel(again);
        await Until(() => again.IsFinished);
        Assert.Equal(JobState.Failed, again.State);
        Assert.Equal("DanStore stopped watching the installer. It may still finish on its own.", again.Error);
        Assert.Null(again.StopHint);
        var file = platform.Installers.Last().File;
        Assert.True(File.Exists(file));
        manager.Remove(again);
        Assert.True(File.Exists(file));
    }

    // ── 4. A failure is said once, and never with a step from before ───

    [Fact]
    public void A_failed_or_cancelled_job_keeps_no_step_from_before()
    {
        var job = new InstallJob(new JobRequest { Title = "AMD Radeon Software" }) { State = JobState.Installing, StatusText = "Finish setup in the installer window…" };
        job.Error = "The installer finished with error code 1.";
        job.State = JobState.Failed;
        Assert.Equal(job.Error, job.StatusText);
        Assert.False(job.ShowStatus);

        var silent = new InstallJob(new JobRequest { Title = "Silent" }) { State = JobState.Installing, StatusText = "Installing 40%" };
        silent.State = JobState.Failed;
        Assert.Equal(InstallJob.DidNotFinish, silent.Error);
        Assert.Equal(silent.Error, silent.StatusText);
        Assert.False(silent.ShowStatus);

        var cancelled = new InstallJob(new JobRequest { Title = "Cancelled" }) { State = JobState.Downloading, StatusText = "Downloading 1 MB of 2 MB" };
        cancelled.State = JobState.Cancelled;
        Assert.Equal("Cancelled", cancelled.StatusText);
    }

    [Fact]
    public void A_failure_saved_with_a_step_from_before_comes_back_said_once()
    {
        // What DanStore 1.0.0 saved: the state, with the words of the step before it.
        SaveQueue(
            new SavedJob
            {
                Request = new JobRequest { Title = "AMD Radeon Software", ProductId = "XPDCFJDKLZJLP8" }, State = JobState.Failed, QueuedAt = DateTime.Now.AddHours(-1),
                StatusText = "Finish setup in the installer window…", Error = "The installer was cancelled.",
            },
            new SavedJob { Request = new JobRequest { Title = "No reason", ProductId = "9NOREASON001" }, State = JobState.Failed, StatusText = "Installing…", QueuedAt = DateTime.Now.AddHours(-2) });
        var manager = Manager(new FakePlatform());
        manager.EnablePersistence(QueueFile);

        var amd = manager.Jobs.Single(j => j.Title == "AMD Radeon Software");
        Assert.Equal("The installer was cancelled.", amd.StatusText);
        Assert.False(amd.ShowStatus);
        var none = manager.Jobs.Single(j => j.Title == "No reason");
        Assert.Equal(InstallJob.DidNotFinish, none.Error);
        Assert.False(none.ShowStatus);
        Assert.DoesNotContain(LoadQueue().Jobs, j => j.StatusText is "Finish setup in the installer window…" or "Installing…");
    }

    [Fact]
    public async Task A_repair_that_cant_start_leaves_the_failure_not_turning_things_on()
    {
        var platform = new FakePlatform { RepairThrows = true };
        platform.InstallFailures.Enqueue(InstallFailedException.FromDeployment(unchecked((int)0x80073D0A), null));
        var settings = new AppSettings { RepairWindowsAutomatically = false };
        var manager = Manager(platform, settings);
        var job = manager.Enqueue(LocalPackage("Sample app"));
        await Until(() => job.IsFailed);
        Assert.True(job.CanFix);

        await Assert.ThrowsAsync<InvalidOperationException>(() => manager.RepairAndRetryAsync(job));
        Assert.Equal(job.Error, job.StatusText);
        Assert.False(job.ShowStatus);
    }
}
