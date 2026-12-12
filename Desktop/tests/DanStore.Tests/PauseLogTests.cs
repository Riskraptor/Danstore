using System.Diagnostics;
using System.Globalization;
using System.Net;
using DanStore.Core;
using DanStore.Core.Downloads;
using DanStore.Core.Jobs;
using DanStore.Core.Library;
using DanStore.Core.Platform;
using DanStore.Core.Settings;
using DanStore.Core.Store;
using FakePlatform = DanStore.Tests.DownloadsQueueTests.FakePlatform;

namespace DanStore.Tests;

/// <summary>
/// Whatever paused a job says so in danstore.log, one line naming the app:
/// the user (and which Pause), or DanStore closing. A job still paused from
/// last time is named at the start too.
/// </summary>
[Collection(DownloadsQueueTests.LogCollection)]
public sealed class PauseLogTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "danstore-tests", Guid.NewGuid().ToString("N"));

    public PauseLogTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private string QueueFile => Path.Combine(_dir, "jobs.json");

    private sealed class NoStore : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("") });
    }

    /// <summary>
    /// The UI thread, as the manager sees it: changes run at once, unless held
    /// (as when the UI thread is busy), when they wait until released. A job
    /// being paused then stays in its state while it stops.
    /// </summary>
    private sealed class UiThread
    {
        private readonly Lock _gate = new();
        private readonly Queue<Action> _held = new();
        private bool _holding;

        public void Post(Action change)
        {
            lock (_gate)
            {
                if (_holding)
                {
                    _held.Enqueue(change);
                    return;
                }
            }
            change();
        }

        public void Hold()
        {
            lock (_gate) _holding = true;
        }

        public int Waiting
        {
            get { lock (_gate) return _held.Count; }
        }

        public void Release()
        {
            List<Action> run;
            lock (_gate)
            {
                _holding = false;
                run = [.. _held];
                _held.Clear();
            }
            foreach (var change in run) change();
        }
    }

    private InstallManager Manager(FakePlatform platform, Action<Action>? post = null)
    {
        var settings = new AppSettings();
        var paths = new AppPaths(_dir);
        var store = new StoreService(new StoreHttp(new NoStore()), platform, () => StoreMarket.UnitedStates);
        return new InstallManager(store, platform, new Downloader(new FastDownloadTests.ScriptedServer(new byte[4096])), new LibraryStore(paths), () => settings, paths, post ?? (a => a()))
        {
            BusyRetryDelay = TimeSpan.FromMilliseconds(10),
            Network = new NetworkCheck(resolve: (_, _) => Task.FromResult(new[] { IPAddress.Parse("23.45.67.89") }), readHosts: () => null),
        };
    }

    private JobRequest LocalPackage(string name)
    {
        var path = Path.Combine(_dir, name + ".msix");
        File.WriteAllText(path, "package");
        return new JobRequest { Title = name, Kind = JobKind.LocalPackage, LocalPath = path };
    }

    private static string ReadLog(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private static List<string> LinesAbout(string log, string title) =>
        ReadLog(log).Split(Environment.NewLine).Where(l => l.Contains($" {title}", StringComparison.Ordinal) && l.Contains("paused", StringComparison.OrdinalIgnoreCase)).ToList();

    private static async Task Until(Func<bool> condition, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(condition))] string what = "")
    {
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException($"Still waiting for: {what}");
            await Task.Delay(10);
        }
    }

    [Fact]
    public async Task Each_pause_says_in_the_log_which_app_and_why()
    {
        var log = Path.Combine(_dir, "danstore.log");
        Log.Initialize(log);
        // A PC that writes "2,1" for 2.1: the log still says "2.1 s".
        var culture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo("de-DE");
        var platform = new FakePlatform { Proceed = new SemaphoreSlim(0) };
        var manager = Manager(platform);
        manager.EnablePersistence(QueueFile);
        try
        {
            // Alpha installs (held there); Bravo, Charlie and Delta wait their turn behind it.
            var alpha = manager.Enqueue(LocalPackage("Alpha"));
            await Until(() => alpha.State == JobState.Installing);
            var bravo = manager.Enqueue(LocalPackage("Bravo"));
            var charlie = manager.Enqueue(LocalPackage("Charlie"));
            var delta = manager.Enqueue(LocalPackage("Delta"));
            await Until(() => new[] { bravo, charlie, delta }.All(j => j.StatusText == ProgressText.WaitingForInstall));

            // The user pauses Bravo on the Downloads page, and Delta somewhere nobody said.
            manager.Pause(bravo, "Pause on the Downloads page");
            manager.Pause(delta);
            await Until(() => bravo.State == JobState.Paused && delta.State == JobState.Paused);
            var bravoLines = LinesAbout(log, "Bravo");
            Assert.Single(bravoLines);
            Assert.Matches(@"INFO Bravo: paused by the user \(Pause on the Downloads page\) while waiting its turn, \d+\.\d s after it started\.$", bravoLines[0]);
            Assert.Matches(@"INFO Delta: paused by the user \(Pause\) while waiting its turn, \d+\.\d s after it started\.$", Assert.Single(LinesAbout(log, "Delta")));
            // Pausing what is already paused is nothing, and says nothing.
            manager.Pause(bravo, "Pause all on the Updates page");
            Assert.Single(LinesAbout(log, "Bravo"));

            // The tray's "Pause all and quit", then DanStore closing: Charlie is paused once, and says it carries on.
            manager.PauseForQuit();
            manager.Shutdown(TimeSpan.FromSeconds(10));
            Assert.Matches(@"INFO Charlie: paused because DanStore is closing, while waiting its turn, \d+\.\d s after it started; it carries on at the next start\.$", Assert.Single(LinesAbout(log, "Charlie")));
            // The install under way is left to finish, so nothing paused it.
            Assert.Empty(LinesAbout(log, "Alpha"));
            Assert.Single(LinesAbout(log, "Bravo"));

            // Next start: Charlie carries on, and Bravo and Delta are named as still paused.
            var next = Manager(new FakePlatform { Proceed = new SemaphoreSlim(0) });
            next.EnablePersistence(QueueFile);
            Assert.Contains("Still paused from last time, until resumed: Bravo, Delta", ReadLog(log));
            foreach (var job in next.Jobs.Where(j => j.CanCancel).ToList()) next.Cancel(job);
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
            foreach (var job in manager.Jobs.Where(j => j.CanCancel).ToList()) manager.Cancel(job);
            platform.Proceed.Release(4);
        }
    }

    /// <summary>Alpha installing (held there), and Bravo waiting its turn behind it.</summary>
    private async Task<(InstallManager Manager, FakePlatform Platform, InstallJob Bravo)> BravoWaitingAsync(UiThread? ui = null)
    {
        var platform = new FakePlatform { Proceed = new SemaphoreSlim(0) };
        var manager = Manager(platform, ui is null ? null : ui.Post);
        manager.EnablePersistence(QueueFile);
        var alpha = manager.Enqueue(LocalPackage("Alpha"));
        await Until(() => alpha.State == JobState.Installing);
        var bravo = manager.Enqueue(LocalPackage("Bravo"));
        await Until(() => bravo.StatusText == ProgressText.WaitingForInstall);
        return (manager, platform, bravo);
    }

    private static void CleanUp(InstallManager manager, FakePlatform platform)
    {
        foreach (var job in manager.Jobs.Where(j => j.CanCancel).ToList()) manager.Cancel(job);
        platform.Proceed!.Release(4);
    }

    [Fact]
    public async Task A_second_Pause_while_the_first_takes_effect_says_nothing_more()
    {
        var log = Path.Combine(_dir, "danstore.log");
        Log.Initialize(log);
        var ui = new UiThread();
        var (manager, platform, bravo) = await BravoWaitingAsync(ui);
        try
        {
            // Two Pauses before the first has taken effect (Bravo still shows as waiting).
            ui.Hold();
            manager.Pause(bravo, "Pause on the Updates page");
            Assert.True(bravo.CanPause);
            manager.Pause(bravo, "Pause all on the Updates page");
            ui.Release();
            await Until(() => bravo.State == JobState.Paused);

            // One line, naming the Pause that did it.
            Assert.Contains("(Pause on the Updates page)", Assert.Single(LinesAbout(log, "Bravo")));
        }
        finally
        {
            ui.Release();
            CleanUp(manager, platform);
        }
    }

    [Fact]
    public async Task A_job_the_user_paused_stays_paused_when_DanStore_closes_as_it_stops()
    {
        var log = Path.Combine(_dir, "danstore.log");
        Log.Initialize(log);
        var ui = new UiThread();
        var (manager, platform, bravo) = await BravoWaitingAsync(ui);
        try
        {
            // The user pauses Bravo, and DanStore closes while Bravo is still stopping.
            ui.Hold();
            manager.Pause(bravo, "Pause on the Downloads page");
            manager.PauseForQuit();
            ui.Release();
            await Until(() => bravo.State == JobState.Paused);
            manager.Shutdown(TimeSpan.FromSeconds(10));

            // Saved as paused, not as one to carry on: the user's pause isn't lost.
            Assert.Equal(JobState.Paused, InstallManager.SavedState(bravo));
            Assert.DoesNotContain(LinesAbout(log, "Bravo"), l => l.Contains("DanStore is closing", StringComparison.Ordinal));
            var next = Manager(new FakePlatform { Proceed = new SemaphoreSlim(0) });
            next.EnablePersistence(QueueFile);
            Assert.Equal(JobState.Paused, next.Jobs.Single(j => j.Title == "Bravo").State);
            Assert.Contains("Still paused from last time, until resumed: Bravo", ReadLog(log));
            foreach (var job in next.Jobs.Where(j => j.CanCancel).ToList()) next.Cancel(job);
        }
        finally
        {
            ui.Release();
            CleanUp(manager, platform);
        }
    }

    [Fact]
    public async Task A_job_the_user_paused_stays_paused_when_DanStore_closes_before_the_pause_shows()
    {
        var log = Path.Combine(_dir, "danstore.log");
        Log.Initialize(log);
        var ui = new UiThread();
        var (manager, platform, bravo) = await BravoWaitingAsync(ui);
        try
        {
            // The user pauses Bravo, and DanStore closes at once: the UI thread,
            // busy closing, still shows Bravo waiting when the queue is saved.
            ui.Hold();
            manager.Pause(bravo, "Pause on the Downloads page");
            manager.Shutdown(TimeSpan.FromSeconds(10));
            Assert.Equal(JobState.Queued, bravo.State);

            // Saved as paused: it waits for Resume at the next start.
            Assert.Equal(JobState.Paused, InstallManager.SavedState(bravo));
            Assert.DoesNotContain(LinesAbout(log, "Bravo"), l => l.Contains("DanStore is closing", StringComparison.Ordinal));
            var next = Manager(new FakePlatform { Proceed = new SemaphoreSlim(0) });
            next.EnablePersistence(QueueFile);
            Assert.Equal(JobState.Paused, next.Jobs.Single(j => j.Title == "Bravo").State);
            Assert.Contains("Still paused from last time, until resumed: Bravo", ReadLog(log));
            foreach (var job in next.Jobs.Where(j => j.CanCancel).ToList()) next.Cancel(job);
        }
        finally
        {
            ui.Release();
            CleanUp(manager, platform);
        }
    }

    [Fact]
    public async Task A_job_the_user_cancelled_does_not_come_back_when_DanStore_closes_as_it_stops()
    {
        var log = Path.Combine(_dir, "danstore.log");
        Log.Initialize(log);
        var ui = new UiThread();
        var (manager, platform, bravo) = await BravoWaitingAsync(ui);
        try
        {
            // The user cancels Bravo, and DanStore closes before the UI thread
            // shows it cancelled. (A Pause all while it stops changes nothing.)
            ui.Hold();
            manager.Cancel(bravo);
            manager.Pause(bravo, "Pause all on the Updates page");
            manager.Shutdown(TimeSpan.FromSeconds(10));
            Assert.False(bravo.IsFinished);

            // Not paused for the quit, nor saved as one to carry on: it stays cancelled.
            Assert.Equal(JobState.Cancelled, InstallManager.SavedState(bravo));
            var next = Manager(new FakePlatform { Proceed = new SemaphoreSlim(0) });
            next.EnablePersistence(QueueFile);
            Assert.Equal(JobState.Cancelled, next.Jobs.Single(j => j.Title == "Bravo").State);
            // Only Alpha, whose install DanStore left to finish, carries on.
            Assert.Contains("Resuming 1 job(s) from last time: Alpha", ReadLog(log));
            Assert.DoesNotContain(ReadLog(log).Split(Environment.NewLine), l => l.Contains("from last time", StringComparison.Ordinal) && l.Contains("Bravo", StringComparison.Ordinal));
            Assert.Empty(LinesAbout(log, "Bravo"));
            foreach (var job in next.Jobs.Where(j => j.CanCancel).ToList()) next.Cancel(job);
        }
        finally
        {
            ui.Release();
            CleanUp(manager, platform);
        }
    }

    [Fact]
    public async Task A_Cancel_while_a_pause_is_still_on_its_way_to_the_screen_cancels()
    {
        var log = Path.Combine(_dir, "danstore.log");
        Log.Initialize(log);
        var ui = new UiThread();
        var (manager, platform, bravo) = await BravoWaitingAsync(ui);
        try
        {
            // The user pauses Bravo; it stops at once, but the UI thread is busy, so
            // "Paused" hasn't reached the screen when the user changes their mind
            // and selects Cancel.
            ui.Hold();
            manager.Pause(bravo, "Pause on the Downloads page");
            await Until(() => ui.Waiting > 0);
            manager.Cancel(bravo);
            ui.Release();

            // The later choice wins: cancelled on screen and in the saved queue alike.
            Assert.Equal(JobState.Cancelled, bravo.State);
            Assert.Equal(JobState.Cancelled, InstallManager.SavedState(bravo));
        }
        finally
        {
            ui.Release();
            CleanUp(manager, platform);
        }
    }

    private static List<string> Ignored(string log, string title) =>
        ReadLog(log).Split(Environment.NewLine).Where(l => l.Contains($" {title}: ignored", StringComparison.Ordinal)).ToList();

    [Fact]
    public async Task A_Pause_just_after_a_click_on_the_rows_own_Update_or_Resume_is_taken_for_a_double_click_and_ignored()
    {
        var log = Path.Combine(_dir, "danstore.log");
        Log.Initialize(log);
        var (manager, platform, bravo) = await BravoWaitingAsync();
        try
        {
            // The row's Pause, where its Update button was, a moment after Update was clicked.
            bravo.NoteStartClick("Update");
            Assert.False(manager.PauseUnlessDoubleClick(bravo, "Pause on the Updates page"));
            Assert.False(bravo.PauseRequested);
            Assert.Equal(JobState.Queued, bravo.State);
            Assert.Matches(@"INFO Bravo: ignored Pause on the Updates page \d+ ms after Update was clicked in the same spot \(a double click\)\.$", Assert.Single(Ignored(log, "Bravo")));
            Assert.Empty(LinesAbout(log, "Bravo"));

            // More than a second after the click, it pauses.
            bravo.LastStartClick = Stopwatch.GetTimestamp() - 2 * Stopwatch.Frequency;
            Assert.True(manager.PauseUnlessDoubleClick(bravo, "Pause on the Updates page"));
            await Until(() => bravo.State == JobState.Paused);
            Assert.Contains("paused by the user (Pause on the Updates page)", Assert.Single(LinesAbout(log, "Bravo")));

            // Resume, where Pause shows up next (on the Downloads page too): a Pause at once is ignored, and says after what.
            manager.ResumeClicked(bravo);
            Assert.Equal(JobState.Queued, bravo.State);
            Assert.False(manager.PauseUnlessDoubleClick(bravo, "Pause on the Downloads page"));
            Assert.False(bravo.PauseRequested);
            Assert.Matches(@"INFO Bravo: ignored Pause on the Downloads page \d+ ms after Resume was clicked in the same spot \(a double click\)\.$", Ignored(log, "Bravo").Last());
        }
        finally
        {
            CleanUp(manager, platform);
        }
    }

    [Fact]
    public async Task A_Pause_just_after_Update_all_or_Resume_all_pauses()
    {
        var log = Path.Combine(_dir, "danstore.log");
        Log.Initialize(log);
        var (manager, platform, bravo) = await BravoWaitingAsync();
        try
        {
            // Update all started Bravo a moment ago, and the user pauses its row at once: no button was clicked there.
            bravo.StartedTimestamp = Stopwatch.GetTimestamp();
            Assert.True(manager.PauseUnlessDoubleClick(bravo, "Pause on the Updates page"));
            await Until(() => bravo.State == JobState.Paused);

            // Resume all, then the row's Pause at once: it pauses again.
            manager.Resume(bravo);
            Assert.True(manager.PauseUnlessDoubleClick(bravo, "Pause on the Updates page"));
            await Until(() => bravo.State == JobState.Paused);
            Assert.Equal(2, LinesAbout(log, "Bravo").Count);
            Assert.Empty(Ignored(log, "Bravo"));
        }
        finally
        {
            CleanUp(manager, platform);
        }
    }
}
