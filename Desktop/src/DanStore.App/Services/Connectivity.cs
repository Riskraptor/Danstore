using System.Net.NetworkInformation;
using Avalonia.Threading;
using DanStore.Core;

namespace DanStore.App.Services;

/// <summary>
/// Notices when the PC gets (back) on a network, so a page that couldn't
/// reach the Store tries again by itself. Changes come in bursts (an adapter
/// going up raises several), so it waits for things to settle first.
/// </summary>
public sealed class Connectivity : IDisposable
{
    private DispatcherTimer? _settle;
    private bool _started;

    /// <summary>Raised on the UI thread once a network is available again.</summary>
    public event Action? Restored;

    /// <summary>How long changes must stop before checking.</summary>
    public TimeSpan SettleTime { get; init; } = TimeSpan.FromSeconds(1.5);

    /// <summary>For every new copy: see <see cref="QuietRetries"/>. Tests set it once.</summary>
    public static IReadOnlyList<TimeSpan> DefaultQuietRetries { get; set; } = [TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(6)];

    /// <summary>
    /// How long a page waits before asking the Store again by itself when a
    /// request was dropped on the way while the PC is online: one wait per
    /// extra try. A blip like that is usually gone seconds later, so the
    /// page keeps its spinner instead of showing an error at once.
    /// </summary>
    public IReadOnlyList<TimeSpan> QuietRetries { get; set; } = DefaultQuietRetries;

    /// <summary>Starts listening; call on the UI thread.</summary>
    public void Start()
    {
        if (_started) return;
        _started = true;
        _settle = new DispatcherTimer(SettleTime, DispatcherPriority.Background, (_, _) => Check());
        NetworkChange.NetworkAvailabilityChanged += OnAvailabilityChanged;
        NetworkChange.NetworkAddressChanged += OnAddressChanged;
    }

    private void OnAvailabilityChanged(object? sender, NetworkAvailabilityEventArgs e) => Changed();

    private void OnAddressChanged(object? sender, EventArgs e) => Changed();

    private void Changed() => Dispatcher.UIThread.Post(() =>
    {
        if (_settle is null) return;
        _settle.Stop();
        _settle.Start();
    });

    private void Check()
    {
        _settle?.Stop();
        bool available;
        try
        {
            available = NetworkInterface.GetIsNetworkAvailable();
        }
        catch (NetworkInformationException)
        {
            available = true;
        }
        // Pages say in the log when they actually try again (changes are
        // common and usually need nothing).
        if (available) Restore();
    }

    /// <summary>Says the network is back (tests call it to pretend so).</summary>
    internal void Restore() => Restored?.Invoke();

    public void Dispose()
    {
        if (!_started) return;
        NetworkChange.NetworkAvailabilityChanged -= OnAvailabilityChanged;
        NetworkChange.NetworkAddressChanged -= OnAddressChanged;
        _settle?.Stop();
    }
}
