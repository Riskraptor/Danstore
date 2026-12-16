using DanStore.Core.Settings;
using DanStore.Core.Sources;

namespace DanStore.Core.Jobs;

/// <summary>
/// Packages from other sources (winget, Scoop, Homebrew, the maker's
/// catalogue…) go through the same queue as Store apps, so the Downloads
/// page shows them and one install runs at a time. Their source does the
/// work; the queue keeps the line. A waiting line can be paused or
/// cancelled; one whose installer is running can't, as stopping an
/// installer halfway can leave the app broken.
/// </summary>
public sealed partial class InstallManager
{
    /// <summary>Runs one install or update with its source. Unset (Store-only builds, tests), package jobs fail plainly.</summary>
    public Func<PackageOperation, IProgress<OperationProgress>?, CancellationToken, Task<OperationResult>>? RunPackage { get; set; }

    /// <summary>Raised (on the UI thread) when a package job finishes, with what its source said.</summary>
    public event Action<InstallJob, OperationResult>? PackageFinished;

    /// <summary>How long an installer may say nothing before the line suggests looking for a Windows prompt.</summary>
    internal TimeSpan QuietInstallerHintAfter { get; set; } = TimeSpan.FromSeconds(20);

    /// <summary>Shown on a line whose installer is running: why there's no Cancel.</summary>
    public const string PackageRunningHint = "The installer is running and stops by itself when it's done.";

    /// <summary>Added to the line when an installer has been quiet a while: many wait for a permission prompt.</summary>
    public const string PermissionHint = "If Windows asks for permission, choose Yes to carry on.";

    private async Task RunPackageJobAsync(InstallJob job, PackageRef package, AppSettings settings, CancellationToken ct)
    {
        if (RunPackage is not { } run)
        {
            Fail(job, $"{job.Request.Title} comes from {package.Source}, which this copy of DanStore can't use.");
            return;
        }
        if (!_installSlot.TryTake())
        {
            Set(job, j => j.StatusText = ProgressText.WaitingForInstall);
            await _installSlot.WaitAsync(ct, () => job.QueuePosition).ConfigureAwait(false);
        }
        OperationResult result;
        try
        {
            // Last chance to stop: once the installer starts, it runs to the end.
            ct.ThrowIfCancellationRequested();
            var verb = job.Kind == JobKind.Update ? "Updating…" : "Installing…";
            Set(job, j =>
            {
                j.State = JobState.Installing;
                j.ProgressKnown = false;
                j.StatusText = verb;
                j.StopHint = PackageRunningHint;
            });
            var operation = new PackageOperation(job.Kind == JobKind.Update ? OperationKind.Update : OperationKind.Install, package)
            {
                Title = job.Request.Title,
                DownloadFolder = _paths.DownloadsFor(settings),
                // Each source's own default (per-user where it can): "make Store apps
                // available to everyone" is about Store apps, and forcing winget or
                // Scoop to install for everyone breaks the many apps that can't.
                Scope = InstallScope.Default,
            };
            result = await RunWatchedAsync(job, run, operation, verb).ConfigureAwait(false);
        }
        finally
        {
            _installSlot.Release();
        }
        if (result.Log is { Length: > 0 } log) Log.Info($"{package}: {(log.Length > 2000 ? log[^2000..] : log)}");
        _post(() => PackageFinished?.Invoke(job, result));
        Set(job, j =>
        {
            j.StopHint = null;
            if (result.NeedsRestart) j.FollowUp = "Restart your PC to finish.";
            // The source had nothing to install: said as "up to date", not "updated".
            if (result.NothingChanged) j.WasUpToDate = true;
        });
        if (result.Succeeded)
        {
            Finish(job, JobState.Completed, result.Message);
            return;
        }
        Set(job, j => j.ErrorDetails = FailureDetails(result));
        Fail(job, result.Message);
    }

    /// <summary>
    /// What Details shows for a failed package job: the tool's own last
    /// words (not a wall of output) and its exit code written the way its
    /// documentation does (winget's 0x8A15… codes).
    /// </summary>
    internal static string? FailureDetails(OperationResult result)
    {
        var lines = (result.Log ?? "").Replace("\r", "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(l => l.Length > 1 && l.Any(char.IsLetter)).TakeLast(3).ToList();
        var said = string.Join(" ", lines);
        if (said.Length > 300) said = said[..300] + "…";
        var code = result.ExitCode is { } c ? c < 0 ? $"Error code 0x{c:X8}" : $"Error code {c}" : null;
        var parts = new[] { said.Length > 0 ? $"It said: {said}" : null, code }.Where(p => p is not null);
        var details = string.Join(". ", parts);
        return details.Length > 0 ? details : null;
    }

    /// <summary>
    /// Runs the source, passing its progress to the line at once (and never
    /// after the end, so a late "Downloading 50%" can't replace "Git was
    /// installed"), and adding the permission hint when it goes quiet.
    /// </summary>
    private async Task<OperationResult> RunWatchedAsync(InstallJob job, Func<PackageOperation, IProgress<OperationProgress>?, CancellationToken, Task<OperationResult>> run, PackageOperation operation, string verb)
    {
        var done = false;
        var lastStatus = verb;
        long lastReport = Clock.GetTimestamp();
        var progress = new Reporter<OperationProgress>(p =>
        {
            if (Volatile.Read(ref done)) return;
            Interlocked.Exchange(ref lastReport, Clock.GetTimestamp());
            lastStatus = p.Status.Length > 120 ? p.Status[..120] + "…" : p.Status;
            Set(job, j =>
            {
                j.StatusText = lastStatus;
                j.ProgressKnown = p.Fraction is not null;
                if (p.Fraction is { } f) j.Progress = f;
            });
        });
        using var watching = new CancellationTokenSource();
        var watcher = WatchForSilenceAsync(job, () => Clock.GetElapsedTime(Interlocked.Read(ref lastReport)), () => lastStatus, watching.Token);
        try
        {
            // Never the job's token: cancelling would kill the installer midway.
            return await run(operation, progress, CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            Volatile.Write(ref done, true);
            await watching.CancelAsync().ConfigureAwait(false);
            await watcher.ConfigureAwait(false);
        }
    }

    private async Task WatchForSilenceAsync(InstallJob job, Func<TimeSpan> quietFor, Func<string> status, CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                await Task.Delay(TimeSpan.FromSeconds(2), Clock, ct).ConfigureAwait(false);
                if (quietFor() < QuietInstallerHintAfter) continue;
                var text = status();
                if (!text.Contains(PermissionHint, StringComparison.Ordinal)) Set(job, j => j.StatusText = $"{text.TrimEnd('.', '…')}… {PermissionHint}");
            }
        }
        catch (OperationCanceledException)
        {
            // The installer finished.
        }
    }

    /// <summary>An IProgress that reports on the caller's thread, in order.</summary>
    private sealed class Reporter<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }
}
