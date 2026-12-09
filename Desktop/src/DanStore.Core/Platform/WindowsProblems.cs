namespace DanStore.Core.Platform;

/// <summary>A Windows setting DanStore can put back so installs work again.</summary>
public enum WindowsFix
{
    /// <summary>Windows Firewall and the filtering engine under it: Windows refuses to install Store apps without them.</summary>
    Firewall,
    /// <summary>The services that install, register and license Store apps.</summary>
    AppServices,
    /// <summary>Policies that block installing apps, or stop Store apps from opening.</summary>
    AppInstallPolicy,
    /// <summary>Windows Installer, which desktop apps packaged as MSI need.</summary>
    InstallerService,
    /// <summary>Hosts-file entries that block Microsoft's Store servers.</summary>
    HostsFile,
}

/// <summary>What to do about a failed Windows install.</summary>
public enum Remedy
{
    None,
    /// <summary>Put a Windows setting back (<see cref="DeploymentDiagnosis.Fix"/>), then try again.</summary>
    Repair,
    /// <summary>Look for Windows settings that block installs and put them back, then try again.</summary>
    CheckWindows,
    /// <summary>Windows is busy; try again shortly.</summary>
    WaitAndRetry,
    /// <summary>Install every framework Windows Update offers for the app, then try again.</summary>
    AllFrameworks,
    /// <summary>Download the files again.</summary>
    Redownload,
    /// <summary>A newer version is installed already: nothing to do.</summary>
    AlreadyNewer,
}

/// <param name="NotForThisPc">The package needs a driver, Windows version or processor this PC doesn't have.</param>
public sealed record DeploymentDiagnosis(string Message, Remedy Remedy = Remedy.None, WindowsFix? Fix = null, bool NotForThisPc = false);

public enum CheckStatus { Ok, Warning, Problem }

/// <summary>One line of "Check this PC".</summary>
public sealed record SystemCheckItem(string Title, CheckStatus Status, string Detail, WindowsFix? Fix = null)
{
    public bool CanFix => Fix is not null && Status != CheckStatus.Ok;
}

public sealed record RepairResult(bool Succeeded, bool NeedsRestart, string Message)
{
    public static RepairResult Nothing { get; } = new(true, false, "Nothing needed fixing.");
}

/// <summary>
/// What Windows' app deployment errors (HRESULT 0x80073CF0 and up, plus the
/// common system ones) mean for people, and what DanStore can do about each.
/// </summary>
public static class DeploymentErrors
{
    public const int AlreadyInstalled = unchecked((int)0x80073CFB);
    public const int Downgrade = unchecked((int)0x80073D06);
    public const int Cancelled = unchecked((int)0x80073CF8);
    /// <summary>The package has a Windows service, so only an administrator can install it.</summary>
    public const int NeedsAdministrator = unchecked((int)0x80073D28);

    public static DeploymentDiagnosis Describe(int hresult, string? errorText = null) => unchecked((uint)hresult) switch
    {
        0x80073CF0 => new("Windows couldn't open the app file; the download may be damaged.", Remedy.Redownload),
        0x80073CF1 => new("Windows couldn't find a package this app needs."),
        0x80073CF2 => new("Windows says the app file isn't valid; the download may be damaged.", Remedy.Redownload),
        0x80073CF3 => new("A component this app needs is missing or too old, and Windows couldn't add it.", Remedy.AllFrameworks),
        0x80073CF4 or 0x80070070 or 0x80070027 => new("There isn't enough free space on the system drive to install this app. Free up some space and try again."),
        0x80073CF5 => new("Windows lost access to the app file while installing it.", Remedy.WaitAndRetry),
        0x80073CF6 => new("Windows couldn't register the app; a Windows service it needs may be turned off.", Remedy.CheckWindows),
        0x80073CF7 => new("Windows couldn't remove the old version first.", Remedy.WaitAndRetry),
        0x80073CF8 => new("The install was cancelled."),
        // Windows' own words ("Deployment of package failed. See http://go.microsoft.com/…")
        // say no more than this; they go to the log (InstallFailedException.WindowsText).
        0x80073CF9 => new(CouldNotInstall, Remedy.CheckWindows),
        0x80073CFA => new(Explain(errorText, "Windows couldn't remove the app.")),
        0x80073CFC => new("Windows has to repair this app before it can change it. Uninstall it, then install it again."),
        // "A prerequisite for an install could not be satisfied": a driver or
        // Windows version (no amount of frameworks helps), or a framework.
        0x80073CFD when Mentions(errorText, "driver") =>
            new("This app needs a device driver this PC doesn't have, or a newer one. Update your graphics, audio or other device drivers, then try again.", NotForThisPc: true),
        0x80073CFD when Mentions(errorText, "operating system", "OS version", "version of Windows", "Windows version", "TargetDeviceFamily") =>
            new("This app needs a newer version of Windows. Update Windows, then try again.", NotForThisPc: true),
        0x80073CFD => new("Something this app needs isn't on this PC, or this version of Windows is too old for it.", Remedy.AllFrameworks),
        0x80073CFE or 0x80073D07 => new("Windows' app database is damaged. Run \"DISM /Online /Cleanup-Image /RestoreHealth\" as administrator, restart, then try again."),
        0x80073CFF => new("Windows is set to install only apps that come through the Microsoft Store app.", Remedy.Repair, WindowsFix.AppInstallPolicy),
        0x80073D00 => new("Windows is updating this app right now.", Remedy.WaitAndRetry),
        0x80073D01 or 0x80073D21 or 0x80073D22 or 0x80073D23 => new("A Windows policy blocks installing apps (often set by a tweaking tool or an organisation).", Remedy.Repair, WindowsFix.AppInstallPolicy),
        0x80073D02 => new("The app is in use and Windows couldn't close it. Close it and try again.", Remedy.WaitAndRetry),
        0x80073D05 => new("Windows couldn't remove the old version's data. Restart your PC, then try again."),
        0x80073D06 => new("A newer version of this app is already installed.", Remedy.AlreadyNewer),
        0x80073D0A => new("The Windows Firewall service is turned off, and Windows won't install Store apps without it (it doesn't have to block anything).", Remedy.Repair, WindowsFix.Firewall),
        0x80073D0B => new("Windows couldn't move the app to its install folder.", Remedy.WaitAndRetry),
        0x80073D0C => new("Windows couldn't use the drive it installs apps to: it says the drive isn't empty. If you changed where new apps are saved, set it back in Settings › System › Storage, then try again."),
        0x80073D0D => new("The drive Windows installs apps to is offline. Reconnect it, or change where new apps are saved in Settings › System › Storage."),
        0x80073D0E => new("The drive Windows installs apps to has errors. Run \"chkdsk /f\" on it, then try again."),
        0x80073D10 => new("This app doesn't support this PC's processor.", NotForThisPc: true),
        0x80073D11 => new("This PC has reached Windows' limit of apps installed from outside the Store. Remove one, then try again."),
        0x80073D13 => new("Windows can install apps only to an NTFS drive. Change where new apps are saved in Settings › System › Storage."),
        0x80073D19 => new("Windows is signing someone out, which pauses installs.", Remedy.WaitAndRetry),
        0x80073D1B => new("SmartScreen flagged this app, so Windows won't install it."),
        0x80073D1C => new("SmartScreen took too long to check the app.", Remedy.WaitAndRetry),
        0x80073D1D => new("This version of Windows doesn't support a way DanStore asked it to install the app. Update Windows, then try again."),
        0x80073D1F => new("Windows can't install from a network drive. Choose a download folder on this PC in DanStore's Settings."),
        0x80073D28 => new("This app includes a Windows service, so an administrator must install it."),
        0x80070422 => new("A Windows service needed for installs is turned off.", Remedy.CheckWindows),
        0x80070426 or 0x8007042C => new("A Windows service needed for installs isn't running.", Remedy.CheckWindows),
        0x80070005 => new("Windows refused access while installing.", Remedy.CheckWindows),
        0x80070020 or 0x80070021 => new("Another program is using a file the install needs.", Remedy.WaitAndRetry),
        0x8007000E => new("There isn't enough memory to install. Close some apps and try again."),
        // "The parameter is incorrect": something in the package Windows won't
        // take (characters in its name, say), or an option it won't take.
        0x80070057 => new("Windows didn't accept the app's package: it says part of it isn't valid."),
        0x800B0100 or 0x800B0109 or 0x800B010A or 0x800B0101 or 0x80096004 or 0x800B0004 =>
            new("Windows doesn't trust the app's signature. Check that this PC's date and time are right, then try again."),
        // The code and Windows' words go to the log and the details line, never the message.
        _ => new(CouldNotInstall),
    };

    private const string CouldNotInstall = "Windows couldn't install the app.";

    /// <summary>
    /// What to tell people when Windows refused to install <paramref name="app"/>,
    /// with its name and what to do next, for the codes where the general words
    /// of <see cref="Describe(int, string?)"/> would leave them stuck; null for
    /// the rest. <paramref name="forEveryone"/> is "Make Store apps available to
    /// everyone on this PC", with which an administrator installs it.
    /// </summary>
    public static string? ForApp(int hresult, string app, bool forEveryone) => unchecked((uint)hresult) switch
    {
        0x80073D28 => forEveryone
            ? $"{app} includes a Windows service, so an administrator must install it. Select Retry, then select Yes when Windows asks for administrator permission."
            : $"{app} includes a Windows service, so an administrator must install it. Turn on \"Make Store apps available to everyone on this PC\" in Settings, then select Retry.",
        0x80073D02 => $"Windows couldn't finish because {app} or something it uses is open. Close {app}, then select Retry.",
        0x80073CF1 => $"Windows couldn't find a package that {app} needs. Select Retry.",
        0x80073D0C => $"Windows couldn't use the drive it installs apps to: it says the drive isn't empty. If you changed where new apps are saved, set it back in Settings › System › Storage, then select Retry.",
        0x80073D1D => $"This version of Windows doesn't support a way DanStore asked it to install {app}. Update Windows, then select Retry.",
        0x80070057 => $"Windows didn't accept {app}'s package: it says part of it isn't valid. Select Retry. If it fails again, only the app's publisher can fix it.",
        _ when Describe(hresult).Message == CouldNotInstall => $"Windows couldn't install {app}. Select Retry. If it fails again, Check this PC can look for the cause.",
        _ => null,
    };

    private static bool Mentions(string? text, params string[] words) =>
        text is not null && words.Any(w => text.Contains(w, StringComparison.OrdinalIgnoreCase));

    /// <summary>Windows' own text when it says more than the generic message.</summary>
    private static string Explain(string? errorText, string fallback) =>
        string.IsNullOrWhiteSpace(errorText) ? fallback : $"{fallback} Windows said: {FirstSentence(errorText)}";

    public static string FirstSentence(string text)
    {
        text = text.Replace("\r", " ").Replace("\n", " ").Trim();
        while (text.Contains("  ", StringComparison.Ordinal)) text = text.Replace("  ", " ");
        var cut = text.IndexOf(". ", StringComparison.Ordinal);
        if (cut > 20) text = text[..(cut + 1)];
        return text.Length > 300 ? text[..300] + "…" : text;
    }

    /// <summary>A "fix" for people, to go with the problem.</summary>
    public static string Describe(WindowsFix fix) => fix switch
    {
        WindowsFix.Firewall => "Turn the Windows Firewall service back on",
        WindowsFix.AppServices => "Turn the app install services back on",
        WindowsFix.AppInstallPolicy => "Remove the policy that blocks app installs",
        WindowsFix.InstallerService => "Turn Windows Installer back on",
        WindowsFix.HostsFile => "Unblock Microsoft's Store servers in the hosts file",
        _ => fix.ToString(),
    };
}
