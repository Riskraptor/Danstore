namespace DanStore.Core.Sources.Managers.Scoop;

/// <summary>
/// Scoop is a PowerShell script: its exit code is often 0 even when it
/// failed, and it says why only in words. So a run failed when it printed
/// an ERROR line, and the reason is read from the text.
/// </summary>
public static class ScoopFailures
{
    /// <summary>Whether Scoop reported an error, whatever its exit code.</summary>
    public static bool PrintedError(string output) =>
        output.Replace("\r", "").Split('\n').Any(l => l.TrimStart().StartsWith("ERROR", StringComparison.Ordinal));

    /// <summary>Plain words for why it failed, when the text says.</summary>
    public static string? Describe(string output, string app, string verb)
    {
        bool Says(params string[] phrases) => phrases.Any(p => output.Contains(p, StringComparison.OrdinalIgnoreCase));
        if (Says("admin rights", "administrator", "try again with the --global", "can't shim"))
            return $"Scoop needs DanStore to run as administrator to {verb} {app} this way. Run DanStore as administrator and try again.";
        if (Says("couldn't find manifest", "could not find manifest"))
            return $"Scoop doesn't have {app}. Check the name, or add the bucket (list of apps) it comes from.";
        if (Says("hash check failed"))
            return $"The {app} download isn't the one its publisher listed, so it wasn't installed. Try again later.";
        if (Says("is still running", "being used by another process", "close it and try again"))
            return $"{app} is open. Close it and try again.";
        if (Says("isn't installed", "is not installed"))
            return $"{app} isn't installed with Scoop.";
        if (Says("download failed", "could not be downloaded", "remote name could not be resolved", "unable to connect", "timed out"))
            return $"{app} needs the internet to {verb}. Check your connection and try again.";
        return null;
    }
}
