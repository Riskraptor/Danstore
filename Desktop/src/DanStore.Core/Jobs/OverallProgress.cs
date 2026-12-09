using CommunityToolkit.Mvvm.ComponentModel;

namespace DanStore.Core.Jobs;

/// <summary>
/// Everything in the queue as one bar ("Installing 3 apps · 180 MB of 420 MB
/// · 3 min left"), for the taskbar button and the top of the Updates page.
/// Jobs that finish keep counting until the whole batch is done, so the bar
/// doesn't jump back when one leaves. Changes on the UI thread.
/// </summary>
public sealed partial class OverallProgress : ObservableObject
{
    /// <summary>Something is downloading or installing.</summary>
    [ObservableProperty] private bool _isActive;
    /// <summary>Nothing is running, but some downloads are paused.</summary>
    [ObservableProperty] private bool _isPaused;
    /// <summary>The batch has a failed job (worth a red taskbar bar once it's over).</summary>
    [ObservableProperty] private bool _hasFailures;
    /// <summary>0..1 over the batch; it only grows while the batch stays the same.</summary>
    [ObservableProperty] private double _fraction;
    /// <summary>No size is known yet ("Getting ready…" everywhere).</summary>
    [ObservableProperty] private bool _isIndeterminate;
    /// <summary>Apps in the batch.</summary>
    [ObservableProperty] private int _count;
    [ObservableProperty] private string _text = "";
}

/// <summary>A set of jobs added up: how many, how many bytes of how many, and how far along overall.</summary>
public sealed record ProgressSummary(int Count, int Active, int Paused, int Failed, long Received, long Total, double Fraction, double BytesPerSecond, TimeSpan? Left)
{
    /// <summary>Downloading counts for this much of a job's bar, installing for the rest.</summary>
    private const double DownloadShare = 0.9;

    public static readonly ProgressSummary Empty = new(0, 0, 0, 0, 0, 0, 0, 0, null);

    public bool IsKnown => Total > 0;

    /// <summary>"Updating 5 apps · 180 MB of 420 MB · 3 min left".</summary>
    public string Text(string verb) => ProgressText.Overall(verb, Count, Received, Total, Left);

    /// <summary>The same for screen readers: "Updating 5 apps, 43 percent, 180 MB of 420 MB, 3 minutes left".</summary>
    public string Spoken(string verb) => SpokenText.Overall(verb, Count, IsKnown ? Fraction : null, Received, Total, Left);

    public static ProgressSummary Of(IReadOnlyCollection<InstallJob> jobs)
    {
        if (jobs.Count == 0) return Empty;
        var known = jobs.Where(j => j.Total > 0).Select(j => (double)j.Total).ToList();
        // A job not planned yet weighs as much as an average one.
        var typical = known.Count > 0 ? known.Average() : 1;
        double done = 0, weights = 0, speed = 0;
        long received = 0, total = 0;
        int active = 0, paused = 0, failed = 0;
        var timesKnown = false;
        foreach (var job in jobs)
        {
            var weight = job.Total > 0 ? job.Total : typical;
            var downloaded = job.Total > 0 ? Math.Clamp((double)job.Received / job.Total, 0, 1) : 0;
            var fraction = job.State switch
            {
                JobState.Downloading or JobState.Paused or JobState.Queued or JobState.Preparing => DownloadShare * downloaded,
                JobState.Verifying => DownloadShare,
                JobState.Installing => DownloadShare + (1 - DownloadShare) * (job.ProgressKnown ? Math.Clamp(job.Progress, 0, 1) : 0),
                _ => 1,
            };
            done += weight * fraction;
            weights += weight;
            if (job.Total > 0)
            {
                total += job.Total;
                received += job.State is JobState.Verifying or JobState.Installing or JobState.Completed ? job.Total : Math.Min(job.Received, job.Total);
            }
            if (job.IsActive) active++;
            if (job.State == JobState.Paused) paused++;
            if (job.State == JobState.Failed) failed++;
            if (job.State == JobState.Downloading)
            {
                speed += job.BytesPerSecond;
                timesKnown |= job.TimeLeft is not null;
            }
        }
        // Time left once at least one download has a steady estimate: what's left at today's combined speed.
        TimeSpan? left = timesKnown && speed >= 1 && total > received ? TimeSpan.FromSeconds((total - received) / speed) : null;
        return new ProgressSummary(jobs.Count, active, paused, failed, received, total, weights > 0 ? Math.Clamp(done / weights, 0, 1) : 0, speed, left);
    }
}
