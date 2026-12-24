namespace DanStore.Core.Platform;

/// <summary>An app installed on this PC: an MSIX package or a classic program.</summary>
public sealed record InstalledApp
{
    /// <summary>Package family name for MSIX apps; the uninstall registry key for programs.</summary>
    public required string Id { get; init; }
    public required string Name { get; init; }
    public string? Publisher { get; init; }
    public string? Version { get; init; }
    public InstalledKind Kind { get; init; }
    public string? Architecture { get; init; }
    /// <summary>Full name of the installed MSIX package.</summary>
    public string? PackageFullName { get; init; }
    public string? InstallLocation { get; init; }
    /// <summary>A local file with the app's logo, when Windows has one.</summary>
    public string? LogoPath { get; init; }
    public DateTime? InstalledUtc { get; init; }
    public long? Size { get; init; }
    /// <summary>Signed by the Microsoft Store, so a Store listing exists.</summary>
    public bool FromStore { get; init; }
    /// <summary>A runtime other apps use (VCLibs, .NET, WinUI...).</summary>
    public bool IsFramework { get; init; }
    /// <summary>Part of Windows itself.</summary>
    public bool IsSystem { get; init; }
    /// <summary>There's something to open: not a codec, a print driver's helper or a part another app uses.</summary>
    public bool CanLaunch { get; init; }
    public bool CanUninstall { get; init; } = true;
    /// <summary>Uninstall needs an administrator (machine-wide program).</summary>
    public bool UninstallNeedsAdmin { get; init; }
    /// <summary>Uninstall key name of a classic program (its product code for MSI installs).</summary>
    public string? ProductCode { get; init; }
    public bool IsMsi { get; init; }
    /// <summary>The program's uninstall command line.</summary>
    public string? UninstallCommand { get; init; }
    /// <summary>The program's icon reference ("app.exe,0").</summary>
    public string? DisplayIcon { get; init; }
    /// <summary>The Start menu (or desktop) shortcut that opens it, for an app that doesn't say itself how it's opened.</summary>
    public string? Shortcut { get; init; }

    public string? PackageFamilyName => Kind == InstalledKind.Package ? Id : null;
}

public enum InstalledKind { Package, Program }

/// <summary>Progress of a Windows install, 0..1.</summary>
public delegate void InstallProgress(double fraction);

/// <summary>Everything DanStore needs from the operating system.</summary>
public interface IPlatform
{
    /// <summary>"x64", "arm64" or "x86": the processor, not this process.</summary>
    string SystemArchitecture { get; }
    Version OsVersion { get; }
    string OsDescription { get; }
    bool IsElevated { get; }
    /// <summary>The real thing, rather than the simulation used for previews and tests.</summary>
    bool CanInstall { get; }
    /// <summary>"Windows.Desktop" on PCs: the device family packages target.</summary>
    string DeviceFamily { get; }

    /// <summary>
    /// Microsoft Store apps (app packages and the Store's desktop apps) can be
    /// installed here: Windows only. Linux and macOS install from their own
    /// sources (Homebrew, Flathub, the maker's apps…), and the interface hides
    /// what only the Microsoft Store does when this is false.
    /// </summary>
    bool SupportsStoreApps => true;

    /// <summary>The memory fitted in this PC, in bytes, or null when it can't be read (then a game's memory needs go unchecked).</summary>
    long? InstalledMemory => null;

    /// <summary>
    /// The drivers installed for this PC's devices, named as app packages
    /// depend on them, or null when they can't be read (then Windows alone
    /// decides at install time). Read without administrator rights.
    /// </summary>
    IReadOnlyList<InstalledDriver>? GetInstalledDrivers();

    Task<IReadOnlyList<InstalledApp>> GetInstalledAppsAsync(CancellationToken ct);

    /// <summary>Installed version of a framework package for one architecture, or null.</summary>
    Version? GetFrameworkVersion(string identityName, string architecture);

    /// <summary>Installed version of a package family (any architecture), or null.</summary>
    Version? GetPackageVersion(string packageFamilyName);

    /// <summary>
    /// Whether Windows installed this package family from a whole bundle.
    /// Windows then takes updates only as a whole bundle: the parts for this
    /// PC alone are refused (0x80073CF3).
    /// </summary>
    bool IsInstalledAsBundle(string packageFamilyName) => false;

    /// <summary>The full paths of the programs running now (those this user can see), so a quiet update can leave open apps alone; null when they can't be listed.</summary>
    IReadOnlyList<string>? GetRunningPrograms() => [];

    /// <summary>Installs an MSIX/APPX (or bundle) with its framework packages.</summary>
    Task InstallPackageAsync(string packagePath, IReadOnlyList<string> dependencyPaths, PackageInstallOptions options, InstallProgress progress, CancellationToken ct);

    /// <summary>Runs a classic installer and waits for it. Returns the exit code.</summary>
    Task<int> RunInstallerAsync(string fileName, string? arguments, bool elevate, CancellationToken ct);

    Task UninstallAsync(InstalledApp app, CancellationToken ct);

    Task LaunchAsync(InstalledApp app);

    void OpenFolder(string path);
    void OpenUri(string uri);

    /// <summary>Looks (without changing anything) for Windows settings that stop installs.</summary>
    Task<IReadOnlyList<SystemCheckItem>> CheckAsync(CancellationToken ct);

    /// <summary>Puts those settings back. Asks for administrator rights once when needed.</summary>
    Task<RepairResult> RepairAsync(IReadOnlyCollection<WindowsFix> fixes, CancellationToken ct);
}

public sealed record PackageInstallOptions
{
    /// <summary>
    /// Make the app available to every account on this PC (needs an
    /// administrator). A package with a Windows service is then installed by
    /// an administrator too, as Windows requires (0x80073D28).
    /// </summary>
    public bool AllUsers { get; init; }
    /// <summary>
    /// Close the app if it is running. When false, an app in use gets its
    /// new version when it next closes (<see cref="FinishesOnClose"/>).
    /// </summary>
    public bool ForceAppShutdown { get; init; } = true;
    /// <summary>Allow installing an older version over a newer one.</summary>
    public bool AllowDowngrade { get; init; }
    /// <summary>A package from outside the Store (a file the user dropped in).</summary>
    public bool Sideloaded { get; init; }
    /// <summary>
    /// Called when the app was open and couldn't be closed, so Windows put
    /// the new version in place to take over when the app next closes.
    /// </summary>
    public Action? FinishesOnClose { get; init; }
}

/// <summary>A Windows install failed; the message is meant for people.</summary>
public sealed class InstallFailedException(string message, int? code = null, Exception? inner = null) : Exception(message, inner)
{
    public int? Code { get; } = code;
    /// <summary>What DanStore can do about it.</summary>
    public Remedy Remedy { get; init; }
    /// <summary>The Windows setting to put back, for <see cref="Platform.Remedy.Repair"/>.</summary>
    public WindowsFix? Fix { get; init; }
    /// <summary>
    /// The package needs a driver, Windows version or processor this PC
    /// doesn't have: trying again, downloading again or adding frameworks
    /// can't help until something on the PC changes.
    /// </summary>
    public bool NotForThisPc { get; init; }
    /// <summary>Windows' app deployment refused it, and <see cref="Code"/> is its HRESULT.</summary>
    public bool FromWindows { get; init; }
    /// <summary>Windows' own words about it, for the log; the message is DanStore's.</summary>
    public string? WindowsText { get; init; }
    /// <summary>
    /// Installed for this account after all: only making it available to every
    /// account failed, and the message says why ("It wasn't added for other accounts…").
    /// </summary>
    public bool InstalledForYou { get; init; }
    /// <summary>For whoever looks into it ("Exit code 1603"); never part of the message.</summary>
    public string? Details { get; init; }
    /// <summary>Only the app's publisher can help, so their website is worth offering.</summary>
    public bool OffersWebsite { get; init; }

    /// <summary>The exception for a failed Windows app deployment.</summary>
    public static InstallFailedException FromDeployment(int hresult, string? errorText, Exception? inner = null)
    {
        var diagnosis = DeploymentErrors.Describe(hresult, errorText);
        return new InstallFailedException(diagnosis.Message, hresult, inner)
        {
            Remedy = diagnosis.Remedy, Fix = diagnosis.Fix, NotForThisPc = diagnosis.NotForThisPc,
            FromWindows = true, WindowsText = string.IsNullOrWhiteSpace(errorText) ? null : DeploymentErrors.FirstSentence(errorText),
        };
    }
}
