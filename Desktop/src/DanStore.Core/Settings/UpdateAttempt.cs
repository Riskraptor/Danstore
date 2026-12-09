using System.Globalization;

namespace DanStore.Core.Settings;

/// <summary>
/// DanStore's own update, written down just before its setup starts. The
/// setup closes DanStore, so if it then stops (Windows asks for permission
/// and the answer is no, or it fails halfway), DanStore would just be gone
/// without a word. The next start reads this note: still the same version,
/// and the note under a day old, means the update didn't happen.
/// </summary>
public static class UpdateAttempt
{
    /// <summary>How long a note counts: an older one says nothing about the last start.</summary>
    public static readonly TimeSpan Window = TimeSpan.FromDays(1);

    /// <summary>Notes that the setup for <paramref name="to"/> is starting, from <paramref name="from"/>.</summary>
    public static void Record(string file, Version from, Version to, DateTime utcNow)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllLines(file, [from.ToString(), to.ToString(), utcNow.ToString("O", CultureInfo.InvariantCulture)]);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"Couldn't note the update to {to}: {ex.Message}");
        }
    }

    /// <summary>The setup didn't start after all: nothing to say next time.</summary>
    public static void Forget(string file)
    {
        try { File.Delete(file); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>
    /// The version an update tried and failed to install: DanStore is still
    /// the version it was updating from, and the attempt is under a day old.
    /// Null when there was none, it worked, or it's too old to matter. The
    /// note is gone afterwards either way, so it's said once.
    /// </summary>
    public static Version? TakeFailed(string file, Version current, DateTime utcNow)
    {
        string[] lines;
        try
        {
            if (!File.Exists(file)) return null;
            lines = File.ReadAllLines(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
        Forget(file);
        if (lines.Length < 3
            || !Version.TryParse(lines[0], out var from)
            || !Version.TryParse(lines[1], out var to)
            || !DateTime.TryParse(lines[2], CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var when))
            return null;
        var age = utcNow - when.ToUniversalTime();
        if (age < TimeSpan.Zero || age >= Window) return null;
        if (current != from) return null;
        Log.Warn($"DanStore is still {current}: the update to {to} started {age.TotalMinutes:0} min ago didn't happen.");
        return to;
    }
}
