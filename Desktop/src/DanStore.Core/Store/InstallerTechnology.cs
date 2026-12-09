namespace DanStore.Core.Store;

/// <summary>
/// What a desktop installer is built with. Store manifests only ever say
/// "exe" or "msi", so it's read from what the installer leaves behind.
/// </summary>
public static class InstallerTechnology
{
    /// <summary>
    /// An Inno Setup installer: it registers itself in Installed apps under
    /// its AppId followed by "_is1", or the manifest says so.
    /// </summary>
    public static bool IsInno(Win32Installer installer) =>
        string.Equals(installer.InstallerType, "inno", StringComparison.OrdinalIgnoreCase)
        || installer.ProductCodes.Any(code => code is not null && code.EndsWith("_is1", StringComparison.OrdinalIgnoreCase));
}
