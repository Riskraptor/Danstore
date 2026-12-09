using System.Globalization;
using DanStore.Core.Store;

namespace DanStore.Core.Jobs;

/// <summary>
/// What a screen reader says about a job, in whole words: "Downloading,
/// 48 percent, 12.1 MB of 25.3 MB" rather than "0.48" or "48% · 12 MB/s".
/// </summary>
public static class SpokenText
{
    /// <summary>"48 percent": rounded down, so 100 percent means done.</summary>
    public static string Percent(double fraction)
    {
        var value = double.IsNaN(fraction) ? 0 : Math.Clamp(fraction, 0, 1);
        return ((int)Math.Floor(value * 100)).ToString(CultureInfo.CurrentCulture) + " percent";
    }

    /// <summary>
    /// Joins phrases into sentences ("Spotify, Spotify AB. 4.4 stars. Free"),
    /// skipping empty ones. A phrase that already ends in a full stop, such as
    /// the publisher "WhatsApp Inc.", doesn't get a second one.
    /// </summary>
    public static string Sentences(params string?[] phrases)
    {
        var text = new System.Text.StringBuilder();
        string? previous = null;
        foreach (var phrase in phrases)
        {
            if (string.IsNullOrWhiteSpace(phrase)) continue;
            var p = phrase.Trim();
            if (previous is not null) text.Append(previous.EndsWith('.') ? " " : ". ");
            text.Append(p);
            previous = p;
        }
        return text.ToString();
    }

    /// <summary>The whole state of a job, for a progress bar or a row.</summary>
    public static string Progress(InstallJob job) =>
        Progress(job.State, job.Kind, job.Progress, job.ProgressKnown, job.Received, job.Total, job.TimeLeft);

    public static string Progress(JobState state, JobKind kind, double progress, bool progressKnown, long received, long total, TimeSpan? left)
    {
        switch (state)
        {
            case JobState.Queued:
                return "Waiting to start";
            case JobState.Preparing:
                return "Getting ready";
            case JobState.Downloading:
                if (total > 0)
                {
                    var text = $"Downloading, {Percent((double)received / total)}, {Size(Math.Min(received, total))} of {Size(total)}";
                    return left is { } time ? $"{text}, {TimeLeft(time)}" : text;
                }
                return received > 0 ? $"Downloading, {Size(received)} so far" : "Downloading";
            case JobState.Verifying:
                return "Checking the download";
            case JobState.Installing:
                var verb = kind == JobKind.Update ? "Updating" : "Installing";
                return progressKnown ? $"{verb}, {Percent(progress)}" : verb;
            case JobState.Paused:
                return total > 0 ? $"Paused at {Percent((double)received / total)}, {Size(Math.Min(received, total))} of {Size(total)}" : "Paused";
            case JobState.Completed:
                return Done(kind);
            case JobState.Failed:
                return "Couldn't finish";
            case JobState.Cancelled:
                return "Cancelled";
            default:
                return "";
        }
    }

    /// <summary>"Updating 5 apps, 43 percent, 180 MB of 420 MB, 3 minutes left".</summary>
    public static string Overall(string verb, int apps, double? fraction, long received, long total, TimeSpan? left)
    {
        var text = $"{verb} {apps.ToString(CultureInfo.CurrentCulture)} app{(apps == 1 ? "" : "s")}";
        if (fraction is { } f) text += $", {Percent(f)}";
        if (total > 0) text += $", {Size(Math.Min(received, total))} of {Size(total)}";
        if (left is { } time && total > 0) text += $", {TimeLeft(time)}";
        return text;
    }

    /// <summary>"Installed", "Updated" or "Saved".</summary>
    public static string Done(JobKind kind) => kind switch
    {
        JobKind.Update => "Updated",
        JobKind.Download => "Saved",
        _ => "Installed",
    };

    /// <summary>
    /// A job in a word or two, for the name of an app's card: "Installing",
    /// "Paused". Nothing once it is over (the card then says Installed or not).
    /// It changes only when the step does, not with every bit of progress, so
    /// a screen reader isn't told the card's name again and again.
    /// </summary>
    public static string? Brief(JobState state, JobKind kind)
    {
        var verb = kind switch
        {
            JobKind.Update => "Updating",
            JobKind.Download => "Downloading",
            _ => "Installing",
        };
        return state switch
        {
            JobState.Queued => kind switch
            {
                JobKind.Update => "Waiting to update",
                JobKind.Download => "Waiting to download",
                _ => "Waiting to install",
            },
            JobState.Preparing or JobState.Downloading or JobState.Verifying or JobState.Installing => verb,
            JobState.Paused => "Paused",
            _ => null,
        };
    }

    /// <summary>
    /// What to announce when a job moves on to a new step: "Downloading
    /// Spotify", "Installing Spotify", "Spotify is paused". Nothing for the
    /// quick steps in between, nor for the end (the note that pops up then
    /// is announced instead).
    /// </summary>
    public static string? Step(JobState state, JobKind kind, string title) => state switch
    {
        JobState.Downloading => $"Downloading {title}",
        JobState.Installing when kind == JobKind.Update => $"Updating {title}",
        JobState.Installing when kind != JobKind.Download => $"Installing {title}",
        JobState.Paused => $"{title} is paused",
        JobState.Cancelled => $"{title} was cancelled",
        _ => null,
    };

    /// <summary>"6 seconds left", "3 minutes left", "1 hour 5 minutes left". Rounded up, like the visible text.</summary>
    public static string TimeLeft(TimeSpan left)
    {
        var seconds = Math.Max(1, (long)Math.Ceiling(left.TotalSeconds));
        if (seconds < 60) return $"{Count(seconds, "second")} left";
        var minutes = (seconds + 59) / 60;
        if (minutes < 60) return $"{Count(minutes, "minute")} left";
        var hours = minutes / 60;
        var rest = minutes % 60;
        return rest == 0 ? $"{Count(hours, "hour")} left" : $"{Count(hours, "hour")} {Count(rest, "minute")} left";
    }

    private static string Count(long n, string noun) => n == 1 ? $"1 {noun}" : $"{n.ToString(CultureInfo.CurrentCulture)} {noun}s";

    private static string Size(long bytes) => bytes <= 0 ? "0 bytes" : PackageNames.FormatSize(bytes);
}
