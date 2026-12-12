using System.Net;
using DanStore.Core.Downloads;
using DanStore.Core.Jobs;
using DanStore.Core.Library;
using DanStore.Core.Platform;
using DanStore.Core.Serialization;
using DanStore.Core.Settings;
using DanStore.Core.Store;

namespace DanStore.Tests;

/// <summary>Working in the background: the queue after a restart, quitting, metered connections, the tray and the sign-in start.</summary>
public sealed class BackgroundTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("danstore-bg-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); }
        catch (IOException) { }
    }

    private string QueueFile => Path.Combine(_dir, "jobs.json");

    private void SaveQueue(params SavedJob[] jobs) =>
        JsonFile.Save(QueueFile, new SavedQueue { Jobs = [.. jobs] }, CoreJson.Default.SavedQueue);

    private SavedQueue LoadQueue() => JsonFile.Load(QueueFile, CoreJson.Default.SavedQueue, () => new SavedQueue());

    private sealed class FakePlatform : IPlatform
    {
        public TaskCompletionSource? Gate { get; set; }
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Installs;

        public string SystemArchitecture => "x64";
        public Version OsVersion { get; } = new(10, 0, 22631, 0);
        public string OsDescription => "Test";
        public bool IsElevated => false;
        public bool CanInstall => true;
        public string DeviceFamily => PcProfile.Desktop;
        public IReadOnlyList<InstalledDriver>? GetInstalledDrivers() => [];
        public Task<IReadOnlyList<InstalledApp>> GetInstalledAppsAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<InstalledApp>>([]);
        public Version? GetFrameworkVersion(string identityName, string architecture) => null;
        public Version? GetPackageVersion(string packageFamilyName) => null;

        public async Task InstallPackageAsync(string packagePath, IReadOnlyList<string> dependencyPaths, PackageInstallOptions options, InstallProgress progress, CancellationToken ct)
        {
            Interlocked.Increment(ref Installs);
            Started.TrySetResult();
            if (Gate is { } gate) await gate.Task.ConfigureAwait(false);
            progress(1);
        }

        public Task<int> RunInstallerAsync(string fileName, string? arguments, bool elevate, CancellationToken ct) => Task.FromResult(0);
        public Task UninstallAsync(InstalledApp app, CancellationToken ct) => Task.CompletedTask;
        public Task LaunchAsync(InstalledApp app) => Task.CompletedTask;
        public void OpenFolder(string path) { }
        public void OpenUri(string uri) { }
        public Task<IReadOnlyList<SystemCheckItem>> CheckAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<SystemCheckItem>>([]);
        public Task<RepairResult> RepairAsync(IReadOnlyCollection<WindowsFix> fixes, CancellationToken ct) => Task.FromResult(RepairResult.Nothing);
    }

    private (InstallManager Manager, AppSettings Settings, LibraryStore Library) Manager(FakePlatform platform)
    {
        var paths = new AppPaths(_dir);
        var settings = new AppSettings();
        var library = new LibraryStore(paths);
        var store = new StoreService(new StoreHttp(), platform, () => StoreMarket.UnitedStates);
        var manager = new InstallManager(store, platform, new Downloader(), library, () => settings, paths, a => a())
        {
            Network = new NetworkCheck(resolve: (_, _) => Task.FromResult(new[] { IPAddress.Parse("23.45.67.89") }), readHosts: () => null),
        };
        return (manager, settings, library);
    }

    private JobRequest LocalPackage(string name)
    {
        var path = Path.Combine(_dir, name + ".msix");
        File.WriteAllText(path, "package");
        return new() { Title = name, Kind = JobKind.LocalPackage, LocalPath = path };
    }

    private static async Task Until(Func<bool> condition, int seconds = 20)
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException("Condition not met in time.");
            await Task.Delay(20);
        }
    }

    // ---- No stale statuses after a restart ----

    [Fact]
    public void Finished_jobs_come_back_with_a_final_status_not_the_step_they_were_on()
    {
        SaveQueue(
            new SavedJob { Request = new() { Title = "Cancelled update", ProductId = "9A", Kind = JobKind.Update }, State = JobState.Cancelled, StatusText = "Finding the right files for this PC…", QueuedAt = DateTime.Now.AddHours(-4) },
            new SavedJob { Request = new() { Title = "Installed app", ProductId = "9B" }, State = JobState.Completed, StatusText = "Installing… 100%", QueuedAt = DateTime.Now.AddHours(-3) },
            new SavedJob { Request = new() { Title = "Updated app", ProductId = "9C", Kind = JobKind.Update }, State = JobState.Completed, StatusText = "Updating… 97%", QueuedAt = DateTime.Now.AddHours(-2) },
            new SavedJob { Request = new() { Title = "Saved files", ProductId = "9D", Kind = JobKind.Download }, State = JobState.Completed, StatusText = "Saved 3 files", QueuedAt = DateTime.Now.AddHours(-1) },
            new SavedJob { Request = new() { Title = "Broken", ProductId = "9E" }, State = JobState.Failed, StatusText = "Finding the right files for this PC…", Error = "The server said no.", QueuedAt = DateTime.Now });
        var manager = Manager(new FakePlatform()).Manager;
        manager.EnablePersistence(QueueFile);

        string Status(string title) => manager.Jobs.Single(j => j.Title == title).StatusText;
        Assert.Equal("Cancelled", Status("Cancelled update"));
        Assert.Equal("Installed", Status("Installed app"));
        Assert.Equal("Updated", Status("Updated app"));
        Assert.Equal("Saved 3 files", Status("Saved files"));
        var broken = manager.Jobs.Single(j => j.Title == "Broken");
        Assert.Equal("The server said no.", broken.StatusText);
        // The error is shown once: as the error, not again as the status line.
        Assert.False(broken.ShowStatus);
        Assert.All(manager.Jobs.Where(j => j.IsCompleted), j => Assert.Equal(1, j.Progress));
    }

    [Theory]
    [InlineData(JobState.Failed, JobKind.Install, "Installing… 40%", null, "Didn't finish. You can try again.")]
    [InlineData(JobState.Completed, JobKind.Install, "Installed. Close Spotify to finish: it was open", null, "Installed. Close Spotify to finish: it was open")]
    [InlineData(JobState.Completed, JobKind.LocalPackage, null, null, "Installed")]
    [InlineData(JobState.Cancelled, JobKind.Download, "Downloading…", null, "Cancelled")]
    public void Final_status_text(JobState state, JobKind kind, string? saved, string? error, string expected) =>
        Assert.Equal(expected, InstallJob.FinalStatusText(state, kind, saved, error));

    [Fact]
    public async Task A_finished_job_is_saved_with_its_final_word()
    {
        var manager = Manager(new FakePlatform()).Manager;
        manager.EnablePersistence(QueueFile);
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        manager.JobFinished += _ => done.TrySetResult();
        manager.Enqueue(LocalPackage("app"));
        await done.Task.WaitAsync(TimeSpan.FromSeconds(20));
        var saved = Assert.Single(LoadQueue().Jobs);
        Assert.Equal(JobState.Completed, saved.State);
        Assert.Equal("Installed", saved.StatusText);
    }

    [Fact]
    public void An_icon_from_an_old_version_folder_falls_back_to_the_store_icon()
    {
        var gone = Path.Combine(_dir, "WindowsApps", "Microsoft.DesktopAppInstaller_1.29.380.0_x64__8wekyb3d8bbwe", "Assets", "AppPackageStoreLogo.png");
        var present = Path.Combine(_dir, "logo.png");
        File.WriteAllText(present, "png");
        var (manager, _, library) = Manager(new FakePlatform());
        library.SetIcons([new("9NBLGGH4NNS1", "https://store-images.example/app-installer.png")]);
        SaveQueue(
            new SavedJob { Request = new() { Title = "App Installer", ProductId = "9NBLGGH4NNS1", Kind = JobKind.Update, IconUrl = gone }, State = JobState.Completed, QueuedAt = DateTime.Now.AddHours(-3) },
            new SavedJob { Request = new() { Title = "Unknown", ProductId = "9NOICON", IconUrl = gone }, State = JobState.Completed, QueuedAt = DateTime.Now.AddHours(-2) },
            new SavedJob { Request = new() { Title = "Still there", ProductId = "9HERE", IconUrl = present }, State = JobState.Completed, QueuedAt = DateTime.Now.AddHours(-1) },
            new SavedJob { Request = new() { Title = "Web", ProductId = "9WEB", IconUrl = "https://store-images.example/web.png" }, State = JobState.Completed, QueuedAt = DateTime.Now });
        manager.EnablePersistence(QueueFile);

        string? Icon(string title) => manager.Jobs.Single(j => j.Title == title).IconUrl;
        Assert.Equal("https://store-images.example/app-installer.png", Icon("App Installer"));
        Assert.Null(Icon("Unknown"));
        Assert.Equal(present, Icon("Still there"));
        Assert.Equal("https://store-images.example/web.png", Icon("Web"));
        Assert.True(InstallManager.IsMissingFile(gone));
        Assert.False(InstallManager.IsMissingFile(present));
        Assert.False(InstallManager.IsMissingFile("https://store-images.example/web.png"));
        // The fixed icon is what's saved from now on.
        Assert.Equal("https://store-images.example/app-installer.png", LoadQueue().Jobs.Single(j => j.Request.Title == "App Installer").Request.IconUrl);
    }

    // ---- Quitting: paused by DanStore carries on, paused by the user stays paused ----

    [Fact]
    public async Task Jobs_paused_by_quitting_resume_next_start_but_a_job_the_user_paused_stays_paused()
    {
        SaveQueue(new SavedJob { Request = new() { Title = "Mine", ProductId = "9MINE" }, State = JobState.Paused, Received = 10, Total = 100, QueuedAt = DateTime.Now.AddHours(-1) });
        var platform = new FakePlatform { Gate = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        var manager = Manager(platform).Manager;
        manager.EnablePersistence(QueueFile);
        var installing = manager.Enqueue(LocalPackage("installing"));
        await platform.Started.Task.WaitAsync(TimeSpan.FromSeconds(20));
        var waiting = manager.Enqueue(LocalPackage("waiting"));
        await Until(() => waiting.State == JobState.Queued);
        var mine = manager.Jobs.Single(j => j.Title == "Mine");

        var stopping = manager.PauseForQuit();
        await Task.WhenAll(stopping).WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Equal(JobState.Paused, waiting.State);
        Assert.Equal(JobState.Installing, installing.State);
        Assert.Equal(JobState.Paused, mine.State);
        Assert.True(BackgroundWork.ResumesOnStart(waiting));
        Assert.True(BackgroundWork.ResumesOnStart(installing));
        Assert.False(BackgroundWork.ResumesOnStart(mine));

        // Saved while the window is still up: the quit-paused job as waiting, the user's as paused.
        var saved = LoadQueue().Jobs.ToDictionary(j => j.Request.Title, j => j.State);
        Assert.Equal(JobState.Queued, saved["waiting"]);
        Assert.Equal(JobState.Paused, saved["Mine"]);

        // The running install finishes; then DanStore closes.
        platform.Gate.SetResult();
        await Until(() => installing.State == JobState.Completed);
        manager.Shutdown(TimeSpan.FromSeconds(5));
        saved = LoadQueue().Jobs.ToDictionary(j => j.Request.Title, j => j.State);
        Assert.Equal(JobState.Completed, saved["installing"]);
        Assert.Equal(JobState.Queued, saved["waiting"]);
        Assert.Equal(JobState.Paused, saved["Mine"]);

        // Next start: the quit-paused job carries on by itself; the user's stays paused.
        var next = Manager(new FakePlatform()).Manager;
        var resumed = new TaskCompletionSource<InstallJob>(TaskCreationOptions.RunContinuationsAsynchronously);
        next.JobFinished += j => resumed.TrySetResult(j);
        next.EnablePersistence(QueueFile);
        Assert.Equal("waiting", (await resumed.Task.WaitAsync(TimeSpan.FromSeconds(20))).Title);
        Assert.Equal(JobState.Completed, next.Jobs.Single(j => j.Title == "waiting").State);
        Assert.Equal(JobState.Paused, next.Jobs.Single(j => j.Title == "Mine").State);
    }

    [Fact]
    public async Task Resuming_a_job_paused_by_quitting_makes_it_an_ordinary_job_again()
    {
        var platform = new FakePlatform { Gate = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        var manager = Manager(platform).Manager;
        manager.EnablePersistence(QueueFile);
        manager.Enqueue(LocalPackage("first"));
        await platform.Started.Task.WaitAsync(TimeSpan.FromSeconds(20));
        var second = manager.Enqueue(LocalPackage("second"));
        await Task.WhenAll(manager.PauseForQuit()).WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Equal(JobState.Queued, InstallManager.SavedState(second));

        manager.Resume(second);
        Assert.False(second.PausedByQuit);
        // Paused by the user from here on, it would stay paused.
        platform.Gate.SetResult();
        await Until(() => second.State == JobState.Completed);
        Assert.Equal(JobState.Completed, InstallManager.SavedState(second));
    }

    // ---- Downloads at once, changed while running ----

    [Fact]
    public async Task A_bigger_slot_count_starts_waiting_downloads_at_once_and_a_smaller_one_holds_the_next()
    {
        var gate = new SlotGate(1);
        await gate.WaitAsync(CancellationToken.None);
        var second = gate.WaitAsync(CancellationToken.None);
        var third = gate.WaitAsync(CancellationToken.None);
        await Task.Delay(50);
        Assert.False(second.IsCompleted);

        gate.Limit = 3;
        await Task.WhenAll(second, third).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(3, gate.InUse);

        gate.Limit = 1;
        gate.Release();
        var fourth = gate.WaitAsync(CancellationToken.None);
        gate.Release();
        await Task.Delay(50);
        // Two still running against a limit of one: the next waits.
        Assert.False(fourth.IsCompleted);
        gate.Release();
        await fourth.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(1, gate.InUse);
    }

    [Fact]
    public async Task A_cancelled_wait_leaves_the_line_without_taking_a_slot()
    {
        var gate = new SlotGate(1);
        await gate.WaitAsync(CancellationToken.None);
        using var cts = new CancellationTokenSource();
        var waiting = gate.WaitAsync(cts.Token);
        var after = gate.WaitAsync(CancellationToken.None);
        await cts.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
        gate.Release();
        await after.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(1, gate.InUse);
    }

    [Fact]
    public void Downloads_at_once_can_change_while_running_and_stays_sensible()
    {
        var (manager, settings, _) = Manager(new FakePlatform());
        Assert.Equal(settings.ParallelDownloads, manager.ParallelDownloads);
        manager.ParallelDownloads = 5;
        Assert.Equal(5, manager.ParallelDownloads);
        manager.ParallelDownloads = 0;
        Assert.Equal(1, manager.ParallelDownloads);
        manager.ParallelDownloads = 99;
        Assert.Equal(8, manager.ParallelDownloads);
    }

    // ---- Metered connections ----

    [Fact]
    public async Task On_a_metered_connection_a_download_waits_until_download_anyway()
    {
        var (manager, _, _) = Manager(new FakePlatform());
        manager.OnMeteredConnection = true;
        var job = manager.Enqueue(new JobRequest { Title = "Big game", ProductId = "9BIGGAME" });
        await Until(() => job.WaitingForUnmetered);
        Assert.Equal(JobState.Queued, job.State);
        Assert.Equal("Waiting for a non-metered connection", job.StatusText);
        Assert.True(job.CanDownloadAnyway);
        Assert.False(BackgroundWork.IsWorking(job));
        await Task.Delay(100);
        Assert.True(job.WaitingForUnmetered);

        manager.DownloadAnyway(job);
        await Until(() => !job.WaitingForUnmetered);
        Assert.True(job.AllowMetered);
        manager.Cancel(job);
        await Until(() => job.IsFinished);
        Assert.False(job.WaitingForUnmetered);
    }

    [Fact]
    public async Task Leaving_the_metered_connection_lets_waiting_downloads_go()
    {
        var (manager, _, _) = Manager(new FakePlatform());
        manager.OnMeteredConnection = true;
        var job = manager.Enqueue(new JobRequest { Title = "App", ProductId = "9APP" });
        await Until(() => job.WaitingForUnmetered);
        manager.OnMeteredConnection = false;
        await Until(() => !job.WaitingForUnmetered);
        Assert.False(job.AllowMetered);
        manager.Cancel(job);
        await Until(() => job.IsFinished);
    }

    [Fact]
    public async Task With_the_setting_off_a_metered_connection_doesnt_hold_anything()
    {
        var (manager, settings, _) = Manager(new FakePlatform());
        settings.PauseOnMeteredConnections = false;
        manager.OnMeteredConnection = true;
        var job = manager.Enqueue(new JobRequest { Title = "App", ProductId = "9APP" });
        // Held, it would stay waiting; past the gate, it goes on to find its files.
        await Until(() => job.State != JobState.Queued);
        Assert.False(job.WaitingForUnmetered);
        manager.Cancel(job);
        await Until(() => job.IsFinished);
    }

    [Fact]
    public async Task Turning_the_setting_off_releases_jobs_already_waiting()
    {
        var (manager, settings, _) = Manager(new FakePlatform());
        manager.OnMeteredConnection = true;
        var job = manager.Enqueue(new JobRequest { Title = "App", ProductId = "9APP" });
        await Until(() => job.WaitingForUnmetered);
        settings.PauseOnMeteredConnections = false;
        manager.NetworkRulesChanged();
        await Until(() => !job.WaitingForUnmetered);
        manager.Cancel(job);
        await Until(() => job.IsFinished);
    }

    // ---- The tray and the taskbar ----

    private static InstallJob Job(string title, JobState state, double progress = 0, bool known = true, JobKind kind = JobKind.Install, bool metered = false) =>
        new(new JobRequest { Title = title, ProductId = "9" + title.ToUpperInvariant(), Kind = kind })
        {
            State = state,
            Progress = progress,
            ProgressKnown = known,
            WaitingForUnmetered = metered,
        };

    [Fact]
    public void The_tray_says_what_is_happening()
    {
        Assert.Equal("DanStore", BackgroundWork.TrayText(BackgroundWork.Summarize([])));
        Assert.Equal("DanStore — installing 2 apps, 45%",
            BackgroundWork.TrayText(BackgroundWork.Summarize([Job("Spotify", JobState.Downloading, 0.5), Job("Netflix", JobState.Installing, 0.4)])));
        Assert.Equal("DanStore — updating Spotify, 30%",
            BackgroundWork.TrayText(BackgroundWork.Summarize([Job("Spotify", JobState.Downloading, 0.3, kind: JobKind.Update), Job("Old", JobState.Completed, 1)])));
        Assert.Equal("DanStore — installing 2 apps",
            BackgroundWork.TrayText(BackgroundWork.Summarize([Job("A", JobState.Preparing, known: false), Job("B", JobState.Queued, known: false, kind: JobKind.Update)])));
        Assert.Equal("DanStore — waiting for a non-metered connection",
            BackgroundWork.TrayText(BackgroundWork.Summarize([Job("A", JobState.Queued, known: false, metered: true)])));
        var longName = new string('x', 300);
        Assert.True(BackgroundWork.TrayText(BackgroundWork.Summarize([Job(longName, JobState.Downloading, 0.1)])).Length <= 127);
    }

    [Fact]
    public void The_taskbar_shows_progress_pauses_and_errors()
    {
        var running = BackgroundWork.Summarize([Job("A", JobState.Downloading, 0.2), Job("B", JobState.Installing, 0.6)]);
        Assert.Equal((TaskbarState.Normal, 0.4), Round(BackgroundWork.Taskbar(running, unseenError: false)));
        Assert.Equal((TaskbarState.Error, 0.4), Round(BackgroundWork.Taskbar(running, unseenError: true)));
        Assert.Equal((TaskbarState.Indeterminate, 0), BackgroundWork.Taskbar(BackgroundWork.Summarize([Job("A", JobState.Preparing, known: false)]), false));
        Assert.Equal((TaskbarState.Paused, 0.25), BackgroundWork.Taskbar(BackgroundWork.Summarize([Job("A", JobState.Paused, 0.25)]), false));
        Assert.Equal((TaskbarState.Error, 1), BackgroundWork.Taskbar(BackgroundWork.Summarize([Job("A", JobState.Failed)]), true));
        Assert.Equal((TaskbarState.None, 0), BackgroundWork.Taskbar(BackgroundWork.Summarize([Job("A", JobState.Completed, 1)]), false));
        // Waiting for a non-metered connection isn't work: nothing to keep the PC awake for.
        Assert.Equal(0, BackgroundWork.Summarize([Job("A", JobState.Queued, metered: true)]).Working);

        static (TaskbarState, double) Round((TaskbarState State, double Value) t) => (t.State, Math.Round(t.Value, 3));
    }

    // ---- Closing ----

    [Theory]
    [InlineData(CloseKind.User, 0, true, CloseAction.Close)]
    [InlineData(CloseKind.User, 2, true, CloseAction.HideToTray)]
    [InlineData(CloseKind.User, 2, false, CloseAction.Ask)]
    [InlineData(CloseKind.WindowsShutdown, 2, true, CloseAction.Close)]
    [InlineData(CloseKind.WindowsShutdown, 2, false, CloseAction.Close)]
    [InlineData(CloseKind.AppShutdown, 3, true, CloseAction.Close)]
    [InlineData(CloseKind.AppShutdown, 3, false, CloseAction.Close)]
    public void Closing_never_holds_up_windows_and_uses_the_tray_when_asked(CloseKind kind, int working, bool tray, CloseAction expected) =>
        Assert.Equal(expected, CloseDecision.Decide(kind, working, tray));

    // ---- Finishing at sign-in ----

    private sealed class FakeEntry : IStartAtSignIn
    {
        public string? Command { get; set; }
        public int Writes;
        public bool Fail;
        public void Add(string command)
        {
            if (Fail) throw new UnauthorizedAccessException("denied");
            Writes++;
            Command = command;
        }
        public void Remove()
        {
            if (Fail) throw new UnauthorizedAccessException("denied");
            Writes++;
            Command = null;
        }
    }

    [Fact]
    public void The_sign_in_start_is_there_only_while_wanted_and_needed()
    {
        const string exe = @"C:\Users\Me\AppData\Local\Programs\DanStore\DanStore.exe";
        var entry = new FakeEntry();

        Assert.False(SignInStart.Update(entry, wanted: true, unfinishedWork: false, exe));
        Assert.Null(entry.Command);
        Assert.False(SignInStart.Update(entry, wanted: false, unfinishedWork: true, exe));
        Assert.Null(entry.Command);
        Assert.Equal(0, entry.Writes);

        Assert.True(SignInStart.Update(entry, wanted: true, unfinishedWork: true, exe));
        Assert.Equal($"\"{exe}\" --background", entry.Command);
        // Already right: not written again.
        Assert.True(SignInStart.Update(entry, wanted: true, unfinishedWork: true, exe));
        Assert.Equal(1, entry.Writes);

        // DanStore moved: the entry follows it.
        Assert.True(SignInStart.Update(entry, wanted: true, unfinishedWork: true, @"D:\Apps\DanStore.exe"));
        Assert.Equal("\"D:\\Apps\\DanStore.exe\" --background", entry.Command);

        // Nothing left to finish: removed.
        Assert.False(SignInStart.Update(entry, wanted: true, unfinishedWork: false, exe));
        Assert.Null(entry.Command);

        // Setting turned off with work left: removed too.
        SignInStart.Update(entry, wanted: true, unfinishedWork: true, exe);
        Assert.False(SignInStart.Update(entry, wanted: false, unfinishedWork: true, exe));
        Assert.Null(entry.Command);
    }

    [Fact]
    public void A_registry_that_refuses_doesnt_stop_closing()
    {
        var entry = new FakeEntry { Fail = true };
        Assert.False(SignInStart.Update(entry, wanted: true, unfinishedWork: true, @"C:\DanStore.exe"));
        entry.Command = "\"C:\\DanStore.exe\" --background";
        Assert.False(SignInStart.Update(entry, wanted: false, unfinishedWork: false, @"C:\DanStore.exe"));
    }

    // ---- Updating while DanStore is closed: the schedule ----

    private sealed class FakeSchedule : IUpdateSchedule
    {
        public string? Command { get; set; }
        public int Adds, Removes;
        public bool Fail;
        public void Add(string exePath, string arguments)
        {
            if (Fail) throw new InvalidOperationException("Task Scheduler said no.");
            Adds++;
            Command = $"\"{exePath}\" {arguments}";
        }
        public void Remove()
        {
            if (Fail) throw new InvalidOperationException("Task Scheduler said no.");
            Removes++;
            Command = null;
        }
    }

    [Fact]
    public void The_update_schedule_is_there_only_while_automatic_updates_are_on()
    {
        const string exe = @"C:\Users\Me\AppData\Local\Programs\DanStore\DanStore.exe";
        var schedule = new FakeSchedule();

        UpdateSchedule.Update(schedule, wanted: false, exe);
        Assert.Null(schedule.Command);
        Assert.Equal(0, schedule.Removes);

        UpdateSchedule.Update(schedule, wanted: true, exe);
        Assert.Equal($"\"{exe}\" --background --update-apps", schedule.Command);
        // Already right: not written again (each start checks).
        UpdateSchedule.Update(schedule, wanted: true, exe);
        Assert.Equal(1, schedule.Adds);

        // DanStore moved: the task follows it.
        UpdateSchedule.Update(schedule, wanted: true, @"D:\Apps\DanStore.exe");
        Assert.Equal("\"D:\\Apps\\DanStore.exe\" --background --update-apps", schedule.Command);
        Assert.Equal(2, schedule.Adds);

        // Turned off: gone.
        UpdateSchedule.Update(schedule, wanted: false, exe);
        Assert.Null(schedule.Command);
        Assert.Equal(1, schedule.Removes);
    }

    [Fact]
    public void A_task_scheduler_that_refuses_is_only_logged()
    {
        var schedule = new FakeSchedule { Fail = true };
        UpdateSchedule.Update(schedule, wanted: true, @"C:\DanStore.exe");
        schedule.Command = "\"C:\\DanStore.exe\" --background --update-apps";
        UpdateSchedule.Update(schedule, wanted: false, @"C:\DanStore.exe");
        Assert.NotNull(schedule.Command);
    }

    [Fact]
    public void The_task_runs_for_this_user_without_admin_after_sign_in_and_daily_with_a_network()
    {
        const string exe = @"C:\Users\Me & You\DanStore\DanStore.exe";
        var xml = UpdateSchedule.TaskXml(exe, UpdateSchedule.Arguments, "S-1-5-21-1-2-3-1001", atSignIn: true, new DateTime(2026, 12, 9, 12, 0, 0));
        var task = System.Xml.Linq.XDocument.Parse(xml);
        System.Xml.Linq.XNamespace ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";
        string Value(string name) => task.Descendants(ns + name).Single().Value;

        Assert.Equal("S-1-5-21-1-2-3-1001", task.Descendants(ns + "LogonTrigger").Single().Element(ns + "UserId")!.Value);
        Assert.Equal("PT5M", task.Descendants(ns + "LogonTrigger").Single().Element(ns + "Delay")!.Value);
        Assert.Equal("1", Value("DaysInterval"));
        Assert.Equal("2026-12-09T12:00:00", Value("StartBoundary"));
        Assert.Equal("LeastPrivilege", Value("RunLevel"));
        Assert.Equal("InteractiveToken", Value("LogonType"));
        Assert.Equal("true", Value("RunOnlyIfNetworkAvailable"));
        Assert.Equal("true", Value("StartWhenAvailable"));
        Assert.Equal("IgnoreNew", Value("MultipleInstancesPolicy"));
        // Never ended by Windows mid-install.
        Assert.Equal("PT0S", Value("ExecutionTimeLimit"));
        Assert.Equal(exe, Value("Command"));
        Assert.Equal("--background --update-apps", Value("Arguments"));
        Assert.Contains("Keep apps up to date", Value("Description"));

        // Read back, it's the same command line the schedule compares with.
        Assert.Equal(UpdateSchedule.CommandFor(exe), UpdateSchedule.CommandIn(xml));
        Assert.Null(UpdateSchedule.CommandIn("<Task />"));

        // Without the sign-in trigger (some PCs refuse it), still once a day.
        var daily = System.Xml.Linq.XDocument.Parse(UpdateSchedule.TaskXml(exe, UpdateSchedule.Arguments, "S-1-5-21-1", atSignIn: false, DateTime.Today));
        Assert.Empty(daily.Descendants(ns + "LogonTrigger"));
        Assert.Single(daily.Descendants(ns + "CalendarTrigger"));
    }

    // ---- Updating while DanStore is closed: what it takes on and what it says ----

    private static AppUpdate Update(string title, InstalledKind kind = InstalledKind.Package, string? folder = null) =>
        new("9" + title.ToUpperInvariant(), title, null, null, "1.0", "2.0", 1000, kind == InstalledKind.Program,
            new InstalledApp { Id = title, Name = title, Kind = kind, InstallLocation = folder });

    [Fact]
    public void A_quiet_run_leaves_skipped_versions_and_open_apps_alone()
    {
        var spotify = Update("Spotify", folder: @"C:\Program Files\WindowsApps\Spotify_1.0_x64__abc");
        var netflix = Update("Netflix", folder: @"C:\Program Files\WindowsApps\Netflix_1.0_x64__abc\");
        var skipped = Update("Skipped");
        var program = Update("Zoom", InstalledKind.Program, folder: @"C:\Users\Me\AppData\Roaming\Zoom");
        var unknownProgram = Update("Old tool", InstalledKind.Program);
        var running = new[] { @"C:\Program Files\WindowsApps\Netflix_1.0_x64__abc\Netflix.exe", @"C:\Users\Me\AppData\Roaming\Zoom\bin\Zoom.exe" };

        var (install, open) = QuietUpdates.Choose([spotify, netflix, skipped, program, unknownProgram], u => u == skipped, running);

        Assert.Equal(["Spotify"], install.Select(u => u.Title));
        // Open apps wait; so does a classic program it can't tell apart, as its installer might close it.
        Assert.Equal(["Netflix", "Zoom", "Old tool"], open.Select(u => u.Title));

        // A folder that only starts the same isn't the same app.
        Assert.False(QuietUpdates.IsOpen(new InstalledApp { Id = "a", Name = "a", InstallLocation = @"C:\Apps\Net" }, [@"C:\Apps\Netflix\n.exe"]));
        // When running programs can't be listed: Store apps go ahead, classic programs wait.
        Assert.False(QuietUpdates.IsOpen(spotify.Installed, null));
        Assert.True(QuietUpdates.IsOpen(program.Installed, null));
    }

    private static InstallJob Done(string title, JobState state, string? version = null, string? error = null, bool onClose = false, bool upToDate = false) =>
        new(new JobRequest { Title = title, ProductId = "9" + title.ToUpperInvariant(), Kind = JobKind.Update })
        {
            State = state,
            Version = version,
            Error = error,
            FinishesOnClose = onClose,
            WasUpToDate = upToDate,
        };

    [Fact]
    public void A_quiet_run_says_what_it_did_in_one_notification()
    {
        Assert.Empty(QuietUpdates.Notes([]));
        Assert.Empty(QuietUpdates.Notes([Done("Spotify", JobState.Completed, upToDate: true)]));

        var one = Assert.Single(QuietUpdates.Notes([Done("Spotify", JobState.Completed, "1.2.3.0")]));
        Assert.Equal(new QuietNote("Spotify was updated", "Version 1.2.3.0", "danstore://updates", false), one);

        var open = Assert.Single(QuietUpdates.Notes([Done("Spotify", JobState.Completed, "1.2.3.0", onClose: true)]));
        Assert.Equal("The new version starts once Spotify is closed.", open.Message);

        var three = Assert.Single(QuietUpdates.Notes([Done("Spotify", JobState.Completed), Done("Netflix", JobState.Completed), Done("WhatsApp", JobState.Completed)]));
        Assert.Equal("3 apps were updated", three.Title);
        Assert.Equal("Spotify, Netflix and WhatsApp", three.Message);
        Assert.Equal("danstore://updates", three.Link);

        var five = Assert.Single(QuietUpdates.Notes([.. "ABCDE".Select(c => Done(c.ToString(), JobState.Completed))]));
        Assert.Equal("A, B and 3 more", five.Message);

        var mixed = QuietUpdates.Notes([Done("Spotify", JobState.Completed, "2.0"), Done("Netflix", JobState.Failed, error: "There isn't enough space on C:.")]);
        Assert.Equal(2, mixed.Count);
        Assert.Equal(new QuietNote("Couldn't update Netflix", "There isn't enough space on C:.", "danstore://downloads", true), mixed[1]);

        // A long failure says its headline, as on the Downloads line.
        var busy = Assert.Single(QuietUpdates.Notes([Done("Netflix", JobState.Failed,
            error: "Microsoft's servers are busy right now. They couldn't send Netflix's files. Try again in a few minutes.")]));
        Assert.Equal("Microsoft's servers are busy right now.", busy.Message);

        var failures = Assert.Single(QuietUpdates.Notes([Done("A", JobState.Failed, error: "x"), Done("B", JobState.Failed, error: "y")]));
        Assert.Equal("Couldn't update 2 apps", failures.Title);
        Assert.True(failures.IsError);
    }

    // ---- Updating while DanStore is closed: on for new installs, kept for others ----

    [Fact]
    public void Automatic_updates_are_on_for_new_installs_and_an_earlier_choice_is_kept()
    {
        var paths = new AppPaths(_dir);
        // No settings yet: a new install.
        Assert.True(JsonFile.LoadSettings(paths).InstallUpdatesAutomatically);

        // An older DanStore saved it off (as it always did, unless turned on): kept off.
        File.WriteAllText(paths.SettingsFile, """{ "checkUpdatesAutomatically": true, "installUpdatesAutomatically": false }""");
        Assert.False(JsonFile.LoadSettings(paths).InstallUpdatesAutomatically);

        // Turned on: kept on.
        File.WriteAllText(paths.SettingsFile, """{ "installUpdatesAutomatically": true }""");
        Assert.True(JsonFile.LoadSettings(paths).InstallUpdatesAutomatically);

        // Settings that never had it: the new default.
        File.WriteAllText(paths.SettingsFile, """{ "theme": "Dark" }""");
        var settings = JsonFile.LoadSettings(paths);
        Assert.True(settings.InstallUpdatesAutomatically);

        // And what's saved now reads back the same.
        settings.InstallUpdatesAutomatically = false;
        JsonFile.SaveSettings(paths, settings);
        Assert.False(JsonFile.LoadSettings(paths).InstallUpdatesAutomatically);
    }

    [Fact]
    public void Settings_saved_by_danstore_1_0_ask_once_to_keep_apps_up_to_date()
    {
        var paths = new AppPaths(_dir);
        // A new install has it on already: nothing to ask.
        Assert.False(JsonFile.LoadSettings(paths).ShouldAskToKeepAppsUpToDate(sideBySide: false));

        // What DanStore 1.0.0 saved: off, and never asked.
        File.WriteAllText(paths.SettingsFile, """{ "checkUpdatesAutomatically": true, "installUpdatesAutomatically": false }""");
        var old = JsonFile.LoadSettings(paths);
        Assert.False(old.AskedToKeepAppsUpToDate);
        Assert.True(old.ShouldAskToKeepAppsUpToDate(sideBySide: false));

        // Not for a copy with its own data folder, nor while updates aren't even looked for.
        Assert.False(old.ShouldAskToKeepAppsUpToDate(sideBySide: true));
        old.CheckUpdatesAutomatically = false;
        Assert.False(old.ShouldAskToKeepAppsUpToDate(sideBySide: false));

        // Asked once: written down, so never again, whatever the answer.
        old.CheckUpdatesAutomatically = true;
        old.AskedToKeepAppsUpToDate = true;
        JsonFile.SaveSettings(paths, old);
        Assert.Contains("\"askedToKeepAppsUpToDate\": true", File.ReadAllText(paths.SettingsFile));
        var after = JsonFile.LoadSettings(paths);
        Assert.False(after.InstallUpdatesAutomatically);
        Assert.False(after.ShouldAskToKeepAppsUpToDate(sideBySide: false));
    }
}
