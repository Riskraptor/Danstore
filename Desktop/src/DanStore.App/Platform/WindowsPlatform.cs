#if WINDOWS
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;
using DanStore.Core;
using DanStore.Core.Platform;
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
public sealed class WindowsPlatform : IPlatform
{
    private readonly PackageManager _packages = new();
    private readonly string _iconCache;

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

    public Task<IReadOnlyList<InstalledApp>> GetInstalledAppsAsync(CancellationToken ct) => Task.Run<IReadOnlyList<InstalledApp>>(() =>
    {
        var list = new List<InstalledApp>();
        foreach (var package in _packages.FindPackagesForUserWithPackageTypes(string.Empty, PackageTypes.Main | PackageTypes.Framework))
        {
            ct.ThrowIfCancellationRequested();
            if (Describe(package) is { } app) list.Add(app);
        }
        list.AddRange(WindowsPrograms.Read(_iconCache, ct));
        return list;
    }, ct);

    private static InstalledApp? Describe(Package package)
    {
        try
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
                IsSystem = signature == PackageSignatureKind.System,
                CanLaunch = !package.IsFramework,
                CanUninstall = signature != PackageSignatureKind.System && !package.IsFramework,
            };
        }
        catch (COMException ex)
        {
            Log.Warn($"Skipped a package Windows couldn't describe: {ex.Message}");
            return null;
        }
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
        foreach (var package in _packages.FindPackagesForUserWithPackageTypes(string.Empty, PackageTypes.Framework))
        {
            var id = package.Id;
            if (!string.Equals(id.Name, identityName, StringComparison.OrdinalIgnoreCase)) continue;
            var arch = ArchName(id.Architecture);
            if (arch != architecture && arch != "neutral") continue;
            var v = new Version(id.Version.Major, id.Version.Minor, id.Version.Build, id.Version.Revision);
            if (best is null || v > best) best = v;
        }
        return best;
    }

    public Version? GetPackageVersion(string packageFamilyName)
    {
        Version? best = null;
        foreach (var package in _packages.FindPackagesForUser(string.Empty, packageFamilyName))
        {
            var pv = package.Id.Version;
            var v = new Version(pv.Major, pv.Minor, pv.Build, pv.Revision);
            if (best is null || v > best) best = v;
        }
        return best;
    }

    public async Task InstallPackageAsync(string packagePath, IReadOnlyList<string> dependencyPaths, PackageInstallOptions options, InstallProgress progress, CancellationToken ct)
    {
        var package = new Uri(Path.GetFullPath(packagePath));
        var dependencies = dependencyPaths.Select(d => new Uri(Path.GetFullPath(d))).ToList();
        IAsyncOperationWithProgress<DeploymentResult, DeploymentProgress> operation;
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
        {
            var addOptions = new AddPackageOptions
            {
                ForceAppShutdown = options.ForceAppShutdown,
                ForceTargetAppShutdown = options.ForceAppShutdown,
            };
            foreach (var dependency in dependencies) addOptions.DependencyPackageUris.Add(dependency);
            operation = _packages.AddPackageByUriAsync(package, addOptions);
        }
        else
        {
            // Windows 10 1809–1909: the older call does the same job.
            var deployment = options.ForceAppShutdown
                ? DeploymentOptions.ForceApplicationShutdown | DeploymentOptions.ForceTargetApplicationShutdown
                : DeploymentOptions.None;
            operation = _packages.AddPackageAsync(package, dependencies, deployment);
        }
        var result = await RunDeploymentAsync(operation, progress, ct).ConfigureAwait(false);
        if (result.Error is { } error) throw error;

        if (options.AllUsers && PackageFamilyOf(packagePath) is { } family)
        {
            await ProvisionAsync(family, ct).ConfigureAwait(false);
        }
    }

    /// <summary>The family name of the package just installed, read back from Windows.</summary>
    private string? PackageFamilyOf(string packagePath)
    {
        var name = Path.GetFileNameWithoutExtension(packagePath);
        return DanStore.Core.Store.PackageNames.FamilyNameOf(name);
    }

    private async Task ProvisionAsync(string family, CancellationToken ct)
    {
        if (IsElevated)
        {
            var op = _packages.ProvisionPackageForAllUsersAsync(family);
            var result = await RunDeploymentAsync(op, _ => { }, ct).ConfigureAwait(false);
            if (result.Error is { } error) throw error;
            return;
        }
        // One admin prompt for just this step, in a helper copy of DanStore.
        var exe = Environment.ProcessPath ?? throw new InstallFailedException("Couldn't find DanStore to ask for administrator rights.");
        var code = await RunInstallerAsync(exe, $"--worker provision \"{family}\"", elevate: true, ct).ConfigureAwait(false);
        if (code != 0)
            throw new InstallFailedException($"Installed for you, but making it available to every account failed (0x{code:X8}).", code);
    }

    internal readonly record struct DeploymentOutcome(InstallFailedException? Error);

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
                return new DeploymentOutcome(null);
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
        if (code == unchecked((int)0x80073CFB)) return new DeploymentOutcome(null);
        return new DeploymentOutcome(new InstallFailedException(DescribeDeploymentError(code, text), code));
    }

    internal static string DescribeDeploymentError(int hresult, string? text) => unchecked((uint)hresult) switch
    {
        0x80073D02 => "The app is in use. Close it and try again.",
        0x80073CF3 => "A component this app needs couldn't be installed.",
        0x80073D06 => "A newer version of this app is already installed.",
        0x80073CFF => "Windows blocked installing this package. Turn on \"Install apps from any source\" (Settings › System › For developers) or check your organisation's policy.",
        0x80073D0A or 0x80073D0B => "Windows can't install this app: an administrator restricted app installs on this PC.",
        0x800B0100 or 0x800B0109 or 0x800B010A => "The package's signature isn't trusted on this PC.",
        0x80070070 or 0x80073CF8 => "There isn't enough free disk space.",
        0x80073CF0 => "Windows couldn't open the package; the file may be damaged.",
        0x80073D05 => "Windows couldn't remove the old version's data. Restart your PC and try again.",
        0x80073D19 or 0x80073D1A => "Windows is busy with another install. Try again in a moment.",
        0x80073CFD => "This app doesn't support this version of Windows.",
        0x80073D10 => "This app doesn't support this PC's processor.",
        _ => string.IsNullOrWhiteSpace(text)
            ? $"Windows couldn't install the app (error 0x{hresult:X8})."
            : $"{FirstSentence(text)} (0x{hresult:X8})",
    };

    private static string FirstSentence(string text)
    {
        text = text.Replace("\r", " ").Replace("\n", " ").Trim();
        var cut = text.IndexOf(". ", StringComparison.Ordinal);
        return cut > 20 ? text[..(cut + 1)] : text;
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
            throw new InstallFailedException($"Couldn't start the installer: {ex.Message}", ex.NativeErrorCode, ex);
        }
        if (process is null) throw new InstallFailedException("Couldn't start the installer.");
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
            var operation = _packages.RemovePackageAsync(app.PackageFullName ?? throw new InstallFailedException("This app can't be removed."));
            var result = await RunDeploymentAsync(operation, _ => { }, ct).ConfigureAwait(false);
            if (result.Error is { } error) throw new InstallFailedException(error.Message.Replace("install", "uninstall", StringComparison.Ordinal), error.Code);
            return;
        }

        var (file, args) = WindowsPrograms.UninstallCommand(app) ?? throw new InstallFailedException("This program has no uninstaller.");
        var code = await RunInstallerAsync(file, args, app.UninstallNeedsAdmin, ct).ConfigureAwait(false);
        if (code is not (0 or 3010 or 1641))
            throw new InstallFailedException(code == 1602 ? "The uninstall was cancelled." : $"The uninstaller finished with error code {code}.", code);
    }

    public async Task LaunchAsync(InstalledApp app)
    {
        if (app.Kind == InstalledKind.Program)
        {
            if (WindowsPrograms.LaunchTarget(app) is { } exe) Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true });
            return;
        }
        var package = (app.PackageFullName is { } full ? _packages.FindPackageForUser(string.Empty, full) : null)
                      ?? _packages.FindPackagesForUser(string.Empty, app.Id).FirstOrDefault()
                      ?? throw new InstallFailedException("This app isn't installed anymore.");
        var entries = await package.GetAppListEntriesAsync();
        if (entries.Count == 0) throw new InstallFailedException("This app has nothing to open; it runs in the background or inside other apps.");
        if (!await entries[0].LaunchAsync()) throw new InstallFailedException("Windows couldn't start the app.");
    }

    public void OpenFolder(string path) => Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });

    public void OpenUri(string uri) => Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true });

    /// <summary>
    /// The elevated helper: "DanStore.exe --worker provision &lt;family&gt;".
    /// Returns a process exit code.
    /// </summary>
    public static int RunWorker(string[] args)
    {
        try
        {
            if (args.Length >= 3 && args[1] == "provision")
            {
                var op = new PackageManager().ProvisionPackageForAllUsersAsync(args[2]);
                var outcome = RunDeploymentAsync(op, _ => { }, CancellationToken.None).GetAwaiter().GetResult();
                return outcome.Error?.Code ?? 0;
            }
            return 87; // ERROR_INVALID_PARAMETER
        }
        catch (Exception ex)
        {
            return ex.HResult != 0 ? ex.HResult : 1;
        }
    }
}
#endif
