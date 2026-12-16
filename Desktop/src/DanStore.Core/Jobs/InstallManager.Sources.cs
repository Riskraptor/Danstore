using DanStore.Core.Settings;
using DanStore.Core.Sources;

namespace DanStore.Core.Jobs;

/// <summary>
/// Packages from other sources (winget, Scoop, Homebrew, the maker's
/// catalogue…) go through the same queue as Store apps, so the Downloads
/// page shows them, one install runs at a time, and pause and cancel work
/// the same. Their source does the work; the queue keeps the line.
/// </summary>
public sealed partial class InstallManager
{
    /// <summary>Runs one install or update with its source. Unset (Store-only builds, tests), package jobs fail plainly.</summary>
    public Func<PackageOperation, IProgress<OperationProgress>?, CancellationToken, Task<OperationResult>>? RunPackage { get; set; }

    /// <summary>Raised (on the UI thread) when a package job finishes, with what its source said.</summary>
    public event Action<InstallJob, OperationResult>? PackageFinished;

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
            Set(job, j =>
            {
                j.State = JobState.Installing;
                j.ProgressKnown = false;
                j.StatusText = job.Kind == JobKind.Update ? "Updating…" : "Installing…";
            });
            var operation = new PackageOperation(job.Kind == JobKind.Update ? OperationKind.Update : OperationKind.Install, package)
            {
                Title = job.Request.Title,
                DownloadFolder = _paths.DownloadsFor(settings),
                Scope = settings.InstallForAllUsers ? InstallScope.Machine : InstallScope.Default,
            };
            // Passed on at once (not queued like Progress<T>), and never after the end:
            // a late "Downloading 50%" mustn't replace "Git was installed".
            var done = false;
            var progress = new Reporter<OperationProgress>(p =>
            {
                if (Volatile.Read(ref done)) return;
                Set(job, j =>
                {
                    j.StatusText = p.Status.Length > 120 ? p.Status[..120] + "…" : p.Status;
                    j.ProgressKnown = p.Fraction is not null;
                    if (p.Fraction is { } f) j.Progress = f;
                });
            });
            try
            {
                result = await run(operation, progress, ct).ConfigureAwait(false);
            }
            finally
            {
                Volatile.Write(ref done, true);
            }
        }
        finally
        {
            _installSlot.Release();
        }
        if (result.Log is { Length: > 0 } log) Log.Info($"{package}: {(log.Length > 2000 ? log[^2000..] : log)}");
        _post(() => PackageFinished?.Invoke(job, result));
        if (result.Succeeded)
        {
            Finish(job, JobState.Completed, result.Message);
            return;
        }
        Set(job, j => j.ErrorDetails = result.ExitCode is { } code ? $"Exit code {code}" : null);
        Fail(job, result.Message);
    }

    /// <summary>An IProgress that reports on the caller's thread, in order.</summary>
    private sealed class Reporter<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }
}
