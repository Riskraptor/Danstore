#if WINDOWS
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security;
using DanStore.Core;
using DanStore.Core.Platform;
using Microsoft.Win32;

namespace DanStore.App.Platform;

/// <summary>
/// Finds and undoes what "debloat" scripts and tweaked Windows builds turn
/// off that Store installs depend on: the firewall service (Windows refuses
/// to deploy apps without it), the app deployment and licensing services,
/// install policies, and hosts-file blocks of Microsoft's Store servers
/// (found by NetworkCheck). Checking needs no rights; repairing runs as
/// administrator.
/// </summary>
[SupportedOSPlatform("windows")]
internal static partial class WindowsRepair
{
    private sealed record ServiceSpec(string Name, string Title, WindowsServices.StartType Wanted, bool MustRun, bool Required);

    private static readonly ServiceSpec[] FirewallServices =
    [
        new("BFE", "Base Filtering Engine", WindowsServices.StartType.Automatic, true, true),
        new("MpsSvc", "Windows Firewall", WindowsServices.StartType.Automatic, true, true),
    ];

    private static readonly ServiceSpec[] AppServices =
    [
        new("AppXSvc", "AppX Deployment Service", WindowsServices.StartType.Manual, false, true),
        new("StateRepository", "State Repository Service", WindowsServices.StartType.Automatic, true, true),
        new("ClipSVC", "Client License Service", WindowsServices.StartType.Manual, false, true),
        new("AppReadiness", "App Readiness", WindowsServices.StartType.Manual, false, false),
        new("LicenseManager", "Windows License Manager", WindowsServices.StartType.Manual, false, false),
    ];

    private static readonly ServiceSpec[] InstallerServices =
    [
        new("msiserver", "Windows Installer", WindowsServices.StartType.Manual, false, true),
    ];

    private const string AppxPolicyKey = @"SOFTWARE\Policies\Microsoft\Windows\Appx";
    private const string StorePolicyKey = @"SOFTWARE\Policies\Microsoft\WindowsStore";
    private const string AppModelUnlockKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\AppModelUnlock";

    public static IReadOnlyList<SystemCheckItem> Check(bool elevated)
    {
        var items = new List<SystemCheckItem>
        {
            CheckFirewall(),
            CheckServices("App install services", AppServices, WindowsFix.AppServices,
                "Windows can't install, register or license Store apps while these are off"),
            CheckPolicies(elevated),
            CheckServices("Windows Installer", InstallerServices, WindowsFix.InstallerService,
                "desktop apps that come as MSI files can't install", problemStatus: CheckStatus.Warning),
        };
        return items;
    }

    private static SystemCheckItem CheckFirewall()
    {
        var bfe = WindowsServices.Query("BFE");
        var firewall = WindowsServices.Query("MpsSvc");
        const string title = "Windows Firewall service";
        if (!firewall.Exists || !bfe.Exists)
            return new(title, CheckStatus.Problem, "Removed from this copy of Windows. Windows won't install Store apps without it, and DanStore can't bring it back.");
        if (firewall.Start == WindowsServices.StartType.Disabled || bfe.Start == WindowsServices.StartType.Disabled)
            return new(title, CheckStatus.Problem, "Turned off. Windows won't install Store apps while it's off (it doesn't have to block anything).", WindowsFix.Firewall);
        if (firewall.Known && !firewall.Running)
            return new(title, CheckStatus.Problem, "Not running. Windows won't install Store apps until it starts.", WindowsFix.Firewall);
        return new(title, CheckStatus.Ok, "Running");
    }

    private static SystemCheckItem CheckServices(string title, ServiceSpec[] specs, WindowsFix fix, string consequence, CheckStatus problemStatus = CheckStatus.Problem)
    {
        var missing = new List<string>();
        var off = new List<string>();
        var optionalOff = new List<string>();
        foreach (var spec in specs)
        {
            var state = WindowsServices.Query(spec.Name);
            if (!state.Exists)
            {
                if (spec.Required) missing.Add(spec.Title);
            }
            else if (state.Start == WindowsServices.StartType.Disabled)
            {
                (spec.Required ? off : optionalOff).Add(spec.Title);
            }
        }
        if (missing.Count > 0)
            return new(title, problemStatus, $"{string.Join(", ", missing)} {(missing.Count == 1 ? "has" : "have")} been removed from this copy of Windows, so {consequence}.");
        if (off.Count > 0)
            return new(title, problemStatus, $"{string.Join(", ", off)} {(off.Count == 1 ? "is" : "are")} turned off, so {consequence}.", fix);
        if (optionalOff.Count > 0)
            return new(title, CheckStatus.Warning, $"{string.Join(", ", optionalOff)} {(optionalOff.Count == 1 ? "is" : "are")} turned off; some apps may not open.", fix);
        return new(title, CheckStatus.Ok, "On");
    }

    private static SystemCheckItem CheckPolicies(bool elevated)
    {
        const string title = "App install policy";
        var problems = new List<string>();
        var warnings = new List<string>();
        if (ReadDword(AppxPolicyKey, "BlockNonAdminUserInstall") == 1)
            (elevated ? warnings : problems).Add("only administrators may install apps");
        if (ReadDword(StorePolicyKey, "DisableStoreApps") == 1)
            problems.Add("apps from the Store are blocked from opening");
        if (ReadDword(AppxPolicyKey, "AllowAllTrustedApps") == 0
            || (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041) && ReadDword(AppModelUnlockKey, "AllowAllTrustedApps") != 1))
            warnings.Add("installing app files from outside the Store is blocked (Store apps still install)");
        if (problems.Count > 0)
            return new(title, CheckStatus.Problem, Sentence(problems.Concat(warnings)), WindowsFix.AppInstallPolicy);
        if (warnings.Count > 0)
            return new(title, CheckStatus.Warning, Sentence(warnings), WindowsFix.AppInstallPolicy);
        return new(title, CheckStatus.Ok, "Nothing blocks installs");
    }

    /// <summary>Puts the given settings back. Must run as administrator.</summary>
    public static RepairResult Apply(IReadOnlyCollection<WindowsFix> fixes)
    {
        var done = new List<string>();
        var failed = new List<string>();
        var restart = false;
        foreach (var fix in fixes.Distinct())
        {
            try
            {
                var (ok, needsRestart, message) = fix switch
                {
                    WindowsFix.Firewall => EnableServices(FirewallServices),
                    WindowsFix.AppServices => EnableServices(AppServices),
                    WindowsFix.InstallerService => EnableServices(InstallerServices),
                    WindowsFix.AppInstallPolicy => AllowInstalls(),
                    WindowsFix.HostsFile => UnblockHosts(),
                    _ => (false, false, "Unknown fix"),
                };
                restart |= needsRestart;
                (ok ? done : failed).Add(message);
                Log.Info($"Repair {fix}: {(ok ? "done" : "failed")}{(needsRestart ? " (restart needed)" : "")}: {message}");
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or SecurityException or IOException or Win32Exception)
            {
                // Windows' own words ("Access is denied") go to the log below.
                failed.Add($"{DeploymentErrors.Describe(fix)}: Windows didn't allow the change.");
                Log.Error($"Repair {fix} failed", ex);
            }
        }
        var text = string.Join(" ", done.Concat(failed));
        if (restart) text += " Restart your PC to finish.";
        return new RepairResult(failed.Count == 0, restart, text.Trim());
    }

    private static (bool, bool, string) EnableServices(ServiceSpec[] specs)
    {
        var restart = false;
        var errors = new List<string>();
        foreach (var spec in specs)
        {
            var state = WindowsServices.Query(spec.Name);
            if (!state.Exists)
            {
                if (spec.Required) errors.Add($"{spec.Title} has been removed from this copy of Windows.");
                continue;
            }
            var (ok, needsRestart, error) = WindowsServices.Enable(spec.Name, spec.Wanted, spec.MustRun);
            restart |= needsRestart;
            if (!ok && spec.Required) errors.Add($"{spec.Title}: {error}");
            else if (!ok) Log.Warn($"{spec.Title}: {error}");
        }
        var names = string.Join(", ", specs.Where(s => s.Required).Select(s => s.Title));
        return errors.Count == 0
            ? (true, restart, restart ? $"Turned {names} back on." : $"{names}: on.")
            : (false, restart, string.Join(" ", errors));
    }

    private static (bool, bool, string) AllowInstalls()
    {
        // Undo only what blocks DanStore; other policies stay as they are.
        using (var appx = Registry.LocalMachine.OpenSubKey(AppxPolicyKey, writable: true))
        {
            if (appx?.GetValue("BlockNonAdminUserInstall") is int block && block != 0) appx.DeleteValue("BlockNonAdminUserInstall", false);
            if (appx?.GetValue("AllowAllTrustedApps") is int trusted && trusted == 0) appx.SetValue("AllowAllTrustedApps", 1, RegistryValueKind.DWord);
        }
        using (var store = Registry.LocalMachine.OpenSubKey(StorePolicyKey, writable: true))
        {
            if (store?.GetValue("DisableStoreApps") is int disable && disable != 0) store.DeleteValue("DisableStoreApps", false);
        }
        using (var unlock = Registry.LocalMachine.CreateSubKey(AppModelUnlockKey, writable: true))
        {
            unlock.SetValue("AllowAllTrustedApps", 1, RegistryValueKind.DWord);
        }
        return (true, false, "App installs are allowed again.");
    }

    private static (bool, bool, string) UnblockHosts()
    {
        var path = HostsFile.DefaultPath;
        if (!File.Exists(path)) return (true, false, "The hosts file is fine.");
        var content = File.ReadAllText(path);
        if (HostsFile.Unblock(content, HostsFile.StoreHosts) is not { } updated) return (true, false, "The hosts file is fine.");
        var attributes = File.GetAttributes(path);
        if (attributes.HasFlag(FileAttributes.ReadOnly)) File.SetAttributes(path, attributes & ~FileAttributes.ReadOnly);
        try
        {
            var backup = path + ".danstore-backup";
            if (!File.Exists(backup)) File.Copy(path, backup);
            var temp = path + ".danstore-tmp";
            File.WriteAllText(temp, updated);
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            if (attributes.HasFlag(FileAttributes.ReadOnly)) File.SetAttributes(path, attributes);
        }
        FlushDns();
        return (true, false, "Microsoft's Store servers are unblocked in the hosts file (a backup is next to it).");
    }

    private static void FlushDns()
    {
        try
        {
            DnsFlushResolverCache();
        }
        catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException)
        {
        }
    }

    [LibraryImport("dnsapi.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DnsFlushResolverCache();

    private static int? ReadDword(string key, string name)
    {
        try
        {
            using var k = Registry.LocalMachine.OpenSubKey(key);
            return k?.GetValue(name) is int v ? v : null;
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException)
        {
            return null;
        }
    }

    private static string Sentence(IEnumerable<string> parts)
    {
        var text = string.Join("; ", parts);
        return text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..] + ".";
    }
}

/// <summary>Windows services through the Service Control Manager, with the registry as a fallback.</summary>
[SupportedOSPlatform("windows")]
internal static partial class WindowsServices
{
    public enum StartType : uint { Boot = 0, System = 1, Automatic = 2, Manual = 3, Disabled = 4 }

    /// <summary>Known is false when the service exists but its state couldn't be read.</summary>
    public readonly record struct State(bool Exists, StartType Start, bool Running, bool Known);

    private const uint ScManagerConnect = 0x0001;
    private const uint ServiceQueryConfig = 0x0001;
    private const uint ServiceChangeConfig = 0x0002;
    private const uint ServiceQueryStatus = 0x0004;
    private const uint ServiceStart = 0x0010;
    private const uint ServiceNoChange = 0xFFFFFFFF;
    private const uint ServiceRunning = 4;
    private const uint ServiceStartPending = 2;
    private const int ErrorAccessDenied = 5;
    private const int ErrorInsufficientBuffer = 122;
    private const int ErrorServiceAlreadyRunning = 1056;
    private const int ErrorServiceDisabled = 1058;
    private const int ErrorServiceDoesNotExist = 1060;

    public static State Query(string name)
    {
        var scm = OpenSCManagerW(null, null, ScManagerConnect);
        if (scm == 0) return FromRegistry(name);
        try
        {
            var service = OpenServiceW(scm, name, ServiceQueryConfig | ServiceQueryStatus);
            if (service == 0)
            {
                return Marshal.GetLastPInvokeError() == ErrorServiceDoesNotExist ? new State(false, StartType.Disabled, false, true) : FromRegistry(name);
            }
            try
            {
                var start = ReadStartType(service) ?? RegistryStart(name) ?? StartType.Manual;
                var running = QueryServiceStatus(service, out var status) && status.CurrentState is ServiceRunning or ServiceStartPending;
                return new State(true, start, running, true);
            }
            finally
            {
                CloseServiceHandle(service);
            }
        }
        finally
        {
            CloseServiceHandle(scm);
        }
    }

    /// <summary>Sets the start type (unless it already allows starting) and, if asked, starts it.</summary>
    public static (bool Ok, bool NeedsRestart, string? Error) Enable(string name, StartType wanted, bool mustRun)
    {
        var scm = OpenSCManagerW(null, null, ScManagerConnect);
        if (scm == 0) return (false, false, Win32Message(Marshal.GetLastPInvokeError()));
        try
        {
            var canChange = true;
            var service = OpenServiceW(scm, name, ServiceQueryConfig | ServiceChangeConfig | ServiceQueryStatus | ServiceStart);
            if (service == 0 && Marshal.GetLastPInvokeError() == ErrorAccessDenied)
            {
                // Windows locks some services' settings even for administrators.
                canChange = false;
                service = OpenServiceW(scm, name, ServiceQueryConfig | ServiceQueryStatus | ServiceStart);
            }
            if (service == 0)
            {
                var error = Marshal.GetLastPInvokeError();
                if (error == ErrorAccessDenied && SetRegistryStart(name, wanted)) return (true, true, null);
                return (false, false, Win32Message(error));
            }
            try
            {
                var start = ReadStartType(service) ?? RegistryStart(name) ?? StartType.Manual;
                var restart = false;
                var raise = start == StartType.Disabled || (wanted == StartType.Automatic && start == StartType.Manual);
                if (raise)
                {
                    var changed = canChange && ChangeServiceConfigW(service, ServiceNoChange, (uint)wanted, ServiceNoChange, null, null, 0, null, null, null, null);
                    if (!changed)
                    {
                        // Locked: the registry still works, but Windows reads it at the next start.
                        if (!SetRegistryStart(name, wanted)) return (false, false, "Windows wouldn't let DanStore change this service.");
                        restart = start == StartType.Disabled;
                    }
                }
                if (!mustRun) return (true, restart, null);
                if (QueryServiceStatus(service, out var status) && status.CurrentState == ServiceRunning) return (true, restart, null);
                if (!StartServiceW(service, 0, 0))
                {
                    var error = Marshal.GetLastPInvokeError();
                    if (error == ErrorServiceAlreadyRunning) return (true, restart, null);
                    if (error == ErrorServiceDisabled && restart) return (true, true, null);
                    return (false, restart, "couldn't start: " + Win32Message(error));
                }
                for (var i = 0; i < 100; i++)
                {
                    if (QueryServiceStatus(service, out status) && status.CurrentState == ServiceRunning) return (true, restart, null);
                    Thread.Sleep(200);
                }
                return (false, restart, "started but didn't finish starting within 20 seconds");
            }
            finally
            {
                CloseServiceHandle(service);
            }
        }
        finally
        {
            CloseServiceHandle(scm);
        }
    }

    private static StartType? ReadStartType(nint service)
    {
        QueryServiceConfigW(service, 0, 0, out var needed);
        if (Marshal.GetLastPInvokeError() != ErrorInsufficientBuffer || needed == 0) return null;
        var buffer = Marshal.AllocHGlobal((int)needed);
        try
        {
            if (!QueryServiceConfigW(service, buffer, needed, out _)) return null;
            // QUERY_SERVICE_CONFIGW: dwServiceType, then dwStartType.
            return (StartType)(uint)Marshal.ReadInt32(buffer, 4);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private static State FromRegistry(string name)
    {
        var start = RegistryStart(name);
        return start is null ? new State(false, StartType.Disabled, false, false) : new State(true, start.Value, false, false);
    }

    private static StartType? RegistryStart(string name)
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\{name}");
            return key?.GetValue("Start") is int v ? (StartType)(uint)v : null;
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException)
        {
            return null;
        }
    }

    private static bool SetRegistryStart(string name, StartType start)
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\{name}", writable: true);
            if (key is null) return false;
            key.SetValue("Start", (int)start, RegistryValueKind.DWord);
            return true;
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException)
        {
            Log.Warn($"Couldn't set {name} to start {start}: {ex.Message}");
            return false;
        }
    }

    private static string Win32Message(int error) => $"{Marshal.GetPInvokeErrorMessage(error)} ({error})";

    [StructLayout(LayoutKind.Sequential)]
    private struct ServiceStatus
    {
        public uint ServiceType;
        public uint CurrentState;
        public uint ControlsAccepted;
        public uint Win32ExitCode;
        public uint ServiceSpecificExitCode;
        public uint CheckPoint;
        public uint WaitHint;
    }

    [LibraryImport("advapi32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint OpenSCManagerW(string? machineName, string? databaseName, uint access);

    [LibraryImport("advapi32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint OpenServiceW(nint scm, string serviceName, uint access);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseServiceHandle(nint handle);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool QueryServiceStatus(nint service, out ServiceStatus status);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool QueryServiceConfigW(nint service, nint buffer, uint size, out uint needed);

    [LibraryImport("advapi32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ChangeServiceConfigW(nint service, uint serviceType, uint startType, uint errorControl,
        string? binaryPath, string? loadOrderGroup, nint tagId, string? dependencies, string? startName, string? password, string? displayName);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool StartServiceW(nint service, uint argCount, nint args);
}
#endif
