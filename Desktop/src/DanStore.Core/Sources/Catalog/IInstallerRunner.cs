namespace DanStore.Core.Sources.Catalog;

/// <summary>
/// Installs a checked installer file and finds installed copies, the way
/// this operating system does it: a setup program on Windows, a package or
/// AppImage on Linux, a disk image on macOS.
/// </summary>
public interface IInstallerRunner
{
    /// <summary>Whether this computer can install this kind of file ("exe", "deb", "dmg"…).</summary>
    bool CanInstall(string type);

    /// <summary>Installs the file. Returns null when it worked, else plain words for what went wrong.</summary>
    Task<string?> InstallAsync(string file, CatalogInstaller installer, CatalogApp app, CancellationToken ct);

    /// <summary>The installed version of the app (or "" when installed but its version is unknown), or null when it isn't installed.</summary>
    Task<string?> InstalledVersionAsync(CatalogApp app, CancellationToken ct);

    /// <summary>Uninstalls it. Returns null when it worked, else plain words for what went wrong.</summary>
    Task<string?> UninstallAsync(CatalogApp app, CancellationToken ct);
}

/// <summary>Downloads a file and checks it is exactly the one expected (size and SHA-256).</summary>
public interface IFileFetcher
{
    /// <summary>Throws when the download fails or the file isn't the one the catalogue lists.</summary>
    Task FetchAsync(Uri url, string path, string sha256, long size, IProgress<double>? progress, CancellationToken ct);
}
