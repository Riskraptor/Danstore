#if WINDOWS
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Runtime.Versioning;
using System.Security;
using DanStore.Core;
using DanStore.Core.Jobs;
using DanStore.Core.Platform;
using Microsoft.Win32;
using Windows.ApplicationModel;
using Windows.Networking.Connectivity;
using Windows.UI.Notifications;

namespace DanStore.App.Platform;

/// <summary>
/// The Windows desktop. Everything here is ahead-of-time safe: WinRT through
/// the C#/WinRT projection, plain functions through LibraryImport, and the
/// taskbar's COM interface through a generated (ComWrappers) interface.
/// </summary>
[SupportedOSPlatform("windows10.0.17763.0")]
public sealed partial class WindowsDesktop : IDesktop
{
    /// <summary>
    /// DanStore's identity for the taskbar and notifications. The Start menu
    /// shortcut carries the same ID (set by the installer), which is what
    /// lets an unpackaged app show Windows notifications.
    /// </summary>
    public const string AppUserModelId = "DanStore.DanStore";

    private readonly object _gate = new();
    private PackageCatalog? _catalog;
    private ToastNotifier? _notifier;
    private bool _notifyFailed;
    private ITaskbarList3? _taskbar;
    private bool _taskbarFailed;
    private bool _metered;
    private bool _online = true;
    private bool _started;

    public IStartAtSignIn SignIn { get; } = new RunKeyEntry();

    public IUpdateSchedule Schedule { get; } = new WindowsUpdateTask();

    public bool IsMetered
    {
        get { lock (_gate) return _metered; }
    }

    public bool IsOnline
    {
        get { lock (_gate) return _online; }
    }

    public bool BatterySaverOn
    {
        get
        {
            try
            {
                return Windows.System.Power.PowerManager.EnergySaverStatus == Windows.System.Power.EnergySaverStatus.On;
            }
            catch (Exception ex) when (Recoverable(ex))
            {
                return false;
            }
        }
    }

    public event Action? NetworkChanged;
    public event Action? PackagesChanged;

    /// <summary>Gives this process DanStore's identity; call before any window opens.</summary>
    public static void UseAppUserModelId()
    {
        try
        {
            var hr = SetCurrentProcessExplicitAppUserModelID(AppUserModelId);
            if (hr != 0) Log.Warn($"Couldn't set the app's identity for notifications (0x{hr:X8}).");
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            Log.Warn($"Couldn't set the app's identity for notifications: {ex.Message}");
        }
    }

    /// <summary>
    /// Starts following network and app changes; a second call does nothing.
    /// (Started next to Avalonia's windowing set-up on another thread, both
    /// slowed down: start-up calls it on the UI thread, after that set-up.)
    /// </summary>
    public void Start()
    {
        lock (_gate)
        {
            if (_started) return;
            _started = true;
            _metered = ReadMetered();
            _online = ReadOnline();
        }
        try
        {
            NetworkInformation.NetworkStatusChanged += OnNetworkStatusChanged;
        }
        catch (Exception ex) when (Recoverable(ex))
        {
            Log.Warn($"Couldn't follow network changes: {ex.Message}");
        }
        try
        {
            _catalog = PackageCatalog.OpenForCurrentUser();
            _catalog.PackageInstalling += (_, e) => { if (e.IsComplete) PackagesChanged?.Invoke(); };
            _catalog.PackageUpdating += (_, e) => { if (e.IsComplete) PackagesChanged?.Invoke(); };
            _catalog.PackageUninstalling += (_, e) => { if (e.IsComplete) PackagesChanged?.Invoke(); };
            _catalog.PackageStatusChanged += (_, _) => PackagesChanged?.Invoke();
            Log.Info("Following app installs and removals in Windows.");
        }
        catch (Exception ex) when (Recoverable(ex))
        {
            // The library still refreshes after DanStore's own installs and when the window comes back.
            Log.Warn($"Couldn't follow app installs and removals: {ex.Message}");
            _catalog = null;
        }
        Log.Info($"Connection: {(_online ? "online" : "no internet")}, {(_metered ? "metered" : "not metered")}.");
    }

    private void OnNetworkStatusChanged(object? sender)
    {
        var metered = ReadMetered();
        var online = ReadOnline();
        bool changed, onlineChanged;
        lock (_gate)
        {
            changed = metered != _metered;
            onlineChanged = online != _online;
            _metered = metered;
            _online = online;
        }
        if (changed) Log.Info($"Connection is now {(metered ? "metered" : "not metered")}.");
        if (onlineChanged) Log.Info(online ? "The internet is back." : "No internet: downloads wait for it.");
        NetworkChanged?.Invoke();
    }

    /// <summary>
    /// Whether Windows' own check reaches the internet. A captive portal
    /// (a hotel's sign-in page) counts as offline: nothing downloads until
    /// it's passed. When Windows can't say, the PC counts as online.
    /// </summary>
    private static bool ReadOnline()
    {
        try
        {
            return NetworkInformation.GetInternetConnectionProfile()?.GetNetworkConnectivityLevel() == NetworkConnectivityLevel.InternetAccess;
        }
        catch (Exception ex) when (Recoverable(ex))
        {
            Log.Warn($"Couldn't tell whether the PC is online: {ex.Message}");
            return true;
        }
    }

    /// <summary>Fixed and variable data plans, roaming and an exceeded data limit all count as metered.</summary>
    private static bool ReadMetered()
    {
        try
        {
            var profile = NetworkInformation.GetInternetConnectionProfile();
            if (profile is null) return false;
            var cost = profile.GetConnectionCost();
            return cost.NetworkCostType is NetworkCostType.Fixed or NetworkCostType.Variable || cost.Roaming || cost.OverDataLimit;
        }
        catch (Exception ex) when (Recoverable(ex))
        {
            Log.Warn($"Couldn't tell whether the connection is metered: {ex.Message}");
            return false;
        }
    }

    // ---- Staying awake ----

    private const uint EsContinuous = 0x80000000;
    private const uint EsSystemRequired = 0x00000001;

    public void KeepAwake(bool on)
    {
        // Applies to the calling thread until it says otherwise, so always the UI thread.
        if (SetThreadExecutionState(on ? EsContinuous | EsSystemRequired : EsContinuous) == 0)
            Log.Warn("Windows didn't accept the request to stay awake.");
        else
            Log.Info(on ? "Keeping the PC awake while apps download and install." : "The PC may sleep again.");
    }

    // ---- Notifications ----

    public bool Notify(string title, string? message, string link)
    {
        if (_notifyFailed) return false;
        try
        {
            _notifier ??= ToastNotificationManager.CreateToastNotifier(AppUserModelId);
            if (ReadSetting(_notifier) is { } setting and not NotificationSetting.Enabled)
            {
                Log.Info($"Windows notifications are turned off for DanStore ({setting}).");
                return false;
            }
            var xml = new Windows.Data.Xml.Dom.XmlDocument();
            xml.LoadXml(ToastXml(title, message, link));
            _notifier.Show(new ToastNotification(xml));
            return true;
        }
        catch (Exception ex) when (Recoverable(ex))
        {
            // Usually: no Start menu shortcut with DanStore's ID (a copy run
            // from a build folder). The in-app notes still show.
            _notifyFailed = true;
            Log.Warn(ex.HResult == unchecked((int)0x80070490)
                ? $"Couldn't show a Windows notification: Windows doesn't know DanStore's ID ({AppUserModelId}); the installer's Start menu shortcut registers it. Notes inside DanStore still show."
                : $"Couldn't show a Windows notification (0x{ex.HResult:X8}): {ex.Message}");
            return false;
        }
    }

    /// <summary>Whether the user turned DanStore's notifications off; null when Windows won't say (it can't for some unpackaged apps), in which case showing is tried anyway.</summary>
    private static NotificationSetting? ReadSetting(ToastNotifier notifier)
    {
        try
        {
            return notifier.Setting;
        }
        catch (Exception ex) when (Recoverable(ex))
        {
            return null;
        }
    }

    /// <summary>A notification that opens a danstore:// link when clicked, whether or not DanStore is still running.</summary>
    internal static string ToastXml(string title, string? message, string link) =>
        $"""<toast activationType="protocol" launch="{SecurityElement.Escape(link)}"><visual><binding template="ToastGeneric"><text>{SecurityElement.Escape(title)}</text>{(string.IsNullOrWhiteSpace(message) ? "" : $"<text>{SecurityElement.Escape(message)}</text>")}</binding></visual></toast>""";

    // ---- Microsoft Store links ----

    /// <summary>The installer's handler for ms-windows-store: links. Must match DanStore.iss.</summary>
    public const string StoreLinkProgId = "DanStore.StoreLink";

    /// <summary>The name the installer registers DanStore under for Default apps. Must match DanStore.iss.</summary>
    private const string RegisteredName = "DanStore";

    public bool OpensStoreLinks
    {
        get
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\Shell\Associations\UrlAssociations\ms-windows-store\UserChoice");
                return string.Equals(key?.GetValue("ProgId") as string, StoreLinkProgId, StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception ex) when (ex is SecurityException or IOException or UnauthorizedAccessException)
            {
                Log.Warn($"Couldn't read which app opens Microsoft Store links: {ex.Message}");
                return false;
            }
        }
    }

    public bool ChooseStoreLinkApp()
    {
        // DanStore's own page of defaults where Windows has one (Windows 11),
        // else the list of default apps.
        foreach (var page in new[] { $"ms-settings:defaultapps?registeredAppUser={RegisteredName}", "ms-settings:defaultapps" })
        {
            try
            {
                Process.Start(new ProcessStartInfo(page) { UseShellExecute = true });
                return true;
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                Log.Warn($"Couldn't open {page}: {ex.Message}");
            }
        }
        return false;
    }

    // ---- Taskbar progress ----

    private static readonly Guid TaskbarListClass = new("56FDF344-FD6D-11D0-958A-006097C9A090");
    private static readonly Guid TaskbarList3Interface = new("EA1AFB91-9E28-4B86-90E9-9E9F8A5EEFAF");

    public void SetTaskbarProgress(nint window, TaskbarState state, double value)
    {
        if (window == 0 || _taskbarFailed) return;
        try
        {
            _taskbar ??= CreateTaskbar();
            _taskbar.SetProgressState(window, state switch
            {
                TaskbarState.Indeterminate => 0x1,
                TaskbarState.Normal => 0x2,
                TaskbarState.Error => 0x4,
                TaskbarState.Paused => 0x8,
                _ => 0x0,
            });
            if (state is TaskbarState.Normal or TaskbarState.Error or TaskbarState.Paused)
                _taskbar.SetProgressValue(window, (ulong)Math.Round(Math.Clamp(value, 0, 1) * 1000), 1000);
        }
        catch (Exception ex) when (Recoverable(ex))
        {
            _taskbarFailed = true;
            Log.Warn($"Couldn't show progress on the taskbar (0x{ex.HResult:X8}): {ex.Message}");
        }
    }

    private static ITaskbarList3 CreateTaskbar()
    {
        var hr = CoCreateInstance(TaskbarListClass, 0, 1 /* CLSCTX_INPROC_SERVER */, TaskbarList3Interface, out var pointer);
        Marshal.ThrowExceptionForHR(hr);
        try
        {
            var taskbar = (ITaskbarList3)new StrategyBasedComWrappers().GetOrCreateObjectForComInstance(pointer, CreateObjectFlags.UniqueInstance);
            taskbar.HrInit();
            return taskbar;
        }
        finally
        {
            Marshal.Release(pointer);
        }
    }

    public void Dispose()
    {
        try
        {
            NetworkInformation.NetworkStatusChanged -= OnNetworkStatusChanged;
        }
        catch (Exception ex) when (Recoverable(ex)) { }
        _catalog = null;
    }

    /// <summary>
    /// Windows features here are extras: C#/WinRT turns their failures into
    /// many exception types (COMException, KeyNotFoundException,
    /// ArgumentException…), and none of them may take DanStore down.
    /// </summary>
    private static bool Recoverable(Exception ex) => ex is not (OutOfMemoryException or AccessViolationException);

    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SetCurrentProcessExplicitAppUserModelID(string appId);

    [LibraryImport("kernel32.dll")]
    private static partial uint SetThreadExecutionState(uint flags);

    [LibraryImport("ole32.dll")]
    private static partial int CoCreateInstance(in Guid classId, nint outer, uint context, in Guid interfaceId, out nint instance);
}

/// <summary>The taskbar button's progress bar (ITaskbarList, ITaskbarList2 and ITaskbarList3 in vtable order, as far as needed).</summary>
[GeneratedComInterface]
[Guid("EA1AFB91-9E28-4B86-90E9-9E9F8A5EEFAF")]
internal partial interface ITaskbarList3
{
    void HrInit();
    void AddTab(nint window);
    void DeleteTab(nint window);
    void ActivateTab(nint window);
    void SetActiveAlt(nint window);
    void MarkFullscreenWindow(nint window, int fullscreen);
    void SetProgressValue(nint window, ulong completed, ulong total);
    void SetProgressState(nint window, int flags);
}

/// <summary>HKCU\Software\Microsoft\Windows\CurrentVersion\Run\DanStore: per user, no admin needed.</summary>
[SupportedOSPlatform("windows")]
internal sealed class RunKeyEntry : IStartAtSignIn
{
    private const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Name = "DanStore";

    public string? Command
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(Key);
            return key?.GetValue(Name) as string;
        }
    }

    public void Add(string command)
    {
        using var key = Registry.CurrentUser.CreateSubKey(Key, writable: true);
        key.SetValue(Name, command, RegistryValueKind.String);
    }

    public void Remove()
    {
        using var key = Registry.CurrentUser.OpenSubKey(Key, writable: true);
        key?.DeleteValue(Name, throwOnMissingValue: false);
    }
}
#endif
