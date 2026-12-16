using System.ComponentModel;
using System.Diagnostics;
using System.Net.NetworkInformation;
using DanStore.Core;
using DanStore.Core.Jobs;
using DanStore.Core.Platform;

namespace DanStore.App.Platform;

/// <summary>
/// What the Linux and macOS desktops share: whether there's a network (and,
/// where the system says, whether it's metered), and keeping the computer
/// awake while apps download, through a helper that ends by itself when
/// DanStore does. There's no taskbar progress, and Microsoft Store links are
/// Windows' business.
/// </summary>
public abstract class UnixDesktop : IDesktop
{
    private readonly object _gate = new();
    private bool _online = true;
    private bool _metered;
    private bool _started;
    private Process? _awake;

    public abstract IStartAtSignIn SignIn { get; }

    public abstract IUpdateSchedule Schedule { get; }

    public bool IsMetered
    {
        get { lock (_gate) return _metered; }
    }

    public bool IsOnline
    {
        get { lock (_gate) return _online; }
    }

    /// <summary>Not read on Linux and macOS: updates while DanStore is closed never wait for it.</summary>
    public virtual bool BatterySaverOn => false;

    public event Action? NetworkChanged;

    /// <summary>Never raised: each source keeps its own list of what's installed.</summary>
    public event Action? PackagesChanged
    {
        add { }
        remove { }
    }

    public void Start()
    {
        lock (_gate)
        {
            if (_started) return;
            _started = true;
            _online = ReadOnline();
        }
        try
        {
            NetworkChange.NetworkAvailabilityChanged += OnNetworkAvailabilityChanged;
            NetworkChange.NetworkAddressChanged += OnNetworkAddressChanged;
        }
        catch (Exception ex) when (ex is NetworkInformationException or PlatformNotSupportedException)
        {
            Log.Warn($"Couldn't follow network changes: {ex.Message}");
        }
        // Asking the system takes a moment: not on the way to the first window.
        _ = Task.Run(RefreshNetwork);
    }

    private void OnNetworkAvailabilityChanged(object? sender, NetworkAvailabilityEventArgs e) => _ = Task.Run(RefreshNetwork);

    private void OnNetworkAddressChanged(object? sender, EventArgs e) => _ = Task.Run(RefreshNetwork);

    private void RefreshNetwork()
    {
        var online = ReadOnline();
        var metered = online && ReadMetered();
        bool changed;
        lock (_gate)
        {
            changed = online != _online || metered != _metered;
            _online = online;
            _metered = metered;
        }
        if (changed) NetworkChanged?.Invoke();
    }

    private static bool ReadOnline()
    {
        try
        {
            return NetworkInterface.GetIsNetworkAvailable();
        }
        catch (NetworkInformationException)
        {
            return true;
        }
    }

    /// <summary>Whether the system says the connection costs by the megabyte; false when it can't say.</summary>
    protected virtual bool ReadMetered() => false;

    public void KeepAwake(bool on)
    {
        lock (_gate)
        {
            if (on == (_awake is not null)) return;
            if (!on)
            {
                Stop(_awake!);
                _awake = null;
                return;
            }
            if (StayAwake(Environment.ProcessId) is { } command) _awake = UnixProcess.Start(command.Program, command.Arguments);
        }
    }

    /// <summary>A helper that keeps the computer from sleeping until it's stopped or process <paramref name="processId"/> ends; null when there's none.</summary>
    protected abstract (string Program, IReadOnlyList<string> Arguments)? StayAwake(int processId);

    public abstract bool Notify(string title, string? message, string link);

    /// <summary>Linux and macOS have no taskbar progress DanStore can show.</summary>
    public void SetTaskbarProgress(nint window, TaskbarState state, double value) { }

    /// <summary>Microsoft Store links are Windows' to hand out.</summary>
    public bool OpensStoreLinks => false;

    public bool ChooseStoreLinkApp() => false;

    public void Dispose()
    {
        try
        {
            NetworkChange.NetworkAvailabilityChanged -= OnNetworkAvailabilityChanged;
            NetworkChange.NetworkAddressChanged -= OnNetworkAddressChanged;
        }
        catch (Exception ex) when (ex is NetworkInformationException or PlatformNotSupportedException) { }
        KeepAwake(false);
        GC.SuppressFinalize(this);
    }

    private static void Stop(Process process)
    {
        try
        {
            if (!process.HasExited) process.Kill();
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception) { }
        process.Dispose();
    }
}
