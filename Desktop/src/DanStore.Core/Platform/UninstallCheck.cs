namespace DanStore.Core.Platform;

/// <summary>
/// Whether a program is still in Installed apps after its uninstaller ran.
/// Some uninstallers remove the program and still exit with an error code;
/// what counts is whether the program is gone.
/// </summary>
public static class UninstallCheck
{
    /// <summary>
    /// The program's entry is still listed: the same key, from the 64-bit or
    /// the 32-bit view of the registry ("HKLM\PawnIO", "HKLM32\PawnIO").
    /// </summary>
    public static bool StillListed(InstalledApp app, IReadOnlyList<InstalledApp> programs) =>
        programs.Any(p => p.Kind == InstalledKind.Program && string.Equals(KeyName(p.Id), KeyName(app.Id), StringComparison.OrdinalIgnoreCase));

    private static string KeyName(string id) => id[(id.IndexOf('\\') + 1)..];
}
