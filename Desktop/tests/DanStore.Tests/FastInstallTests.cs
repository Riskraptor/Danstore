using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using DanStore.Core.Downloads;
using DanStore.Core.Jobs;
using DanStore.Core.Library;
using DanStore.Core.Platform;
using DanStore.Core.Settings;
using DanStore.Core.Store;

namespace DanStore.Tests;

/// <summary>Installs that start at once: a plan found ahead of time, kept over a pause, saved over a restart.</summary>
public sealed class FastInstallTests : IDisposable
{
    private const string Id = "9NCONTOSO001";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "danstore-tests", Guid.NewGuid().ToString("N"));
    private readonly byte[] _data;
    private readonly MsixSource _source;

    public FastInstallTests()
    {
        Directory.CreateDirectory(_dir);
        _data = new byte[2 * 1024 * 1024 + 123];
        new Random(11).NextBytes(_data);
        var file = new Fe3File
        {
            UpdateId = "6f3c0a7e-0000-0000-0000-000000000001",
            RevisionNumber = "1",
            PackageFullName = "Contoso.App_1.2.3.0_x64__8wekyb3d8bbwe",
            Extension = "msix",
            Size = _data.Length,
            Digest = Convert.ToBase64String(SHA256.HashData(_data)),
            DigestAlgorithm = "SHA256",
        };
        var product = new CatalogProduct
        {
            ProductId = Id,
            Title = "Contoso App",
            PackageFamilyName = "Contoso.App_8wekyb3d8bbwe",
            Packages = [new CatalogPackage(file.PackageFullName, "msix", ["x64"], [], [], null, null, _data.Length, _data.Length, null, 0, [])],
        };
        _source = new MsixSource(Id, "Contoso App", product, new InstallPlan(file, [], [], "x64", null),
            new Dictionary<string, Uri> { [file.PackageFullName] = new("https://cdn.test/contoso.msix") }, "1.2.3.0");
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private sealed class Setup(InstallManager manager, AppSettings settings, StoreRequests store, FastDownloadTests.ScriptedServer cdn, FakePlatform platform)
    {
        public InstallManager Manager { get; } = manager;
        public AppSettings Settings { get; } = settings;
        public StoreRequests Store { get; } = store;
        public FastDownloadTests.ScriptedServer Cdn { get; } = cdn;
        public FakePlatform Platform { get; } = platform;
        public string Key => ResolvedPlanCache.Key(Id, StoreMarket.UnitedStates, "x64", Settings.PreferUserScope);
    }

    private Setup Create(TimeSpan? chunkDelay = null, bool cdnMissing = false, InternetState? internet = null, Action<Downloader>? tune = null, string? downloads = null)
    {
        var paths = new AppPaths(_dir);
        var settings = new AppSettings { DownloadFolder = downloads };
        var platform = new FakePlatform();
        var store = new StoreRequests();
        var cdn = new FastDownloadTests.ScriptedServer(_data)
        {
            ChunkDelay = (_, _) => chunkDelay ?? TimeSpan.Zero,
            Status = cdnMissing ? _ => HttpStatusCode.NotFound : null,
            // With no internet, nothing gets through.
            BeforeHeaders = internet is null ? null : (_, _, _) => internet.IsOnline ? Task.CompletedTask : throw new HttpRequestException("No such host is known. (cdn.test:443)"),
        };
        if (internet is not null) store.Offline = () => !internet.IsOnline;
        var service = new StoreService(new StoreHttp(store), platform, () => StoreMarket.UnitedStates);
        var downloader = internet is null ? new Downloader(cdn) : new Downloader(cdn) { Internet = internet, MaxRetryDelay = TimeSpan.FromMilliseconds(100) };
        tune?.Invoke(downloader);
        var manager = new InstallManager(service, platform, downloader, new LibraryStore(paths), () => settings, paths, a => a())
        {
            InternetRecheck = TimeSpan.FromMilliseconds(100),
        };
        return new Setup(manager, settings, store, cdn, platform);
    }

    private static async Task<InstallJob> Finished(InstallManager manager, Func<InstallManager, InstallJob> start)
    {
        var done = new TaskCompletionSource<InstallJob>(TaskCreationOptions.RunContinuationsAsynchronously);
        manager.JobFinished += j => done.TrySetResult(j);
        start(manager);
        return await done.Task.WaitAsync(TimeSpan.FromSeconds(60));
    }

    private static JobRequest Install => new() { Title = "Contoso App", ProductId = Id };

    [Fact]
    public async Task The_version_a_plan_found_ahead_installs_is_known_before_the_click()
    {
        var s = Create();
        Assert.Null(await s.Manager.PlannedVersionAsync(Id));

        await s.Manager.Plans.GetAsync(s.Key, _ => Task.FromResult<InstallSource>(_source), CancellationToken.None);

        Assert.Equal("1.2.3.0", await s.Manager.PlannedVersionAsync(Id));
        Assert.Empty(s.Store.Hosts);
    }

    [Fact]
    public async Task A_plan_that_could_not_be_found_names_no_version()
    {
        var s = Create();
        var search = new TaskCompletionSource<InstallSource>();
        var installing = s.Manager.Plans.GetAsync(s.Key, _ => search.Task, CancellationToken.None);
        var version = s.Manager.PlannedVersionAsync(Id);
        Assert.False(version.IsCompleted);

        search.SetException(new HttpRequestException("gone"));

        await Assert.ThrowsAsync<HttpRequestException>(() => installing);
        Assert.Null(await version);
    }

    [Fact]
    public async Task A_plan_found_ahead_of_time_downloads_without_asking_the_store()
    {
        var s = Create();
        await s.Manager.Plans.GetAsync(s.Key, _ => Task.FromResult<InstallSource>(_source), CancellationToken.None);

        var job = await Finished(s.Manager, m => m.Enqueue(Install));

        Assert.Equal(JobState.Completed, job.State);
        Assert.Empty(s.Store.Hosts);
        Assert.Equal(1, s.Platform.Installs);
        Assert.Equal("1.2.3.0", job.Version);
        // Installed: the plan is out of date now.
        Assert.False(s.Manager.Plans.Contains(s.Key));
    }

    private static JobRequest Update => new() { Title = "Contoso App", ProductId = Id, Kind = JobKind.Update };

    [Fact]
    public async Task An_update_whose_newest_version_for_this_pc_is_installed_downloads_nothing()
    {
        // The Store lists a newer version, but Windows Update's newest for this PC is installed already.
        var s = Create();
        s.Platform.Installed = new Version(1, 2, 3, 0);
        await s.Manager.Plans.GetAsync(s.Key, _ => Task.FromResult<InstallSource>(_source), CancellationToken.None);

        var job = await Finished(s.Manager, m => m.Enqueue(Update));

        Assert.Equal(JobState.Completed, job.State);
        Assert.True(job.WasUpToDate);
        Assert.Equal("1.2.3.0", job.Version);
        Assert.Equal(0, s.Cdn.Requests);
        Assert.Equal(0, s.Platform.Installs);
    }

    [Fact]
    public async Task An_update_to_a_newer_version_downloads_and_installs_it()
    {
        var s = Create();
        s.Platform.Installed = new Version(1, 2, 2, 0);
        await s.Manager.Plans.GetAsync(s.Key, _ => Task.FromResult<InstallSource>(_source), CancellationToken.None);

        var job = await Finished(s.Manager, m => m.Enqueue(Update));

        Assert.Equal(JobState.Completed, job.State);
        Assert.False(job.WasUpToDate);
        Assert.Equal(1, s.Platform.Installs);
        Assert.True(s.Cdn.Requests > 0);
    }

    [Fact]
    public async Task Resuming_carries_on_with_the_same_plan_and_the_bar_where_it_was()
    {
        var s = Create(chunkDelay: TimeSpan.FromMilliseconds(25));
        await s.Manager.Plans.GetAsync(s.Key, _ => Task.FromResult<InstallSource>(_source), CancellationToken.None);
        var job = s.Manager.Enqueue(Install);
        await WaitUntil(() => job.State == JobState.Downloading && job.Received > 256 * 1024);

        s.Manager.Pause(job);
        await WaitUntil(() => job.State == JobState.Paused);
        var kept = job.Progress;
        Assert.InRange(kept, 0.01, 0.99);
        // Even with nothing found ahead of time any more, the job has its own plan.
        s.Manager.Plans.Invalidate(s.Key);
        var requestsBefore = s.Cdn.Requests;

        var done = new TaskCompletionSource<InstallJob>(TaskCreationOptions.RunContinuationsAsynchronously);
        s.Manager.JobFinished += j => done.TrySetResult(j);
        s.Manager.Resume(job);
        // No "finding the files" and no empty bar: straight on from where it stopped.
        Assert.True(job.ProgressKnown);
        Assert.True(job.Progress >= kept - 0.001, $"bar went back from {kept} to {job.Progress}");
        Assert.True(job.StatusText == ProgressText.GettingReady || job.StatusText.StartsWith("Downloading", StringComparison.Ordinal), job.StatusText);

        await done.Task.WaitAsync(TimeSpan.FromSeconds(60));
        Assert.Equal(JobState.Completed, job.State);
        Assert.Empty(s.Store.Hosts);
        // Carried on from the bytes kept, not from the start.
        var resumed = s.Cdn.Log.Where(r => r.N > requestsBefore).ToList();
        Assert.NotEmpty(resumed);
        Assert.All(resumed, r => Assert.True(r.From > 0, $"asked from {r.From}"));
    }

    [Fact]
    public async Task A_job_saved_with_its_plan_carries_on_after_a_restart_without_finding_files_again()
    {
        var queue = Path.Combine(_dir, "jobs.json");
        JsonFile.Save(queue, new SavedQueue
        {
            Jobs = [new SavedJob { Request = Install, State = JobState.Downloading, QueuedAt = DateTime.Now, Plan = SavedPlan.From(_source, DateTime.UtcNow) }],
        }, DanStore.Core.Serialization.CoreJson.Default.SavedQueue);
        var s = Create();

        var job = await Finished(s.Manager, m =>
        {
            m.EnablePersistence(queue);
            return m.Jobs[0];
        });

        Assert.Equal(JobState.Completed, job.State);
        Assert.Equal(1, s.Platform.Installs);
        // At most the catalog entry was asked for again; never Windows Update.
        Assert.DoesNotContain(s.Store.Hosts, h => h.Contains("fe3", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void A_saved_plan_round_trips_through_the_queue_file()
    {
        var saved = SavedPlan.From(_source, new DateTime(2026, 12, 9, 10, 0, 0, DateTimeKind.Utc));
        var path = Path.Combine(_dir, "plan.json");
        JsonFile.Save(path, new SavedQueue { Jobs = [new SavedJob { Request = Install, Plan = saved }] }, DanStore.Core.Serialization.CoreJson.Default.SavedQueue);
        var loaded = JsonFile.Load(path, DanStore.Core.Serialization.CoreJson.Default.SavedQueue, () => new SavedQueue()).Jobs[0].Plan!;

        var source = loaded.ToSource()!;
        Assert.Equivalent(_source.Plan.Main, source.Plan.Main, strict: true);
        Assert.Equal(_source.Urls[_source.Plan.Main.PackageFullName], source.Urls[source.Plan.Main.PackageFullName]);
        Assert.Equal("1.2.3.0", source.Version);
        Assert.Equal(_source.Product.PackageFamilyName, source.Product.PackageFamilyName);
        Assert.Equal(saved.ResolvedUtc, loaded.ResolvedUtc);
    }

    [Fact]
    public async Task Links_found_earlier_that_stopped_working_are_found_again_once()
    {
        var s = Create(cdnMissing: true);
        await s.Manager.Plans.GetAsync(s.Key, _ => Task.FromResult<InstallSource>(_source), CancellationToken.None);

        var job = await Finished(s.Manager, m => m.Enqueue(Install));

        // The store (a fake that knows nothing) was asked again, and the job then failed instead of looping.
        Assert.Equal(JobState.Failed, job.State);
        Assert.Contains(s.Store.Hosts, h => h.Contains("displaycatalog", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(0, s.Platform.Installs);
        Assert.False(s.Manager.Plans.Contains(s.Key));
    }

    [Fact]
    public async Task The_overall_bar_counts_a_finished_job_until_the_batch_is_done()
    {
        var s = Create();
        await s.Manager.Plans.GetAsync(s.Key, _ => Task.FromResult<InstallSource>(_source), CancellationToken.None);
        var fractions = new ConcurrentQueue<double>();
        s.Manager.Overall.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(OverallProgress.Fraction)) fractions.Enqueue(s.Manager.Overall.Fraction);
        };

        await Finished(s.Manager, m => m.Enqueue(Install));
        await WaitUntil(() => !s.Manager.Overall.IsActive);

        Assert.Equal(1, s.Manager.Overall.Count);
        Assert.Equal(1, s.Manager.Overall.Fraction, 3);
        Assert.StartsWith("Installing 1 app", s.Manager.Overall.Text);
        var seen = fractions.ToList();
        for (var i = 1; i < seen.Count; i++) Assert.True(seen[i] >= seen[i - 1], $"went back from {seen[i - 1]} to {seen[i]}");
    }

    // ---- No internet ----

    [Fact]
    public async Task An_install_started_offline_waits_for_the_internet_then_carries_on()
    {
        var internet = new InternetState { IsOnline = false };
        var s = Create(internet: internet);
        await s.Manager.Plans.GetAsync(s.Key, _ => Task.FromResult<InstallSource>(_source), CancellationToken.None);
        var done = new TaskCompletionSource<InstallJob>(TaskCreationOptions.RunContinuationsAsynchronously);
        s.Manager.JobFinished += j => done.TrySetResult(j);

        var job = s.Manager.Enqueue(Install);
        await WaitUntil(() => job.WaitingForInternet);
        Assert.StartsWith(ProgressText.WaitingForInternet, job.StatusText);
        // Waiting isn't working: it doesn't keep the PC awake, and the tray says why it's still there.
        var work = BackgroundWork.Summarize([job]);
        Assert.Equal(1, work.Working);
        Assert.Equal(0, work.KeepingAwake);
        Assert.Equal("DanStore — waiting for the internet", BackgroundWork.TrayText(work));

        // Long past any patience, it's still waiting rather than failed.
        await Task.Delay(800);
        Assert.False(job.IsFinished, job.Error);

        internet.IsOnline = true;
        var finished = await done.Task.WaitAsync(TimeSpan.FromSeconds(60));
        Assert.Equal(JobState.Completed, finished.State);
        Assert.False(finished.WaitingForInternet);
        Assert.Equal(1, s.Platform.Installs);
    }

    [Fact]
    public async Task Finding_the_files_with_no_internet_waits_and_tries_again_once_it_is_back()
    {
        var internet = new InternetState { IsOnline = false };
        var s = Create(internet: internet);
        var done = new TaskCompletionSource<InstallJob>(TaskCreationOptions.RunContinuationsAsynchronously);
        s.Manager.JobFinished += j => done.TrySetResult(j);

        var job = s.Manager.Enqueue(Install);
        await WaitUntil(() => job.WaitingForInternet);
        Assert.Equal(JobState.Queued, job.State);
        Assert.Equal(ProgressText.WaitingForInternet, job.StatusText);
        await Task.Delay(300);
        Assert.False(job.IsFinished, job.Error);

        // Back online, and the Store has it now. (Asking can join one of the
        // job's own tries, still failing; the next ask is answered.)
        while (true)
        {
            try
            {
                await s.Manager.Plans.GetAsync(s.Key, _ => Task.FromResult<InstallSource>(_source), CancellationToken.None);
                break;
            }
            catch (HttpRequestException)
            {
            }
        }
        internet.IsOnline = true;
        var finished = await done.Task.WaitAsync(TimeSpan.FromSeconds(60));
        Assert.Equal(JobState.Completed, finished.State);
        Assert.Equal(1, s.Platform.Installs);
    }

    [Fact]
    public async Task With_the_internet_up_a_store_that_cant_be_reached_still_fails()
    {
        var s = Create(internet: new InternetState());
        s.Store.Offline = () => true;
        var job = await Finished(s.Manager, m => m.Enqueue(Install));
        Assert.Equal(JobState.Failed, job.State);
        Assert.False(job.WaitingForInternet);
    }

    [Fact]
    public async Task An_update_started_while_danstore_was_closed_leaves_the_app_open()
    {
        var s = Create();
        await s.Manager.Plans.GetAsync(s.Key, _ => Task.FromResult<InstallSource>(_source), CancellationToken.None);
        await Finished(s.Manager, m => m.Enqueue(Install));
        Assert.True(s.Platform.LastOptions!.ForceAppShutdown);

        s.Platform.Installed = new Version(1, 0, 0, 0);
        await s.Manager.Plans.GetAsync(s.Key, _ => Task.FromResult<InstallSource>(_source), CancellationToken.None);
        var quiet = await Finished(s.Manager, m => m.Enqueue(new JobRequest { Title = "Contoso App", ProductId = Id, Kind = JobKind.Update, KeepAppsOpen = true }));
        Assert.Equal(JobState.Completed, quiet.State);
        Assert.False(s.Platform.LastOptions!.ForceAppShutdown);
    }

    // ---- Failures on this PC, and a sign-in page ----

    /// <summary>A drive letter nothing is on.</summary>
    /// <summary>
    /// A download folder that isn't there and can't be made: on Windows, on a
    /// drive letter with no drive. Elsewhere, where there are no drive
    /// letters, inside something that is a file, which is also "not found".
    /// </summary>
    private static string MissingDrive()
    {
        if (!OperatingSystem.IsWindows()) return Path.Combine(Path.GetTempFileName(), "DanStore downloads");
        var used = DriveInfo.GetDrives().Select(d => char.ToUpperInvariant(d.Name[0])).ToHashSet();
        var letter = "QRSTUVWXYZ".First(c => !used.Contains(c));
        return $@"{letter}:\DanStore downloads";
    }

    [Fact]
    public async Task A_download_folder_on_a_drive_that_was_removed_is_not_called_a_network_problem()
    {
        var folder = MissingDrive();
        var s = Create(downloads: folder);
        await s.Manager.Plans.GetAsync(s.Key, _ => Task.FromResult<InstallSource>(_source), CancellationToken.None);

        var job = await Finished(s.Manager, m => m.Enqueue(Install));

        Assert.Equal(JobState.Failed, job.State);
        Assert.Equal($"The download folder {folder} isn't there any more. If it was on a drive that was removed, reconnect it or choose another folder in Settings.", job.Error);
        Assert.False(job.WaitingForInternet);
        Assert.Null(job.Fixes);
    }

    [Fact]
    public async Task A_full_drive_names_the_app_and_how_much_to_free()
    {
        var s = Create(tune: d => d.FreeSpace = _ => 1000);
        await s.Manager.Plans.GetAsync(s.Key, _ => Task.FromResult<InstallSource>(_source), CancellationToken.None);

        var job = await Finished(s.Manager, m => m.Enqueue(Install));

        Assert.Equal(JobState.Failed, job.State);
        Assert.Matches(@"^There isn't enough free space on (drive [A-Z]:|the drive) for Contoso App\. Free up .+, then select Retry\.$", job.Error);
    }

    [Fact]
    public async Task A_sign_in_page_shows_on_the_line_and_the_download_carries_on_once_signed_in()
    {
        var s = Create(tune: d => d.MaxRetryDelay = TimeSpan.FromMilliseconds(50));
        var signedIn = false;
        s.Cdn.SignInPage = () => !Volatile.Read(ref signedIn);
        await s.Manager.Plans.GetAsync(s.Key, _ => Task.FromResult<InstallSource>(_source), CancellationToken.None);
        var done = new TaskCompletionSource<InstallJob>(TaskCreationOptions.RunContinuationsAsynchronously);
        s.Manager.JobFinished += j => done.TrySetResult(j);

        var job = s.Manager.Enqueue(Install);
        await WaitUntil(() => job.StatusText == ProgressText.WaitingForSignIn);
        Assert.False(job.WaitingForInternet);
        Assert.False(job.IsFinished);

        Volatile.Write(ref signedIn, true);
        var finished = await done.Task.WaitAsync(TimeSpan.FromSeconds(60));
        Assert.Equal(JobState.Completed, finished.State);
        Assert.Equal(1, s.Platform.Installs);
    }

    [Fact]
    public async Task A_sign_in_page_that_stays_fails_with_what_to_do_not_damaged()
    {
        var s = Create(tune: d =>
        {
            d.MaxRetryDelay = TimeSpan.FromMilliseconds(50);
            d.Patience = TimeSpan.FromMilliseconds(300);
        });
        s.Cdn.SignInPage = () => true;
        await s.Manager.Plans.GetAsync(s.Key, _ => Task.FromResult<InstallSource>(_source), CancellationToken.None);

        var job = await Finished(s.Manager, m => m.Enqueue(Install));

        Assert.Equal(JobState.Failed, job.State);
        Assert.Equal(Downloader.SignInPage, job.Error);
        Assert.Equal(0, s.Platform.Installs);
    }

    [Fact]
    public async Task A_file_another_program_holds_is_said_plainly()
    {
        var s = Create();
        s.Platform.Fails = new IOException("The process cannot access the file because it is being used by another process.") { HResult = unchecked((int)0x80070020) };
        await s.Manager.Plans.GetAsync(s.Key, _ => Task.FromResult<InstallSource>(_source), CancellationToken.None);

        var job = await Finished(s.Manager, m => m.Enqueue(Install));

        Assert.Equal(JobState.Failed, job.State);
        Assert.Equal("Another program is using the downloaded file, often antivirus checking it. Wait a moment, then select Retry.", job.Error);
    }

    [Fact]
    public async Task Something_unexpected_is_said_without_dotnets_words()
    {
        var s = Create();
        s.Platform.Fails = new InvalidOperationException("Collection was modified; enumeration operation may not execute.");
        await s.Manager.Plans.GetAsync(s.Key, _ => Task.FromResult<InstallSource>(_source), CancellationToken.None);

        var job = await Finished(s.Manager, m => m.Enqueue(Install));

        Assert.Equal(JobState.Failed, job.State);
        Assert.Equal("Something unexpected stopped this. Select Retry. If it happens again, select Open log in Settings and send the log to us from danstore.kavangi.co.ke/contact.", job.Error);
        Assert.DoesNotContain("Collection", job.Error);
    }

    [Fact]
    public async Task Danstores_own_update_waits_for_an_app_being_installed()
    {
        var s = Create();
        var install = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        s.Platform.Installing = install.Task;
        await s.Manager.Plans.GetAsync(s.Key, _ => Task.FromResult<InstallSource>(_source), CancellationToken.None);
        var done = new TaskCompletionSource<InstallJob>(TaskCreationOptions.RunContinuationsAsynchronously);
        s.Manager.JobFinished += j => done.TrySetResult(j);
        Assert.Null(s.Manager.InstallingNow);
        await s.Manager.WaitForInstallsAsync(_ => Assert.Fail("nothing is installing"), CancellationToken.None);

        var job = s.Manager.Enqueue(Install);
        await WaitUntil(() => job.State == JobState.Installing);
        Assert.Same(job, s.Manager.InstallingNow);
        var waitedFor = new ConcurrentQueue<string>();
        var waiting = s.Manager.WaitForInstallsAsync(j => waitedFor.Enqueue(j.Title), CancellationToken.None);
        await Task.Delay(100);
        Assert.False(waiting.IsCompleted);
        Assert.Equal(new[] { "Contoso App" }, waitedFor);

        install.SetResult();
        await waiting.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal(JobState.Completed, (await done.Task.WaitAsync(TimeSpan.FromSeconds(30))).State);
        Assert.Null(s.Manager.InstallingNow);
    }

    [Theory]
    [InlineData("dns", true)]
    [InlineData("status", false)]
    [InlineData("store-dns", true)]
    [InlineData("store-404", false)]
    [InlineData("disk-full", false)]
    [InlineData("blocked", false)]
    public void Only_a_failure_to_reach_the_network_counts_as_no_internet(string what, bool network)
    {
        Exception ex = what switch
        {
            "dns" => new HttpRequestException("No such host is known."),
            "status" => new HttpRequestException("Not found", null, HttpStatusCode.NotFound),
            "store-dns" => new StoreServiceException("Couldn't reach the Store.", null, new HttpRequestException("No such host is known.")),
            "store-404" => new StoreServiceException("Not found.", 404),
            "disk-full" => new DownloadFailedException("There isn't enough space.", new IOException("full") { HResult = unchecked((int)0x80070070) }),
            _ => new InstallBlockedException("Not for this PC."),
        };
        Assert.Equal(network, InstallManager.IsNetworkFailure(ex));
    }

    [Fact]
    public void A_file_on_this_pc_or_a_sign_in_page_is_told_apart_from_no_internet()
    {
        Assert.False(InstallManager.IsNetworkFailure(new DownloadFailedException("locked", new IOException("in use") { HResult = unchecked((int)0x80070020) })));
        Assert.False(InstallManager.IsNetworkFailure(new DownloadFailedException("gone", new DirectoryNotFoundException("no folder"))));
        Assert.False(InstallManager.IsNetworkFailure(new DownloadFailedException("denied", new UnauthorizedAccessException())));
        // Offline, a sign-in page waits for the internet like any lost connection.
        Assert.True(InstallManager.IsNetworkFailure(new DownloadFailedException(Downloader.SignInPage, new SignInPageException("a web page"))));
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (!condition())
        {
            if (watch.Elapsed > TimeSpan.FromSeconds(30)) Assert.Fail("timed out waiting");
            await Task.Delay(5);
        }
    }

    /// <summary>The Store's servers, knowing nothing: every request is answered 404 and noted.</summary>
    private sealed class StoreRequests : HttpMessageHandler
    {
        public ConcurrentQueue<string> Hosts { get; } = new();
        /// <summary>While true, the Store can't be reached at all.</summary>
        public Func<bool>? Offline { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (Offline?.Invoke() == true) throw new HttpRequestException("No such host is known. (storeedgefd.dsx.mp.microsoft.com:443)");
            Hosts.Enqueue(request.RequestUri!.Host);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("") });
        }
    }

    private sealed class FakePlatform : IPlatform
    {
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
        /// <summary>The version of Contoso App installed, or null.</summary>
        public Version? Installed { get; set; }
        public Version? GetPackageVersion(string packageFamilyName) => packageFamilyName == "Contoso.App_8wekyb3d8bbwe" ? Installed : null;

        public PackageInstallOptions? LastOptions { get; private set; }

        /// <summary>Awaited while Windows "installs": holds a job in Installing.</summary>
        public Task? Installing { get; set; }

        /// <summary>Thrown by the install instead of installing.</summary>
        public Exception? Fails { get; set; }

        public async Task InstallPackageAsync(string packagePath, IReadOnlyList<string> dependencyPaths, PackageInstallOptions options, InstallProgress progress, CancellationToken ct)
        {
            Interlocked.Increment(ref Installs);
            LastOptions = options;
            progress(0.5);
            if (Installing is { } installing) await installing.WaitAsync(ct);
            if (Fails is { } fails) throw fails;
            progress(1);
        }

        public Task<int> RunInstallerAsync(string fileName, string? arguments, bool elevate, CancellationToken ct) => Task.FromResult(0);
        public Task UninstallAsync(InstalledApp app, CancellationToken ct) => Task.CompletedTask;
        public Task LaunchAsync(InstalledApp app) => Task.CompletedTask;
        public void OpenFolder(string path) { }
        public void OpenUri(string uri) { }
        public Task<IReadOnlyList<SystemCheckItem>> CheckAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<SystemCheckItem>>([]);
        public Task<RepairResult> RepairAsync(IReadOnlyCollection<WindowsFix> fixes, CancellationToken ct) => Task.FromResult(new RepairResult(true, false, "Fixed."));
    }
}
