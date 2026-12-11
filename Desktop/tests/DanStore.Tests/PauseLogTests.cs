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

    private InstallManager Manager(FakePlatform platform)
    {
        var settings = new AppSettings();
        var paths = new AppPaths(_dir);
        var store = new StoreService(new StoreHttp(new NoStore()), platform, () => StoreMarket.UnitedStates);
        return new InstallManager(store, platform, new Downloader(new FastDownloadTests.ScriptedServer(new byte[4096])), new LibraryStore(paths), () => settings, paths, a => a())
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
            foreach (var job in manager.Jobs.Where(j => j.CanCancel).ToList()) manager.Cancel(job);
            platform.Proceed.Release(4);
        }
    }
}
