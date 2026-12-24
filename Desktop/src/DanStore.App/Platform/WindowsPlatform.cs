#if WINDOWS
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;
using DanStore.App.Services;
using DanStore.Core;
using DanStore.Core.Downloads;
using DanStore.Core.Platform;
using DanStore.Core.Settings;
using DanStore.Core.Sources;
using DanStore.Core.Store;
using Windows.ApplicationModel;
using Windows.Foundation;
using Windows.Management.Deployment;

namespace DanStore.App.Platform;

/// <summary>
/// Windows itself: installs through the same deployment service the Store
/// uses (PackageManager), lists packages and classic programs, runs
/// installers with an admin prompt only when one is needed.
/// </summary>
[SupportedOSPlatform("windows10.0.17763.0")]
public sealed partial class WindowsPlatform : IPlatform
{
    private readonly Lazy<PackageManager> _packageManager = new(() => new PackageManager());
    private readonly string _iconCache;

    private PackageManager _packages => _packageManager.Value;

    public WindowsPlatform(string iconCache)
    {
        _iconCache = iconCache;
        Directory.CreateDirectory(iconCache);
    }

    public string SystemArchitecture { get; } = RuntimeInformation.OSArchitecture switch
    {
        Architecture.Arm64 => "arm64",
        Architecture.X86 => "x86",
        Architecture.Arm => "arm",
        _ => "x64",
    };

    public Version OsVersion { get; } = Environment.OSVersion.Version;

    public string OsDescription => $"Windows {(OsVersion.Build >= 22000 ? "11" : "10")} (build {OsVersion.Build}) · {SystemArchitecture}";

    public bool IsElevated { get; } = new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);

    public bool CanInstall => true;

    public string DeviceFamily { get; } = ReadDeviceFamily();

    private static string ReadDeviceFamily()
    {
        try
        {
            return Windows.System.Profile.AnalyticsInfo.VersionInfo.DeviceFamily is { Length: > 0 } family ? family : PcProfile.Desktop;
        }
        catch (Exception ex) when (ex is COMException or TypeInitializationException or InvalidCastException)
        {
            return PcProfile.Desktop;
        }
    }

    // The memory fitted, as the firmware reports it: Windows' own "usable" figure is a
    // little lower (some is kept for graphics), and a "16 GB" game means fitted memory.
    public long? InstalledMemory { get; } = GetPhysicallyInstalledSystemMemory(out var kilobytes) && kilobytes > 0 ? (long)kilobytes * 1024 : null;

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetPhysicallyInstalledSystemMemory(out ulong totalMemoryInKilobytes);

    public IReadOnlyList<InstalledDriver>? GetInstalledDrivers()
    {
        try
        {
            return WindowsDrivers.Read();
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException or InvalidOperationException or Win32Exception)
        {
            Log.Warn($"Couldn't read the installed drivers: {ex.Message}");
            return null;
        }
    }

    public Task<IReadOnlyList<InstalledApp>> GetInstalledAppsAsync(CancellationToken ct) => Task.Run<IReadOnlyList<InstalledApp>>(() =>
    {
        var list = new List<InstalledApp>();
        var shortcuts = Shortcuts();
        try
        {
            list.AddRange(ReadPackages(shortcuts, ct));
        }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or InvalidCastException or TypeInitializationException)
        {
            // The app database is unreachable (State Repository turned off on
            // some tweaked builds): still list the classic programs.
            Log.Warn($"Couldn't list Store apps: {ex.Message}");
        }
        list.AddRange(WindowsPrograms.Read(_iconCache, shortcuts, ct));
        return list;
    }, ct);

    private static IReadOnlyList<LaunchCandidate> Shortcuts()
    {
        try
        {
            return PackageLauncher.StartMenuShortcuts();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"Couldn't read the Start menu: {ex.Message}");
            return [];
        }
    }

    /// <summary>Packages Windows couldn't describe the last time either: not waited for again.</summary>
    private readonly HashSet<string> _undescribed = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Every app package. While Windows installs or removes one, reading it
    /// fails for a moment ("Element not found"), and the app would drop out of
    /// the list: so the list is then read again, twice at most.
    /// </summary>
    private List<InstalledApp> ReadPackages(IReadOnlyList<LaunchCandidate> shortcuts, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            var apps = new List<InstalledApp>();
            var skipped = new List<(string Name, string Why)>();
            var packages = _packages.FindPackagesForUserWithPackageTypes(string.Empty, PackageTypes.Main | PackageTypes.Framework).ToList();
            ReadEntries(packages, ct);
            foreach (var package in packages)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    if (Describe(package, shortcuts) is { } app) apps.Add(app);
                }
                catch (COMException ex)
                {
                    skipped.Add((NameOf(package), ex.Message.Trim()));
                }
            }
            List<(string Name, string Why)> news;
            lock (_undescribed) news = skipped.Where(s => !_undescribed.Contains(s.Name)).ToList();
            if (news.Count > 0 && attempt < 3)
            {
                ct.WaitHandle.WaitOne(TimeSpan.FromMilliseconds(500 * attempt));
                continue;
            }
            foreach (var (name, why) in news) Log.Warn($"Left {name} out of the installed apps, because Windows couldn't describe it: {why}");
            lock (_undescribed)
            {
                _undescribed.Clear();
                _undescribed.UnionWith(skipped.Select(s => s.Name));
            }
            return apps;
        }
    }

    /// <summary>Whether each package has something to open, by its full name (which holds its version).</summary>
    private readonly ConcurrentDictionary<string, bool> _opens = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Asks Windows which of these can be opened. Most packages can't: codecs,
    /// print drivers' helpers, parts other apps use. A few at a time, because
    /// one after the other takes seconds the first time.
    /// </summary>
    private void ReadEntries(IReadOnlyList<Package> packages, CancellationToken ct) =>
        Parallel.ForEach(packages, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = ct }, package =>
        {
            try
            {
                if (package.IsFramework || _opens.ContainsKey(package.Id.FullName)) return;
                var opens = package.GetAppListEntriesAsync().AsTask(ct).GetAwaiter().GetResult().Count > 0;
                // Just installed: Windows may still be adding it to the Start menu, so "nothing" isn't kept yet.
                if (opens || DateTimeOffset.Now - package.InstalledDate > TimeSpan.FromMinutes(5)) _opens[package.Id.FullName] = opens;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Not known: it keeps its Open button, which says so if there's nothing to open.
            }
        });

    private static string NameOf(Package package)
    {
        try { return package.Id.FullName; }
        catch (COMException) { return "a package"; }
    }

    /// <summary>One package as the library shows it; null for what isn't an app of its own. Throws when Windows can't describe it.</summary>
    private InstalledApp? Describe(Package package, IReadOnlyList<LaunchCandidate> shortcuts)
    {
        var id = package.Id;
        if (package.IsResourcePackage || package.IsBundle) return null;
        var signature = package.SignatureKind;
        string? location = null;
        try { location = package.InstalledLocation?.Path; }
        catch (Exception ex) when (ex is COMException or FileNotFoundException or UnauthorizedAccessException) { }
        string? logo = null;
        try
        {
            if (package.Logo is { IsFile: true } uri && File.Exists(uri.LocalPath)) logo = uri.LocalPath;
        }
        catch (Exception ex) when (ex is COMException or ArgumentException) { }
        string name;
        try { name = package.DisplayName; }
        catch (COMException) { name = id.Name; }
        if (string.IsNullOrWhiteSpace(name) || name.StartsWith("ms-resource:", StringComparison.OrdinalIgnoreCase)) name = id.Name;

        var isSystem = signature == PackageSignatureKind.System;
        var opens = !package.IsFramework && (!_opens.TryGetValue(id.FullName, out var known) || known);
        // A desktop program's helper ("Adobe Acrobat", which adds Acrobat to Explorer's menus)
        // has nothing to open itself; its name still says which program was meant.
        var shortcut = opens || isSystem || package.IsFramework ? null : LaunchMatch.Named(shortcuts, name)?.Target;
        var v = id.Version;
        return new InstalledApp
        {
            Id = id.FamilyName,
            Name = name,
            Publisher = SafeString(() => package.PublisherDisplayName),
            Version = $"{v.Major}.{v.Minor}.{v.Build}.{v.Revision}",
            Kind = InstalledKind.Package,
            Architecture = ArchName(id.Architecture),
            PackageFullName = id.FullName,
            InstallLocation = location,
            LogoPath = logo,
            InstalledUtc = package.InstalledDate.UtcDateTime is { Year: > 2000 } d ? d : null,
            FromStore = signature == PackageSignatureKind.Store,
            IsFramework = package.IsFramework,
            IsSystem = isSystem,
            CanLaunch = opens || shortcut is not null,
            CanUninstall = !isSystem && !package.IsFramework,
            Shortcut = shortcut,
        };
    }

    // Compared by value: the Arm64 member is only declared from Windows 10 1903.
    private static string ArchName(Windows.System.ProcessorArchitecture arch) => (int)arch switch
    {
        9 => "x64",
        0 => "x86",
        12 => "arm64",
        5 => "arm",
        _ => "neutral",
    };

    private static string? SafeString(Func<string> read)
    {
        try
        {
            var value = read();
            return string.IsNullOrWhiteSpace(value) || value.StartsWith("ms-resource:", StringComparison.OrdinalIgnoreCase) ? null : value;
        }
        catch (COMException) { return null; }
    }

    public Version? GetFrameworkVersion(string identityName, string architecture)
    {
        Version? best = null;
        try
        {
            foreach (var package in _packages.FindPackagesForUserWithPackageTypes(string.Empty, PackageTypes.Framework))
            {
                var id = package.Id;
                if (!string.Equals(id.Name, identityName, StringComparison.OrdinalIgnoreCase)) continue;
                var arch = ArchName(id.Architecture);
                if (arch != architecture && arch != "neutral") continue;
                var v = new Version(id.Version.Major, id.Version.Minor, id.Version.Build, id.Version.Revision);
                if (best is null || v > best) best = v;
            }
        }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or InvalidCastException or TypeInitializationException)
        {
            // Unknown counts as missing: the framework is downloaded, and Windows skips it if it's there.
            Log.Warn($"Couldn't read installed frameworks: {ex.Message}");
        }
        return best;
    }

    public Version? GetPackageVersion(string packageFamilyName)
    {
        Version? best = null;
        try
        {
            foreach (var package in _packages.FindPackagesForUser(string.Empty, packageFamilyName))
            {
                var pv = package.Id.Version;
                var v = new Version(pv.Major, pv.Minor, pv.Build, pv.Revision);
                if (best is null || v > best) best = v;
            }
        }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or InvalidCastException or TypeInitializationException)
        {
            Log.Warn($"Couldn't read the installed version of {packageFamilyName}: {ex.Message}");
        }
        return best;
    }

    public bool IsInstalledAsBundle(string packageFamilyName)
    {
        try
        {
            return _packages.FindPackagesForUserWithPackageTypes(string.Empty, packageFamilyName, PackageTypes.Bundle).Any();
        }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or InvalidCastException or TypeInitializationException)
        {
            // Unknown: the whole bundle installs either way.
            Log.Warn($"Couldn't tell how {packageFamilyName} was installed: {ex.Message}");
            return true;
        }
    }

    public IReadOnlyList<string>? GetRunningPrograms()
    {
        try
        {
            return WindowsProcesses.RunningPrograms();
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or UnauthorizedAccessException)
        {
            Log.Warn($"Couldn't list the programs running: {ex.Message}");
            return null;
        }
    }

    public async Task InstallPackageAsync(string packagePath, IReadOnlyList<string> dependencyPaths, PackageInstallOptions options, InstallProgress progress, CancellationToken ct)
    {
        var package = new Uri(Path.GetFullPath(packagePath));
        var dependencies = dependencyPaths.Select(d => new Uri(Path.GetFullPath(d))).ToList();
        IAsyncOperationWithProgress<DeploymentResult, DeploymentProgress> operation;
        try
        {
            if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
            {
                operation = _packages.AddPackageByUriAsync(package, AddOptions(options, dependencies, deferIfInUse: false));
            }
            else
            {
                // Windows 10 1809–1909: the older call does the same job.
                var deployment = options.ForceAppShutdown
                    ? DeploymentOptions.ForceApplicationShutdown | DeploymentOptions.ForceTargetApplicationShutdown
                    : DeploymentOptions.None;
                if (options.AllowDowngrade) deployment |= DeploymentOptions.ForceUpdateFromAnyVersion;
                operation = _packages.AddPackageAsync(package, dependencies, deployment);
            }
        }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or InvalidCastException or TypeInitializationException)
        {
            // Windows refused before starting (a service turned off, a policy).
            throw InstallFailedException.FromDeployment(ex.HResult, ex.Message, ex);
        }
        var result = await RunDeploymentAsync(operation, progress, ct).ConfigureAwait(false);
        if (result.Error is { Code: InUse } && OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
        {
            // The app is open and wouldn't close (it may be the very window
            // DanStore was started from): put the new version in place to take
            // over when the app closes, as the Microsoft Store does.
            Log.Info($"{Path.GetFileName(packagePath)} is in use; installing it to finish when it closes.");
            var openFamily = PackageFamilyOf(packagePath);
            var before = openFamily is null ? null : GetPackageVersion(openFamily);
            try
            {
                operation = _packages.AddPackageByUriAsync(package, AddOptions(options, dependencies, deferIfInUse: true));
            }
            catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or InvalidCastException)
            {
                throw InstallFailedException.FromDeployment(ex.HResult, ex.Message, ex);
            }
            result = await RunDeploymentAsync(operation, progress, ct).ConfigureAwait(false);
            // Windows doesn't always say the switch is waiting (IsRegistered
            // can read true), so look: the version in use still the old one
            // means the new one takes over when the app closes.
            if (result.Error is null && (!result.Registered || openFamily is null || GetPackageVersion(openFamily) == before))
            {
                Log.Info($"{openFamily ?? Path.GetFileName(packagePath)}: the new version takes over when the app closes.");
                options.FinishesOnClose?.Invoke();
            }
        }
        if (result.Error is { Code: DeploymentErrors.NeedsAdministrator } && options.AllUsers && !IsElevated)
        {
            // A package with a Windows service only installs as administrator. With
            // "everyone on this PC" chosen, a helper copy of DanStore does that, and
            // makes it available to every account, after one administrator prompt.
            Log.Info($"{Path.GetFileName(packagePath)} has a Windows service; installing it as administrator.");
            await InstallAsAdministratorAsync(packagePath, dependencyPaths, ct).ConfigureAwait(false);
            return;
        }
        if (result.Error is { } error) throw error;

        if (options.AllUsers && PackageFamilyOf(packagePath) is { } family)
        {
            await ProvisionAsync(family, ct).ConfigureAwait(false);
        }
    }

    /// <summary>Installs a package as administrator, for every account, in a helper copy of DanStore (one prompt).</summary>
    private async Task InstallAsAdministratorAsync(string packagePath, IReadOnlyList<string> dependencyPaths, CancellationToken ct)
    {
        var exe = Environment.ProcessPath ?? throw new InstallFailedException("Couldn't find DanStore to ask for administrator rights.");
        var arguments = "--worker install " + string.Join(' ', new[] { packagePath }.Concat(dependencyPaths).Select(p => $"\"{Path.GetFullPath(p)}\""));
        // A declined prompt throws "…declined, so nothing was installed", which is so.
        var code = await RunInstallerAsync(exe, arguments, elevate: true, ct).ConfigureAwait(false);
        if (code == InstalledNotProvisioned) throw ForYouOnly(DanStore.Core.Jobs.OutcomeText.NotForOthers, null);
        if (code != 0) throw InstallFailedException.FromDeployment(code, null);
    }

    /// <summary>The install worker's "installed, but not made available to every account".</summary>
    private const int InstalledNotProvisioned = 0x44530001;

    private const int InUse = unchecked((int)0x80073D02);

    [SupportedOSPlatform("windows10.0.19041.0")]
    private static AddPackageOptions AddOptions(PackageInstallOptions options, List<Uri> dependencies, bool deferIfInUse)
    {
        var add = new AddPackageOptions
        {
            ForceAppShutdown = options.ForceAppShutdown && !deferIfInUse,
            ForceTargetAppShutdown = options.ForceAppShutdown && !deferIfInUse,
            ForceUpdateFromAnyVersion = options.AllowDowngrade,
            DeferRegistrationWhenPackagesAreInUse = deferIfInUse,
        };
        foreach (var dependency in dependencies) add.DependencyPackageUris.Add(dependency);
        return add;
    }

    /// <summary>The family name of the package just installed, read back from Windows.</summary>
    private string? PackageFamilyOf(string packagePath)
    {
        var name = Path.GetFileNameWithoutExtension(packagePath);
        return DanStore.Core.Store.PackageNames.FamilyNameOf(name);
    }

    /// <summary>
    /// Makes an app installed for this account available to every account.
    /// When that fails, the app is still installed for this account, and the
    /// exception says so (<see cref="InstallFailedException.InstalledForYou"/>).
    /// </summary>
    private async Task ProvisionAsync(string family, CancellationToken ct)
    {
        int code;
        if (IsElevated)
        {
            var op = _packages.ProvisionPackageForAllUsersAsync(family);
            var result = await RunDeploymentAsync(op, _ => { }, ct).ConfigureAwait(false);
            code = result.Error is { } error ? error.Code ?? 1 : 0;
        }
        else
        {
            // One admin prompt for just this step, in a helper copy of DanStore.
            var exe = Environment.ProcessPath ?? throw ForYouOnly(DanStore.Core.Jobs.OutcomeText.NotForOthers, null);
            try
            {
                code = await RunInstallerAsync(exe, $"--worker provision \"{family}\"", elevate: true, ct).ConfigureAwait(false);
            }
            catch (InstallFailedException ex) when (ex.Code == Declined)
            {
                throw ForYouOnly(DanStore.Core.Jobs.OutcomeText.NotForOthersDeclined, Declined);
            }
        }
        if (code != 0)
        {
            Log.Warn($"Making {family} available to every account failed: 0x{code:X8} ({DeploymentErrors.Describe(code).Message})");
            throw ForYouOnly(DanStore.Core.Jobs.OutcomeText.NotForOthers, code);
        }
    }

    private static InstallFailedException ForYouOnly(string message, int? code) => new(message, code) { InstalledForYou = true };

    /// <summary>ERROR_CANCELLED: the administrator prompt was declined.</summary>
    private const int Declined = 1223;

    /// <summary>Registered is false when Windows waits for the app to close before switching to the new version.</summary>
    internal readonly record struct DeploymentOutcome(InstallFailedException? Error, bool Registered = true);

    internal static async Task<DeploymentOutcome> RunDeploymentAsync(IAsyncOperationWithProgress<DeploymentResult, DeploymentProgress> operation, InstallProgress progress, CancellationToken ct)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        operation.Progress = (_, p) => progress(Math.Clamp(p.percentage / 100.0, 0, 1));
        operation.Completed = (_, _) => done.TrySetResult();
        await using (ct.Register(() =>
                     {
                         try { operation.Cancel(); }
                         catch (Exception ex) when (ex is COMException or InvalidOperationException) { }
                     }))
        {
            await done.Task.ConfigureAwait(false);
        }

        switch (operation.Status)
        {
            case AsyncStatus.Completed:
                var registered = true;
                try
                {
                    registered = operation.GetResults()?.IsRegistered ?? true;
                }
                catch (Exception ex) when (ex is COMException or InvalidOperationException) { }
                return new DeploymentOutcome(null, registered);
            case AsyncStatus.Canceled:
                throw new OperationCanceledException(ct);
        }

        var code = operation.ErrorCode?.HResult ?? 0;
        string? text = null;
        try
        {
            var result = operation.GetResults();
            text = result?.ErrorText;
            if (result?.ExtendedErrorCode is { } extended && extended.HResult != 0) code = extended.HResult;
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException) { }

        // Reinstalling the exact installed version isn't a failure.
        if (code == DeploymentErrors.AlreadyInstalled) return new DeploymentOutcome(null);
        if (code == 0) code = unchecked((int)0x80073CF9);
        Log.Warn($"Deployment failed: 0x{code:X8} {text}");
        return new DeploymentOutcome(InstallFailedException.FromDeployment(code, text));
    }

    public async Task<int> RunInstallerAsync(string fileName, string? arguments, bool elevate, CancellationToken ct)
    {
        var info = new ProcessStartInfo(fileName)
        {
            UseShellExecute = true,
            Arguments = arguments ?? "",
            WorkingDirectory = Path.GetDirectoryName(Path.GetFullPath(fileName)) is { Length: > 0 } dir && File.Exists(fileName) ? dir : Environment.CurrentDirectory,
        };
        if (elevate && !IsElevated) info.Verb = "runas";
        Process? process;
        try
        {
            process = Process.Start(info);
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            throw new InstallFailedException("The administrator prompt was declined, so nothing was installed.", 1223);
        }
        catch (Win32Exception ex)
        {
            // Windows' own words name paths and working folders: the log has them, the line says what happened.
            Log.Warn($"Couldn't start {fileName}: {ex.NativeErrorCode} {ex.Message}");
            throw new InstallFailedException(LocalFileProblem.InstallerWontStart(fileName, ex.NativeErrorCode), ex.NativeErrorCode, ex);
        }
        if (process is null) throw new InstallFailedException($"Windows didn't start {Path.GetFileName(fileName)}. Try again.");
        using (process)
        {
            // An installer is never killed halfway; cancelling stops waiting only.
            await process.WaitForExitAsync(ct).ConfigureAwait(false);
            return process.ExitCode;
        }
    }

    public async Task UninstallAsync(InstalledApp app, CancellationToken ct)
    {
        if (app.Kind == InstalledKind.Package)
        {
            IAsyncOperationWithProgress<DeploymentResult, DeploymentProgress> operation;
            try
            {
                operation = _packages.RemovePackageAsync(app.PackageFullName ?? throw new InstallFailedException("This app can't be removed."));
            }
            catch (Exception ex) when (ex is COMException or UnauthorizedAccessException)
            {
                throw InstallFailedException.FromDeployment(ex.HResult, ex.Message, ex);
            }
            var result = await RunDeploymentAsync(operation, _ => { }, ct).ConfigureAwait(false);
            if (result.Error is { } error) throw new InstallFailedException(error.Message.Replace("install", "uninstall", StringComparison.Ordinal), error.Code);
            return;
        }

        var (file, args) = WindowsPrograms.UninstallCommand(app) ?? throw new InstallFailedException(UninstallText.NoUninstaller(app.Name));
        int code;
        try
        {
            code = await RunInstallerAsync(file, args, app.UninstallNeedsAdmin, ct).ConfigureAwait(false);
        }
        catch (InstallFailedException ex)
        {
            // Its words are an installer's ("nothing was installed", "Select Retry"): an uninstall says its own.
            throw new InstallFailedException(UninstallText.WontStart(app.Name, ex.Code), ex.Code, ex);
        }
        if (UninstallText.FromExit(app.Name, code) is { } failure)
        {
            Log.Warn($"{app.Name}: its uninstaller ({Path.GetFileName(file)}) exited with code {code}");
            if (code != 1602 && !UninstallCheck.StillListed(app, WindowsPrograms.Read(_iconCache, [], ct)))
            {
                Log.Info($"{app.Name} isn't in Installed apps anymore, so it was uninstalled all the same");
                return;
            }
            throw new InstallFailedException(failure, code);
        }
    }

    public async Task LaunchAsync(InstalledApp app)
    {
        if (app.Kind == InstalledKind.Program)
        {
            var target = WindowsPrograms.LaunchTarget(app) ?? ShortcutOf(app)
                         ?? throw new InstallFailedException("Windows doesn't say how to open it. Look for it in the Start menu.");
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
            return;
        }
        var package = (app.PackageFullName is { } full ? _packages.FindPackageForUser(string.Empty, full) : null)
                      ?? _packages.FindPackagesForUser(string.Empty, app.Id).FirstOrDefault()
                      ?? throw new InstallFailedException("This app isn't installed anymore.");
        var entries = await package.GetAppListEntriesAsync();
        if (entries.Count == 0 && ShortcutOf(app) is { } shortcut)
        {
            Process.Start(new ProcessStartInfo(shortcut) { UseShellExecute = true });
            return;
        }
        if (entries.Count == 0) throw new InstallFailedException("This app has nothing to open; it runs in the background or inside other apps.");
        if (!await entries[0].LaunchAsync()) throw new InstallFailedException("Windows couldn't start the app.");
    }

    private static string? ShortcutOf(InstalledApp app) => app.Shortcut is { } path && File.Exists(path) ? path : null;

    public void OpenFolder(string path) => Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });

    public void OpenUri(string uri)
    {
        // DanStore can be the app Windows opens Store links with, so a link
        // meant for the Microsoft Store itself is handed to its package by
        // name: through the shell it would come straight back here.
        if (StoreLinks.IsStoreLink(uri))
        {
            _ = OpenInMicrosoftStoreAsync(uri);
            return;
        }
        Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true });
    }

    private const string MicrosoftStoreFamily = "Microsoft.WindowsStore_8wekyb3d8bbwe";

    private static async Task OpenInMicrosoftStoreAsync(string link)
    {
        var web = StoreLinks.WebPage(link);
        try
        {
            // Without the Microsoft Store, Windows opens the same listing on the web.
            var options = new Windows.System.LauncherOptions { TargetApplicationPackageFamilyName = MicrosoftStoreFamily, FallbackUri = new Uri(web) };
            if (await Windows.System.Launcher.LaunchUriAsync(new Uri(link), options)) return;
            Log.Warn($"The Microsoft Store didn't open {link}");
        }
        catch (Exception ex)
        {
            Log.Warn($"Couldn't open the Microsoft Store: {ex.Message}");
        }
        try
        {
            Process.Start(new ProcessStartInfo(web) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            Log.Warn($"Couldn't open {web}: {ex.Message}");
        }
    }

    public Task<IReadOnlyList<SystemCheckItem>> CheckAsync(CancellationToken ct) =>
        Task.Run(() => WindowsRepair.Check(IsElevated), ct);

    public async Task<RepairResult> RepairAsync(IReadOnlyCollection<WindowsFix> fixes, CancellationToken ct)
    {
        if (fixes.Count == 0) return RepairResult.Nothing;
        if (IsElevated) return await Task.Run(() => WindowsRepair.Apply(fixes), ct).ConfigureAwait(false);

        // One admin prompt for the whole repair, in a helper copy of DanStore
        // that writes what it did to a file for this one to read.
        var exe = Environment.ProcessPath ?? throw new InstallFailedException("Couldn't find DanStore to ask for administrator rights.");
        var report = Path.Combine(Path.GetTempPath(), $"DanStore-repair-{Guid.NewGuid():N}.txt");
        try
        {
            var list = string.Join(',', fixes.Distinct().Select(f => f.ToString()));
            int code;
            try
            {
                code = await RunInstallerAsync(exe, $"--worker repair {list} \"{report}\"", elevate: true, ct).ConfigureAwait(false);
            }
            catch (InstallFailedException ex) when (ex.Code == 1223)
            {
                return new RepairResult(false, false, "The administrator prompt was declined, so nothing was changed.");
            }
            var message = File.Exists(report) ? (await File.ReadAllTextAsync(report, ct).ConfigureAwait(false)).Trim() : "";
            return code switch
            {
                0 => new RepairResult(true, false, message.Length > 0 ? message : "Fixed."),
                3010 => new RepairResult(true, true, message.Length > 0 ? message : "Fixed. Restart your PC to finish."),
                _ => new RepairResult(false, false, message.Length > 0 ? message : $"The repair didn't finish (code {code})."),
            };
        }
        finally
        {
            try { File.Delete(report); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>
    /// The elevated helper, "DanStore.exe --worker provision &lt;family&gt;" or
    /// "--worker repair &lt;fix,fix&gt; &lt;report file&gt;". Returns a process exit code.
    /// </summary>
    public static int RunWorker(string[] args)
    {
        try
        {
            Log.Initialize(new AppPaths().LogFile);
            if (args.Length >= 3 && args[1] == "provision")
            {
                var op = new PackageManager().ProvisionPackageForAllUsersAsync(args[2]);
                var outcome = RunDeploymentAsync(op, _ => { }, CancellationToken.None).GetAwaiter().GetResult();
                return outcome.Error?.Code ?? 0;
            }
            if (args.Length >= 3 && args[1] == "install")
            {
                // A package with a Windows service, as administrator (see InstallAsAdministratorAsync).
                var manager = new PackageManager();
                var dependencies = args.Skip(3).Select(d => new Uri(Path.GetFullPath(d))).ToList();
                var added = RunDeploymentAsync(manager.AddPackageAsync(new Uri(Path.GetFullPath(args[2])), dependencies, DeploymentOptions.None), _ => { }, CancellationToken.None)
                    .GetAwaiter().GetResult();
                if (added.Error is { } error) return error.Code ?? 1;
                if (DanStore.Core.Store.PackageNames.FamilyNameOf(Path.GetFileNameWithoutExtension(args[2])) is not { } family) return InstalledNotProvisioned;
                var provisioned = RunDeploymentAsync(manager.ProvisionPackageForAllUsersAsync(family), _ => { }, CancellationToken.None).GetAwaiter().GetResult();
                if (provisioned.Error is { } notProvisioned) Log.Warn($"Making {family} available to every account failed: {notProvisioned.Message} (0x{notProvisioned.Code ?? 0:X8})");
                return provisioned.Error is null ? 0 : InstalledNotProvisioned;
            }
            if (args.Length >= 3 && args[1] == "repair")
            {
                var fixes = args[2].Split(',', StringSplitOptions.RemoveEmptyEntries)
                    .Select(f => Enum.TryParse<WindowsFix>(f, ignoreCase: true, out var fix) ? fix : (WindowsFix?)null)
                    .OfType<WindowsFix>()
                    .ToList();
                var result = WindowsRepair.Apply(fixes);
                if (args.Length >= 4)
                {
                    try { File.WriteAllText(args[3], result.Message); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn($"Couldn't write the repair report: {ex.Message}"); }
                }
                return !result.Succeeded ? 1 : result.NeedsRestart ? 3010 : 0;
            }
            return 87; // ERROR_INVALID_PARAMETER
        }
        catch (Exception ex)
        {
            Log.Error("Worker failed", ex);
            return ex.HResult != 0 ? ex.HResult : 1;
        }
    }
}
#endif
