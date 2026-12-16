namespace DanStore.Core.Sources.Managers.Winget;

/// <summary>
/// winget's exit codes (0x8A15…, from winget-cli's returnCodes.md) in plain words.
/// </summary>
public static class WingetCodes
{
    private const int NoApplicableInstaller = unchecked((int)0x8A150010);
    private const int HashMismatch = unchecked((int)0x8A150011);
    private const int NoApplicationsFound = unchecked((int)0x8A150014);
    private const int UpdateNotApplicable = unchecked((int)0x8A15002B);
    private const int BlockedByGroupPolicy = unchecked((int)0x8A15003A);
    private const int UpgradeVersionNotNewer = unchecked((int)0x8A15004F);
    private const int PackageAlreadyInstalled = unchecked((int)0x8A150061);
    private const int PackageIsPinned = unchecked((int)0x8A150068);
    private const int AppRunning = unchecked((int)0x8A150101);
    private const int InstallInProgress = unchecked((int)0x8A150102);
    private const int FileInUse = unchecked((int)0x8A150103);
    private const int MissingDependency = unchecked((int)0x8A150104);
    private const int DiskFull = unchecked((int)0x8A150105);
    private const int NotEnoughMemory = unchecked((int)0x8A150106);
    private const int NoNetwork = unchecked((int)0x8A150107);
    private const int RestartToFinish = unchecked((int)0x8A150109);
    private const int RestartFirst = unchecked((int)0x8A15010A);
    private const int RestartStarted = unchecked((int)0x8A15010B);
    private const int CancelledByUser = unchecked((int)0x8A15010C);
    private const int OtherVersionInstalled = unchecked((int)0x8A15010D);
    private const int NewerInstalled = unchecked((int)0x8A15010E);
    private const int BlockedByPolicy = unchecked((int)0x8A15010F);
    private const int AppInUseByAnother = unchecked((int)0x8A150111);
    private const int SystemNotSupported = unchecked((int)0x8A150113);

    /// <summary>Nothing was left to do (already installed, already the newest), or it's done once the PC restarts.</summary>
    public static bool MeansDone(int code) =>
        code is UpdateNotApplicable or UpgradeVersionNotNewer or PackageAlreadyInstalled or NewerInstalled or RestartToFinish or RestartStarted;

    public static bool NeedsRestart(int code) => code is RestartToFinish or RestartStarted;

    public static bool MeansNothingFound(int code) => code == NoApplicationsFound;

    /// <summary>An update winget offered but had nothing to install for this PC (another installer type, scope or processor).</summary>
    public static bool MeansNoUpdateHere(int code) => code is UpdateNotApplicable or UpgradeVersionNotNewer;

    public static string? Describe(int code, string app, OperationKind kind = OperationKind.Install) => code switch
    {
        NoApplicationsFound when kind != OperationKind.Install => $"{app} isn't installed any more, so there's nothing to {(kind == OperationKind.Update ? "update" : "uninstall")}.",
        NoApplicationsFound => $"winget doesn't have {app} any more.",
        NoApplicableInstaller => $"winget has no installer of {app} for this PC (its processor, Windows version or language).",
        HashMismatch => $"The {app} installer winget downloaded isn't the one its publisher listed, so it wasn't run. Try again later.",
        BlockedByGroupPolicy or BlockedByPolicy => $"Your organization's settings don't allow installing {app}.",
        PackageIsPinned => $"{app} is pinned in winget, so it isn't updated. Unpin it with \"winget pin remove\" to update it.",
        AppRunning or FileInUse or AppInUseByAnother => $"{app} is open. Close it and try again.",
        InstallInProgress => $"Another install is running, so {app} has to wait. Try again when it's done.",
        MissingDependency => $"{app} needs something this PC doesn't have, and winget couldn't add it.",
        DiskFull => $"There isn't enough free space for {app}. Free some space and try again.",
        NotEnoughMemory => $"There isn't enough free memory to install {app}. Close some apps and try again.",
        NoNetwork => $"{app} needs the internet to install. Check your connection and try again.",
        RestartFirst => $"Restart your computer, then try installing {app} again.",
        CancelledByUser => $"Installing {app} was cancelled.",
        OtherVersionInstalled => $"Another version of {app} is installed. Uninstall it first, then try again.",
        SystemNotSupported => $"{app} doesn't run on this version of Windows.",
        _ => null,
    };
}
