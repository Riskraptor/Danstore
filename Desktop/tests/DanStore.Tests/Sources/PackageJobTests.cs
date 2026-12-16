using System.Net;
using DanStore.Core.Downloads;
using DanStore.Core.Jobs;
using DanStore.Core.Library;
using DanStore.Core.Settings;
using DanStore.Core.Sources;
using DanStore.Core.Store;

namespace DanStore.Tests.Sources;

/// <summary>
/// A package from another source goes through the same Downloads queue as a
/// Store app: one line per package, one install at a time, and its source's
/// own words when it's done or fails.
/// </summary>
public sealed class PackageJobTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "danstore-packagejobs-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (DirectoryNotFoundException) { }
    }

    private sealed class NoStore : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("") });
    }

    private InstallManager Manager(AppSettings? settings = null)
    {
        settings ??= new AppSettings();
        var paths = new AppPaths(_dir);
        var platform = new DownloadsQueueTests.FakePlatform();
        var store = new StoreService(new StoreHttp(new NoStore()), platform, () => StoreMarket.UnitedStates);
        return new InstallManager(store, platform, new Downloader(new NoStore()), new LibraryStore(paths), () => settings, paths, a => a());
    }

    private static async Task Until(Func<bool> condition)
    {
        for (var i = 0; i < 400 && !condition(); i++) await Task.Delay(25);
        Assert.True(condition());
    }

    [Fact]
    public async Task A_winget_install_runs_with_winget_and_finishes_in_its_words()
    {
        var manager = Manager(new AppSettings { InstallForAllUsers = true });
        PackageOperation? ran = null;
        manager.RunPackage = (operation, progress, ct) =>
        {
            ran = operation;
            progress?.Report(new OperationProgress("Downloading 50%", 0.5));
            return Task.FromResult(OperationResult.Done("Git was installed."));
        };
        var job = manager.Enqueue(JobRequest.ForPackage(new("winget", "Git.Git"), "Git"));
        await Until(() => job.IsFinished);

        Assert.Equal(JobState.Completed, job.State);
        Assert.Equal("Git was installed.", job.StatusText);
        // "Make Store apps available to everyone" is about Store apps: winget installs the way it normally would.
        Assert.Equal((OperationKind.Install, new PackageRef("winget", "Git.Git"), "Git", InstallScope.Default), (ran!.Kind, ran.Package, ran.Title, ran.Scope));
    }

    [Fact]
    public async Task A_failure_shows_the_sources_plain_words()
    {
        var manager = Manager();
        manager.RunPackage = (_, _, _) => Task.FromResult(OperationResult.Failed("Git is open. Close it and try again.", unchecked((int)0x8A150101)));
        var job = manager.Enqueue(JobRequest.ForPackage(new("winget", "Git.Git"), "Git", JobKind.Update));
        await Until(() => job.IsFinished);

        Assert.Equal(JobState.Failed, job.State);
        Assert.Equal("Git is open. Close it and try again.", job.Error);
        // The code as winget's documentation writes it, never a raw negative number.
        Assert.Equal("Error code 0x8A150101", job.ErrorDetails);
    }

    [Fact]
    public async Task The_same_package_asked_for_twice_is_one_line()
    {
        var manager = Manager();
        var gate = new TaskCompletionSource<OperationResult>();
        manager.RunPackage = (_, _, _) => gate.Task;
        var first = manager.Enqueue(JobRequest.ForPackage(new("kavangi", "dannify"), "Dannify"));
        var second = manager.Enqueue(JobRequest.ForPackage(new("kavangi", "dannify"), "Dannify"));
        Assert.Same(first, second);
        gate.SetResult(OperationResult.Done("Dannify was installed."));
        await Until(() => first.IsFinished);
        Assert.Single(manager.Jobs);
    }

    [Fact]
    public async Task Package_installs_take_turns()
    {
        var manager = Manager();
        var running = 0;
        var most = 0;
        manager.RunPackage = async (_, _, _) =>
        {
            most = Math.Max(most, Interlocked.Increment(ref running));
            await Task.Delay(80);
            Interlocked.Decrement(ref running);
            return OperationResult.Done("done");
        };
        var jobs = new[] { "Git.Git", "7zip.7zip", "VideoLAN.VLC" }.Select(id => manager.Enqueue(JobRequest.ForPackage(new("winget", id), id))).ToList();
        await Until(() => jobs.All(j => j.IsFinished));
        Assert.Equal(1, most);
    }

    [Fact]
    public async Task A_running_installer_is_never_stopped_halfway()
    {
        var manager = Manager();
        var gate = new TaskCompletionSource<OperationResult>();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationToken given = default;
        manager.RunPackage = (_, _, ct) =>
        {
            given = ct;
            started.TrySetResult();
            return gate.Task;
        };
        var job = manager.Enqueue(JobRequest.ForPackage(new("winget", "Docker.DockerDesktop"), "Docker Desktop", JobKind.Update));
        // Once the installer has started (not as soon as State says Installing:
        // this thread can read the job while the change to Installing is half made).
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.False(job.CanCancel);
        Assert.False(job.CanPause);
        Assert.Equal(InstallManager.PackageRunningHint, job.StopHint);
        Assert.False(given.CanBeCanceled);
        manager.Cancel(job);
        gate.SetResult(OperationResult.Done("Docker Desktop was updated."));
        await Until(() => job.IsFinished);
        Assert.Equal(JobState.Completed, job.State);
        Assert.Null(job.StopHint);
    }

    [Fact]
    public async Task A_waiting_line_can_still_be_cancelled()
    {
        var manager = Manager();
        var first = new TaskCompletionSource<OperationResult>();
        manager.RunPackage = (_, _, _) => first.Task;
        var running = manager.Enqueue(JobRequest.ForPackage(new("winget", "Git.Git"), "Git"));
        await Until(() => running.State == JobState.Installing);
        var waiting = manager.Enqueue(JobRequest.ForPackage(new("winget", "7zip.7zip"), "7-Zip"));
        Assert.True(waiting.CanCancel);
        manager.Cancel(waiting);
        await Until(() => waiting.IsFinished);
        Assert.Equal(JobState.Cancelled, waiting.State);
        first.SetResult(OperationResult.Done("Git was installed."));
        await Until(() => running.IsFinished);
    }

    [Fact]
    public async Task An_installer_that_goes_quiet_suggests_looking_for_a_permission_prompt()
    {
        var manager = Manager();
        manager.QuietInstallerHintAfter = TimeSpan.FromMilliseconds(50);
        var gate = new TaskCompletionSource<OperationResult>();
        manager.RunPackage = (_, progress, _) =>
        {
            progress?.Report(new OperationProgress("Starting package install..."));
            return gate.Task;
        };
        var job = manager.Enqueue(JobRequest.ForPackage(new("winget", "Wibu-Systems.CodeMeterRuntimeKit"), "CodeMeter Runtime Kit", JobKind.Update));
        await Until(() => job.StatusText?.Contains(InstallManager.PermissionHint) == true);
        Assert.StartsWith("Starting package install", job.StatusText);
        gate.SetResult(OperationResult.Done("CodeMeter Runtime Kit was updated."));
        await Until(() => job.IsFinished);
        Assert.Equal("CodeMeter Runtime Kit was updated.", job.StatusText);
    }

    [Fact]
    public async Task A_package_job_whose_installer_was_running_when_DanStore_closed_isnt_run_again()
    {
        var file = Path.Combine(_dir, "jobs.json");
        var manager = Manager();
        manager.EnablePersistence(file);
        var gate = new TaskCompletionSource<OperationResult>();
        manager.RunPackage = (_, _, _) => gate.Task;
        var job = manager.Enqueue(JobRequest.ForPackage(new("winget", "Docker.DockerDesktop"), "Docker Desktop", JobKind.Update));
        await Until(() => job.State == JobState.Installing && SavedAs(file, "Installing"));

        // DanStore closes here; at the next start the line says what happened instead of running it twice.
        var next = Manager();
        var ran = false;
        next.RunPackage = (_, _, _) => { ran = true; return Task.FromResult(OperationResult.Done("again")); };
        next.EnablePersistence(file);
        var restored = Assert.Single(next.Jobs);
        Assert.Equal(JobState.Failed, restored.State);
        Assert.StartsWith("DanStore closed while the installer was running", restored.Error);
        await Task.Delay(100);
        Assert.False(ran);
        gate.SetResult(OperationResult.Done("Docker Desktop was updated."));
    }

    /// <summary>
    /// Whether the saved queue says this yet (it may be mid-write: then not yet).
    /// Read the way DanStore's own readers would be, letting the writer swap the
    /// file in meanwhile: a plain read makes that swap fail on Windows.
    /// </summary>
    private static bool SavedAs(string file, string text)
    {
        try
        {
            if (!File.Exists(file)) return false;
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd().Contains(text);
        }
        catch (IOException)
        {
            return false;
        }
    }

    [Fact]
    public async Task A_failure_shows_the_tools_own_last_words_and_its_code_as_documented()
    {
        var manager = Manager();
        manager.RunPackage = (_, _, _) => Task.FromResult(OperationResult.Failed("winget couldn't update Docker Desktop. Details has what it said.",
            unchecked((int)0x8A150006), "Found Docker Desktop [Docker.DockerDesktop]\n████ 100%\nStarting package install...\nInstaller failed with exit code: 1603"));
        var job = manager.Enqueue(JobRequest.ForPackage(new("winget", "Docker.DockerDesktop"), "Docker Desktop", JobKind.Update));
        await Until(() => job.IsFinished);
        Assert.Equal("It said: Found Docker Desktop [Docker.DockerDesktop] Starting package install... Installer failed with exit code: 1603. Error code 0x8A150006", job.ErrorDetails);
        Assert.DoesNotContain("-1978", job.Error);
    }

    [Fact]
    public async Task An_install_that_needs_a_restart_says_so_when_it_finishes()
    {
        var manager = Manager();
        manager.RunPackage = (_, _, _) => Task.FromResult(OperationResult.Done("Git was installed.") with { NeedsRestart = true });
        var job = manager.Enqueue(JobRequest.ForPackage(new("winget", "Git.Git"), "Git"));
        await Until(() => job.IsFinished);
        Assert.Equal("Restart your PC to finish.", job.FollowUp);
    }

    [Fact]
    public async Task Nothing_to_install_is_up_to_date_not_updated()
    {
        var manager = Manager();
        manager.RunPackage = (_, _, _) => Task.FromResult(OperationResult.Done("winget has no newer version of Antigravity that installs on this PC.") with { NothingChanged = true });
        var job = manager.Enqueue(JobRequest.ForPackage(new("winget", "Google.Antigravity"), "Antigravity", JobKind.Update));
        await Until(() => job.IsFinished);
        Assert.True(job.WasUpToDate);
    }

    [Fact]
    public async Task Without_sources_a_package_job_fails_plainly()
    {
        var job = Manager().Enqueue(JobRequest.ForPackage(new("scoop", "extras/vlc"), "VLC"));
        await Until(() => job.IsFinished);
        Assert.Equal(JobState.Failed, job.State);
        Assert.Equal("VLC comes from scoop, which this copy of DanStore can't use.", job.Error);
    }

    [Theory]
    [InlineData(null, "winget", true)]
    [InlineData(null, "npm", false)]
    [InlineData("npm", "npm", true)]
    [InlineData("winget", "winget", false)]
    public void App_sources_start_on_and_developer_tools_off_until_the_person_chooses(string? chosen, string id, bool on)
    {
        Dictionary<string, bool>? choices = chosen is null ? null : new() { [chosen] = !DefaultSources.IsOnByDefault(chosen) };
        Assert.Equal(on, DefaultSources.IsOn(id, choices));
    }
}
