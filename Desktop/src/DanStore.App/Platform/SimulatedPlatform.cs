using System.Diagnostics;
using DanStore.Core.Platform;

namespace DanStore.App.Platform;

/// <summary>
/// A pretend Windows PC with a realistic set of apps, used to preview and
/// test the interface away from Windows. Store data is still real; only
/// installing is simulated.
/// </summary>
public sealed class SimulatedPlatform : IPlatform
{
    private readonly object _gate = new();
    private readonly List<InstalledApp> _apps =
    [
        Package("Microsoft.WindowsTerminal_8wekyb3d8bbwe", "Windows Terminal", "Microsoft Corporation", "1.20.11381.0", "x64", 40),
        Package("5319275A.WhatsAppDesktop_cv1g1gvanyjgm", "WhatsApp", "WhatsApp Inc.", "2.2400.6.0", "x64", 70),
        Package("SpotifyAB.SpotifyMusic_zpdnekdrzrea0", "Spotify", "Spotify AB", "1.200.880.0", "x86", 120),
        Package("Microsoft.WindowsCalculator_8wekyb3d8bbwe", "Calculator", "Microsoft Corporation", "11.2307.4.0", "x64", 200),
        Package("Microsoft.WindowsNotepad_8wekyb3d8bbwe", "Notepad", "Microsoft Corporation", "11.2310.13.0", "x64", 200),
        Package("Microsoft.Paint_8wekyb3d8bbwe", "Paint", "Microsoft Corporation", "11.2306.30.0", "x64", 210),
        Package("4DF9E0F8.Netflix_mcm4njqhnhss8", "Netflix", "Netflix, Inc.", "6.99.5.0", "x64", 330),
        Package("Microsoft.PowerAutomateDesktop_8wekyb3d8bbwe", "Power Automate", "Microsoft Corporation", "11.2401.28.0", "x64", 18),
        Package("Microsoft.VCLibs.140.00.UWPDesktop_8wekyb3d8bbwe", "Microsoft Visual C++ 2015 UWP Desktop Runtime", "Microsoft Platform Extensions", "14.0.33519.0", "x64", 400, framework: true),
        Package("Microsoft.UI.Xaml.2.8_8wekyb3d8bbwe", "Microsoft.UI.Xaml.2.8", "Microsoft Platform Extensions", "8.2310.30001.0", "x64", 400, framework: true),
        Program("Google Chrome", "Google LLC", "131.0.6778.86", 610, machine: true),
        Program("7-Zip 24.08 (x64)", "Igor Pavlov", "24.08", 6, machine: true),
        Program("VLC media player", "VideoLAN", "3.0.21", 160, machine: true),
        Program("Microsoft Visual Studio Code (User)", "Microsoft Corporation", "1.96.2", 380, machine: false),
        Program("Discord", "Discord Inc.", "1.0.9175", 410, machine: false),
    ];

    private static InstalledApp Package(string family, string name, string publisher, string version, string arch, int daysAgo, bool framework = false) => new()
    {
        Id = family,
        Name = name,
        Publisher = publisher,
        Version = version,
        Kind = InstalledKind.Package,
        Architecture = arch,
        PackageFullName = $"{family[..family.LastIndexOf('_')]}_{version}_{arch}__{family[(family.LastIndexOf('_') + 1)..]}",
        InstalledUtc = DateTime.UtcNow.AddDays(-daysAgo),
        FromStore = !framework,
        IsFramework = framework,
        CanLaunch = !framework,
        CanUninstall = !framework,
        InstallLocation = $@"C:\Program Files\WindowsApps\{family}",
    };

    private static InstalledApp Program(string name, string publisher, string version, int days, bool machine) => new()
    {
        Id = (machine ? "HKLM\\" : "HKCU\\") + name,
        Name = name,
        Publisher = publisher,
        Version = version,
        Kind = InstalledKind.Program,
        InstalledUtc = DateTime.UtcNow.AddDays(-days),
        Size = (long)name.Length * 9_300_000,
        UninstallNeedsAdmin = machine,
        CanLaunch = true,
        InstallLocation = machine ? $@"C:\Program Files\{name}" : $@"C:\Users\You\AppData\Local\Programs\{name}",
    };

    public string SystemArchitecture => "x64";
    public Version OsVersion { get; } = new(10, 0, 26100, 2605);
    public string OsDescription => "Windows 11 (build 26100) · x64 · preview";
    public bool IsElevated => false;
    public bool CanInstall => false;
    public string DeviceFamily { get; set; } = PcProfile.Desktop;
    /// <summary>False to see DanStore as it is on Linux and macOS, without the Microsoft Store.</summary>
    public bool SupportsStoreApps { get; set; } = true;

    /// <summary>The pretend PC's memory: 16 GB, change it to preview what the requirements card says.</summary>
    public long? InstalledMemory { get; set; } = 16L << 30;

    /// <summary>
    /// The pretend PC's drivers (an AMD graphics card and Realtek audio);
    /// replace them to preview what DanStore says about driver-bound apps.
    /// Null means "couldn't read the drivers".
    /// </summary>
    public List<InstalledDriver>? Drivers { get; set; } =
    [
        new(InstalledDriver.ConstraintNameFor("Advanced Micro Devices, Inc.", "UWPPair.inf"), "Advanced Micro Devices, Inc.", "UWPPair.inf", new Version(32, 2520, 0, 0), new DateTime(2025, 3, 5), "AMD-UWP Version Control"),
        new(InstalledDriver.ConstraintNameFor("Realtek", "RealtekRS5HSA.inf"), "Realtek", "RealtekRS5HSA.inf", new Version(12, 0, 6000, 399), new DateTime(2026, 11, 3), "Realtek Hardware Support Application"),
    ];

    public IReadOnlyList<InstalledDriver>? GetInstalledDrivers()
    {
        lock (_gate) return Drivers?.ToList();
    }

    public Task<IReadOnlyList<InstalledApp>> GetInstalledAppsAsync(CancellationToken ct)
    {
        lock (_gate) return Task.FromResult<IReadOnlyList<InstalledApp>>(_apps.ToList());
    }

    public Version? GetFrameworkVersion(string identityName, string architecture)
    {
        lock (_gate)
        {
            return _apps.Where(a => a.IsFramework && a.Id.StartsWith(identityName + "_", StringComparison.OrdinalIgnoreCase) && a.Architecture == architecture)
                .Select(a => Version.Parse(a.Version!))
                .DefaultIfEmpty()
                .Max();
        }
    }

    public Version? GetPackageVersion(string packageFamilyName)
    {
        lock (_gate)
        {
            return _apps.FirstOrDefault(a => a.Id.Equals(packageFamilyName, StringComparison.OrdinalIgnoreCase)) is { Version: { } v } ? Version.Parse(v) : null;
        }
    }

    /// <summary>When set, installing an app package stops halfway until this completes (to preview or test what shows meanwhile).</summary>
    public TaskCompletionSource? PackageGate { get; set; }

    public async Task InstallPackageAsync(string packagePath, IReadOnlyList<string> dependencyPaths, PackageInstallOptions options, InstallProgress progress, CancellationToken ct)
    {
        for (var i = 1; i <= 20; i++)
        {
            await Task.Delay(90, ct);
            progress(i / 20.0);
            if (i == 10 && PackageGate is { } gate) await gate.Task.WaitAsync(ct);
        }
        var name = Path.GetFileNameWithoutExtension(packagePath);
        if (DanStore.Core.Store.PackageNames.TryParseFullName(name, out var identity, out var version, out var arch, out var publisher))
        {
            var family = $"{identity}_{publisher}";
            lock (_gate)
            {
                var existing = _apps.FindIndex(a => a.Id.Equals(family, StringComparison.OrdinalIgnoreCase));
                var app = Package(family, existing >= 0 ? _apps[existing].Name : identity.Split('.').Last(), existing >= 0 ? _apps[existing].Publisher ?? "" : "",
                    version.ToString(), arch == "neutral" ? "x64" : arch, 0);
                if (existing >= 0) _apps[existing] = app;
                else _apps.Add(app);
            }
        }
    }

    /// <summary>When set, an app's own installer runs until this completes (to preview or test what shows meanwhile).</summary>
    public TaskCompletionSource? InstallerGate { get; set; }

    /// <summary>What an app's own installer exits with (3010: installed, restart to finish).</summary>
    public int InstallerExitCode { get; set; }

    public async Task<int> RunInstallerAsync(string fileName, string? arguments, bool elevate, CancellationToken ct)
    {
        await Task.Delay(1500, ct);
        if (InstallerGate is { } gate) await gate.Task.WaitAsync(ct);
        // Its program shows up in Installed apps, as a real installer's does.
        var name = Path.GetFileNameWithoutExtension(fileName);
        lock (_gate)
        {
            if (!_apps.Any(a => a.Name == name)) _apps.Add(Program(name, "", "1.0", 0, machine: false));
        }
        return InstallerExitCode;
    }

    public async Task UninstallAsync(InstalledApp app, CancellationToken ct)
    {
        await Task.Delay(700, ct);
        lock (_gate) _apps.RemoveAll(a => a.Id == app.Id);
    }

    public Task LaunchAsync(InstalledApp app) => Task.CompletedTask;

    /// <summary>The pretend PC's running programs, by full path (none unless a test opens some).</summary>
    public List<string> Running { get; } = [];

    public IReadOnlyList<string>? GetRunningPrograms()
    {
        lock (_gate) return Running.ToList();
    }

    /// <summary>Settings the pretend PC has turned off, for previews and tests of "Check this PC".</summary>
    public HashSet<WindowsFix> TurnedOff { get; } = [];

    public Task<IReadOnlyList<SystemCheckItem>> CheckAsync(CancellationToken ct)
    {
        lock (_gate)
        {
            IReadOnlyList<SystemCheckItem> items =
            [
                TurnedOff.Contains(WindowsFix.Firewall)
                    ? new("Windows Firewall service", CheckStatus.Problem, "Turned off. Store apps can't install while it's off, though it doesn't have to block anything.", WindowsFix.Firewall)
                    : new("Windows Firewall service", CheckStatus.Ok, "Running"),
                TurnedOff.Contains(WindowsFix.AppServices)
                    ? new("App install services", CheckStatus.Problem, "AppX Deployment Service is turned off. Windows can't install, register or license Store apps while it's off.", WindowsFix.AppServices)
                    : new("App install services", CheckStatus.Ok, "On"),
                TurnedOff.Contains(WindowsFix.AppInstallPolicy)
                    ? new("App install policy", CheckStatus.Problem, "Only administrators may install apps.", WindowsFix.AppInstallPolicy)
                    : new("App install policy", CheckStatus.Ok, "Nothing blocks installs"),
                TurnedOff.Contains(WindowsFix.InstallerService)
                    ? new("Windows Installer", CheckStatus.Warning, "Windows Installer is turned off, so desktop apps that come as MSI files can't install.", WindowsFix.InstallerService)
                    : new("Windows Installer", CheckStatus.Ok, "On"),
            ];
            return Task.FromResult(items);
        }
    }

    public async Task<RepairResult> RepairAsync(IReadOnlyCollection<WindowsFix> fixes, CancellationToken ct)
    {
        await Task.Delay(400, ct);
        lock (_gate)
        {
            foreach (var fix in fixes) TurnedOff.Remove(fix);
        }
        return fixes.Count == 0 ? RepairResult.Nothing : new RepairResult(true, false, string.Join(" ", fixes.Select(f => DeploymentErrors.Describe(f) + ": done.")));
    }

    public void OpenFolder(string path) => Open(path);

    public void OpenUri(string uri)
    {
        if (Opening is { } opening) opening(uri);
        else Open(uri);
    }

    /// <summary>When set, given each link instead of opening it, so a test can check where a button goes without anything launching.</summary>
    public Action<string>? Opening { get; set; }

    private static void Open(string target)
    {
        try
        {
            if (OperatingSystem.IsLinux()) Process.Start(new ProcessStartInfo("xdg-open", target) { UseShellExecute = false });
            else Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            DanStore.Core.Log.Warn($"Couldn't open {target}: {ex.Message}");
        }
    }
}
