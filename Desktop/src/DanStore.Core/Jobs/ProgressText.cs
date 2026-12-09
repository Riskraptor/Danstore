using System.Globalization;
using DanStore.Core.Store;

namespace DanStore.Core.Jobs;

/// <summary>
/// The words next to a progress bar, the same on the app page, the Downloads
/// page and each Updates row: "Getting ready…", then "Downloading 48 MB of
/// 120 MB · 12 MB/s · 6 s left", then "Installing 63%".
/// </summary>
public static class ProgressText
{
    public const string GettingReady = "Getting ready…";
    public const string WaitingForDownloads = "Waiting for other downloads to finish…";
    public const string WaitingToInstall = "Downloaded · waiting to install";
    /// <summary>An app file from this PC, waiting while another app installs (Windows installs one at a time).</summary>
    public const string WaitingForInstall = "Waiting for another install to finish…";

    /// <summary>"Downloading 48 MB of 120 MB · 12 MB/s · 6 s left"; the speed and time left only once they are known.</summary>
    public static string Downloading(long received, long total, double bytesPerSecond, TimeSpan? left)
    {
        var text = total > 0
            ? $"Downloading {Size(Math.Min(received, total))} of {Size(total)}"
            : received > 0 ? $"Downloading {Size(received)}" : "Downloading…";
        if (bytesPerSecond >= 1) text += $" · {Speed(bytesPerSecond)}";
        if (left is { } time && total > 0) text += $" · {TimeLeft(time)}";
        return text;
    }

    public const string WaitingForInternet = "Waiting for the internet…";

    /// <summary>
    /// The network answers with a sign-in page (hotel or airport Wi-Fi) instead
    /// of the app: the download keeps trying and carries on once the user signs in.
    /// </summary>
    public const string WaitingForSignIn = "Your network sent a sign-in page instead of the app. If this Wi-Fi needs you to sign in, open your browser and sign in; the download then carries on by itself.";

    /// <summary>
    /// "Waiting for the internet… 48 MB of 120 MB downloaded so far" when the
    /// PC is offline, or "Waiting for the network…" when it's online and the
    /// download server isn't answering.
    /// </summary>
    public static string Waiting(bool offline, long received, long total)
    {
        var text = offline ? WaitingForInternet : "Waiting for the network…";
        return received > 0 && total > 0 ? $"{text} {Size(Math.Min(received, total))} of {Size(total)} downloaded so far" : text;
    }

    /// <summary>"12 MB/s", on the same 1024 base as sizes.</summary>
    public static string Speed(double bytesPerSecond) => $"{Size((long)bytesPerSecond)}/s";

    /// <summary>"6 s left", "3 min left", "1 h 5 min left". Rounded up, so it never promises less than it takes.</summary>
    public static string TimeLeft(TimeSpan left)
    {
        var seconds = Math.Max(1, (long)Math.Ceiling(left.TotalSeconds));
        if (seconds < 60) return $"{seconds} s left";
        var minutes = (seconds + 59) / 60;
        if (minutes < 60) return $"{minutes} min left";
        var hours = minutes / 60;
        var rest = minutes % 60;
        return rest == 0 ? $"{hours} h left" : $"{hours} h {rest} min left";
    }

    /// <summary>
    /// While an app's own installer runs (one without a silent mode). Some show
    /// a window to finish in; others show none for minutes, or ever (Visual
    /// Studio Code's downloads the real setup first, then runs it quietly). So
    /// it promises no window (Brave, Zoom, Copilot and OneNote show none at
    /// all), and from a minute on says how long it has run, so it doesn't look
    /// stuck: "Installing · 3 min. If the installer opens a window, finish
    /// setup there."
    /// </summary>
    public static string OwnInstaller(bool update, TimeSpan running)
    {
        var runs = update ? "Updating" : "Installing";
        const string then = "If the installer opens a window, finish setup there.";
        var minutes = (long)Math.Floor(Math.Max(0, running.TotalMinutes));
        if (minutes < 1) return $"{runs}… {then}";
        var time = minutes < 60 ? $"{minutes} min" : minutes % 60 == 0 ? $"{minutes / 60} h" : $"{minutes / 60} h {minutes % 60} min";
        return $"{runs} · {time}. {then}";
    }

    /// <summary>"Installing 63%" or "Updating 63%", from what Windows reports.</summary>
    public static string Installing(bool update, double fraction) =>
        $"{(update ? "Updating" : "Installing")} {Percent(fraction)}";

    /// <summary>"63%": rounded down, so 100% means done.</summary>
    public static string Percent(double fraction) =>
        ((int)Math.Floor(Math.Clamp(double.IsNaN(fraction) ? 0 : fraction, 0, 1) * 100)).ToString(CultureInfo.InvariantCulture) + "%";

    /// <summary>"Updating 5 apps · 180 MB of 420 MB · 3 min left".</summary>
    public static string Overall(string verb, int apps, long received, long total, TimeSpan? left)
    {
        var text = $"{verb} {apps} app{(apps == 1 ? "" : "s")}";
        if (total > 0) text += $" · {Size(Math.Min(received, total))} of {Size(total)}";
        if (left is { } time && total > 0) text += $" · {TimeLeft(time)}";
        return text;
    }

    /// <summary>A size as Windows shows it, "0 B" for nothing yet.</summary>
    private static string Size(long bytes) => bytes <= 0 ? "0 B" : PackageNames.FormatSize(bytes);

    /// <summary>"48 MB of 120 MB", for a paused download.</summary>
    public static string Kept(long received, long total) =>
        total > 0 ? $"{Size(Math.Min(received, total))} of {Size(total)}" : "";
}
