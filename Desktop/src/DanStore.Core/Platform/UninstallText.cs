namespace DanStore.Core.Platform;

/// <summary>
/// What an uninstall that didn't finish says, under "Couldn't uninstall
/// {app}": what happened, in plain words, and where else the app can be
/// removed. An uninstall has no Retry button, so none is mentioned, and codes
/// go to the log, not the words.
/// </summary>
public static class UninstallText
{
    /// <summary>Where Windows itself removes programs.</summary>
    public const string WindowsSettings = "Windows Settings, under Apps > Installed apps";

    public static string NoUninstaller(string app) =>
        $"{app} didn't leave an uninstaller DanStore can run. You can remove it in {WindowsSettings}.";

    /// <summary>Windows didn't start the app's uninstaller, by the error it gave.</summary>
    public static string WontStart(string app, int? error) => error switch
    {
        1223 => $"The administrator prompt was declined, so {app} wasn't uninstalled.",
        225 => $"Windows Security blocked {app}'s uninstaller as unsafe, so DanStore didn't run it.",
        2 or 3 => $"{app}'s uninstaller is missing. You can remove {app} in {WindowsSettings}.",
        _ => $"Windows wouldn't start {app}'s uninstaller. Try again, or remove {app} in {WindowsSettings}.",
    };

    /// <summary>
    /// What the uninstaller's exit code means; null when it worked (3010 and
    /// 1641: it did, and Windows finishes at the next restart).
    /// </summary>
    public static string? FromExit(string app, int code) => code switch
    {
        0 or 3010 or 1641 => null,
        1602 => $"The uninstall was cancelled, so {app} is still installed.",
        _ => $"{app}'s uninstaller stopped before it finished. Try again, or remove {app} in {WindowsSettings}.",
    };
}
