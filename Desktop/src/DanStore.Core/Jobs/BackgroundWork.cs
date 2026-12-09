namespace DanStore.Core.Jobs;

/// <summary>What the taskbar button's progress bar shows.</summary>
public enum TaskbarState { None, Indeterminate, Normal, Error, Paused }

/// <summary>The queue at a glance, for the tray icon, the taskbar and keeping the PC awake.</summary>
public readonly record struct WorkSummary
{
    /// <summary>Jobs downloading, installing or about to (not counting those held by a metered connection).</summary>
    public int Working { get; init; }
    public int Installing { get; init; }
    /// <summary>Jobs held back until the connection isn't metered.</summary>
    public int WaitingForUnmetered { get; init; }
    /// <summary>Working jobs waiting for the internet to come back: worth staying open for, not keeping the PC awake for.</summary>
    public int WaitingForInternet { get; init; }
    /// <summary>Jobs that have something to do right now, so the PC stays awake for them.</summary>
    public int KeepingAwake => Working - WaitingForInternet;
    /// <summary>Jobs paused by the user.</summary>
    public int Paused { get; init; }
    /// <summary>Average progress, 0..1, of the working jobs (or the paused ones when nothing works).</summary>
    public double Progress { get; init; }
    /// <summary>At least one working job knows how far along it is.</summary>
    public bool ProgressKnown { get; init; }
    /// <summary>The one job working, for its name.</summary>
    public string? OnlyTitle { get; init; }
    /// <summary>All working jobs are of this kind (null when mixed or none).</summary>
    public JobKind? Kind { get; init; }
}

/// <summary>
/// The rules for keeping DanStore going in the background: what counts as
/// work, what the tray and taskbar say, and which jobs carry on next start.
/// </summary>
public static class BackgroundWork
{
    /// <summary>Downloading, installing or about to: worth staying open (and awake) for.</summary>
    public static bool IsWorking(InstallJob job) => job.IsActive && !job.WaitingForUnmetered;

    /// <summary>Carries on by itself the next time DanStore starts.</summary>
    public static bool ResumesOnStart(InstallJob job) =>
        job.IsActive || (job.State == JobState.Paused && job.PausedByQuit);

    public static WorkSummary Summarize(IEnumerable<InstallJob> jobs)
    {
        var list = jobs.ToList();
        var working = list.Where(IsWorking).ToList();
        var paused = list.Where(j => j.State == JobState.Paused && !j.PausedByQuit).ToList();
        var measured = working.Count > 0 ? working : paused;
        var kinds = working.Select(j => j.Kind is JobKind.LocalPackage ? JobKind.Install : j.Kind).Distinct().ToList();
        return new WorkSummary
        {
            Working = working.Count,
            Installing = working.Count(j => j.State == JobState.Installing),
            WaitingForUnmetered = list.Count(j => j.IsActive && j.WaitingForUnmetered),
            WaitingForInternet = working.Count(j => j.WaitingForInternet),
            Paused = paused.Count,
            Progress = measured.Count == 0 ? 0 : Math.Clamp(measured.Average(j => j.Progress), 0, 1),
            ProgressKnown = working.Any(j => j.ProgressKnown),
            OnlyTitle = working.Count == 1 ? working[0].Title : null,
            Kind = kinds.Count == 1 ? kinds[0] : null,
        };
    }

    /// <summary>The tray icon's tooltip: "DanStore — installing 2 apps, 45%".</summary>
    public static string TrayText(WorkSummary work)
    {
        const string name = "DanStore";
        if (work.Working == 0)
            return work.WaitingForUnmetered > 0 ? $"{name} — waiting for a non-metered connection" : name;
        if (work.KeepingAwake == 0) return $"{name} — waiting for the internet";
        var verb = work.Kind switch
        {
            JobKind.Update => "updating",
            JobKind.Download => "downloading",
            _ => "installing",
        };
        var what = work.OnlyTitle is { } title ? Shorten(title, 60) : $"{work.Working} apps";
        var text = $"{name} — {verb} {what}";
        if (work.ProgressKnown) text += $", {(int)Math.Floor(work.Progress * 100)}%";
        // Windows cuts tray tooltips at 127 characters.
        return Shorten(text, 127);
    }

    /// <summary>
    /// The taskbar button: an error the user hasn't looked at yet is red;
    /// otherwise the average progress of what's working, paused jobs in
    /// yellow, nothing when the queue is idle.
    /// </summary>
    public static (TaskbarState State, double Value) Taskbar(WorkSummary work, bool unseenError)
    {
        if (unseenError) return (TaskbarState.Error, work.Working > 0 ? work.Progress : 1);
        if (work.Working > 0) return work.ProgressKnown ? (TaskbarState.Normal, work.Progress) : (TaskbarState.Indeterminate, 0);
        if (work.Paused > 0) return (TaskbarState.Paused, work.Progress);
        return (TaskbarState.None, 0);
    }

    private static string Shorten(string text, int max) => text.Length <= max ? text : text[..(max - 1)] + "…";
}
