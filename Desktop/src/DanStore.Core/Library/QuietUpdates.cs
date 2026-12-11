using DanStore.Core.Jobs;
using DanStore.Core.Platform;

namespace DanStore.Core.Library;

/// <summary>A Windows notification: clicking it opens <see cref="Link"/> (a danstore:// link).</summary>
public sealed record QuietNote(string Title, string? Message, string Link, bool IsError);

/// <summary>
/// The rules for updating apps while DanStore is closed (the scheduled
/// run): which updates it takes on, and what it says once it's done.
/// </summary>
public static class QuietUpdates
{
    /// <summary>
    /// The updates to install now, and those left for another time because
    /// their app is open (a quiet update never closes an app). Skipped
    /// versions are left out; held ones never get this far (the update
    /// check leaves them out).
    /// </summary>
    public static (List<AppUpdate> Install, List<AppUpdate> Open) Choose(IEnumerable<AppUpdate> updates, Func<AppUpdate, bool> skipped, IReadOnlyCollection<string>? runningPrograms)
    {
        var install = new List<AppUpdate>();
        var open = new List<AppUpdate>();
        foreach (var update in updates)
        {
            if (skipped(update)) continue;
            (IsOpen(update.Installed, runningPrograms) ? open : install).Add(update);
        }
        return (install, open);
    }

    /// <summary>
    /// Whether one of the programs running now (their full paths; null when
    /// they couldn't be listed) is this app's. A classic program that can't
    /// be told apart counts as open: its installer might close it, so it
    /// waits for the window. A Store app is never closed by Windows for a
    /// quiet update (the new version waits for it to close), so not knowing is fine.
    /// </summary>
    public static bool IsOpen(InstalledApp app, IReadOnlyCollection<string>? runningPrograms)
    {
        if (runningPrograms is null || string.IsNullOrWhiteSpace(app.InstallLocation)) return app.Kind == InstalledKind.Program;
        var folder = app.InstallLocation.Trim().Trim('"').TrimEnd('\\', '/') + "\\";
        return runningPrograms.Any(path => path.StartsWith(folder, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// What to say once the run is over: one notification for the apps
    /// updated, which opens Updates, and a plain one for any that couldn't be.
    /// Nothing when nothing happened.
    /// </summary>
    public static List<QuietNote> Notes(IReadOnlyCollection<InstallJob> jobs)
    {
        var notes = new List<QuietNote>();
        var updated = jobs.Where(j => j.State == JobState.Completed && !j.WasUpToDate).ToList();
        if (updated.Count == 1)
        {
            var job = updated[0];
            notes.Add(new QuietNote($"{job.Title} was updated",
                job.FinishesOnClose ? $"The new version starts once {job.Title} is closed." : job.Version is { } v ? $"Version {v}" : null,
                "danstore://updates", false));
        }
        else if (updated.Count > 1)
        {
            notes.Add(new QuietNote($"{updated.Count} apps were updated", Names(updated), "danstore://updates", false));
        }

        var failed = jobs.Where(j => j.State == JobState.Failed).ToList();
        if (failed.Count == 1)
            notes.Add(new QuietNote($"Couldn't update {failed[0].Title}", ErrorText.Brief(failed[0].Error, failed[0].Title), "danstore://downloads", true));
        else if (failed.Count > 1)
            notes.Add(new QuietNote($"Couldn't update {failed.Count} apps", "Open DanStore to see why and try again.", "danstore://downloads", true));
        return notes;
    }

    /// <summary>"Spotify, Netflix and WhatsApp", or "Spotify, Netflix and 3 more".</summary>
    private static string Names(List<InstallJob> jobs)
    {
        if (jobs.Count <= 3) return string.Join(", ", jobs.Take(jobs.Count - 1).Select(j => j.Title)) + " and " + jobs[^1].Title;
        return $"{jobs[0].Title}, {jobs[1].Title} and {jobs.Count - 2} more";
    }
}
