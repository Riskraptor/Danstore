namespace DanStore.Core.Sources.Managers.Chocolatey;

/// <summary>
/// Chocolatey's exit codes (its own, plus the Windows Installer codes it
/// passes on) in plain words.
/// </summary>
public static class ChocolateyCodes
{
    private const int RestartToFinish = 3010;
    private const int RestartStarted = 1641;
    /// <summary>Windows Installer: the product is already removed. For an uninstall, that is the goal.</summary>
    private const int NotInstalledAnyMore = 1605;
    private const int UninstalledFine = 1614;
    private const int PendingRestart = 350;

    public static bool MeansDone(int code) => code is 0 or RestartToFinish or RestartStarted or NotInstalledAnyMore or UninstalledFine;

    public static bool NeedsRestart(int code) => code is RestartToFinish or RestartStarted;

    public const string NeedsAdministrator =
        "Chocolatey installs apps for everyone on this computer, so it needs DanStore to run as administrator. Close DanStore, open it again as administrator and try again.";

    /// <summary>Plain words for a failed run, from the exit code and what Chocolatey said.</summary>
    public static string? Describe(int code, string output, string app, string verb)
    {
        bool Says(params string[] phrases) => phrases.Any(p => output.Contains(p, StringComparison.OrdinalIgnoreCase));
        if (code == PendingRestart || Says("pending reboot", "reboot is pending"))
            return $"This computer is waiting for a restart. Restart it, then try to {verb} {app} again.";
        if (Says("run as administrator", "administrative permissions", "access to the path"))
            return NeedsAdministrator;
        if (Says("was not found with the source", "unable to find package", "package not found", "could not find"))
            return $"Chocolatey doesn't have {app}. Check the name and try again.";
        if (Says("checksum", "hash") && Says("mismatch", "does not match", "doesn't match"))
            return $"The {app} download isn't the one its publisher listed, so it wasn't installed. Try again later.";
        if (Says("being used by another process", "is currently running", "close it and try again"))
            return $"{app} is open. Close it and try again.";
        if (Says("unable to connect", "remote name could not be resolved", "the operation has timed out", "could not resolve host"))
            return $"{app} needs the internet to {verb}. Check your connection and try again.";
        return null;
    }
}
