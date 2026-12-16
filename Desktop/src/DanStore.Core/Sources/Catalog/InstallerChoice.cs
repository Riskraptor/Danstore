namespace DanStore.Core.Sources.Catalog;

/// <summary>Picks the file of a catalogue app that suits this computer.</summary>
public static class InstallerChoice
{
    /// <summary>
    /// The installer for this OS and processor; on an Arm PC an x64 one
    /// when there's no Arm build (Windows 11 and macOS run x64 apps).
    /// Within one processor, the kind of file each OS installs most smoothly comes first.
    /// </summary>
    /// <param name="canInstall">Whether this computer can install a kind of file ("rpm" needs rpm, "deb" needs dpkg); all kinds when null.</param>
    public static CatalogInstaller? Pick(CatalogApp app, OsKind os, string arch, Func<string, bool>? canInstall = null)
    {
        var name = OsName(os);
        var forOs = app.Installers.Where(i => string.Equals(i.Os, name, StringComparison.OrdinalIgnoreCase) && IsUsable(i) && (canInstall?.Invoke(i.Type.ToLowerInvariant()) ?? true)).ToList();
        var exact = Best(forOs.Where(i => string.Equals(i.Arch, arch, StringComparison.OrdinalIgnoreCase)), os);
        if (exact is not null) return exact;
        var emulated = arch == "arm64" && os != OsKind.Linux;
        return emulated ? Best(forOs.Where(i => string.Equals(i.Arch, "x64", StringComparison.OrdinalIgnoreCase)), os) : null;
    }

    public static string OsName(OsKind os) => os switch
    {
        OsKind.Windows => "windows",
        OsKind.MacOS => "macos",
        _ => "linux",
    };

    /// <summary>A file DanStore can trust and install: https, a SHA-256, and a kind it knows.</summary>
    private static bool IsUsable(CatalogInstaller installer) =>
        Uri.TryCreate(installer.Url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps &&
        installer.Sha256.Length == 64 && installer.Sha256.All(Uri.IsHexDigit) &&
        Preference(installer.Type) < int.MaxValue;

    private static CatalogInstaller? Best(IEnumerable<CatalogInstaller> installers, OsKind os) =>
        installers.OrderBy(i => Preference(i.Type, os)).FirstOrDefault();

    private static int Preference(string type, OsKind os = OsKind.Windows) => (type.ToLowerInvariant(), os) switch
    {
        ("exe" or "msi", OsKind.Windows) => 0,
        ("deb", OsKind.Linux) => 0,
        ("rpm", OsKind.Linux) => 1,
        ("appimage", OsKind.Linux) => 2,
        ("dmg", OsKind.MacOS) => 0,
        ("exe" or "msi" or "deb" or "rpm" or "appimage" or "dmg" or "zip", _) => 5,
        _ => int.MaxValue,
    };
}
