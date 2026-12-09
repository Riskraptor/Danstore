using DanStore.Core.Jobs;
using DanStore.Core.Platform;

namespace DanStore.App.Platform;

/// <summary>
/// What DanStore needs from the Windows desktop to keep working in the
/// background: the sign-in start, metered connections, staying awake,
/// notifications, taskbar progress and news of apps installed or removed
/// by anything else; and whether it opens Microsoft Store links.
/// </summary>
public interface IDesktop : IDisposable
{
    /// <summary>The Run entry that starts DanStore at sign-in.</summary>
    IStartAtSignIn SignIn { get; }

    /// <summary>The internet connection is metered (a phone hotspot, a data plan).</summary>
    bool IsMetered { get; }

    /// <summary>The connection changed (it may now be metered or not). Raised on any thread.</summary>
    event Action? NetworkChanged;

    /// <summary>Windows finished installing, updating or removing an app. Raised on any thread.</summary>
    event Action? PackagesChanged;

    /// <summary>Starts listening for network and app changes.</summary>
    void Start();

    /// <summary>Keeps the PC from going to sleep while on (call on the UI thread).</summary>
    void KeepAwake(bool on);

    /// <summary>A Windows notification; clicking it opens <paramref name="link"/> (a danstore:// link). False when it couldn't be shown.</summary>
    bool Notify(string title, string? message, string link);

    /// <summary>The window's taskbar button progress (call on the UI thread).</summary>
    void SetTaskbarProgress(nint window, TaskbarState state, double value);

    /// <summary>
    /// The user chose DanStore in Windows to open Microsoft Store links.
    /// Only ever read: the choice is theirs, and Windows guards it.
    /// </summary>
    bool OpensStoreLinks { get; }

    /// <summary>Opens Windows Settings where the app for Microsoft Store links is chosen. False when it couldn't.</summary>
    bool ChooseStoreLinkApp();
}

/// <summary>The pretend desktop for previews and tests: it remembers what it was asked to do.</summary>
public sealed class SimulatedDesktop : IDesktop
{
    private bool _metered;

    public MemorySignIn Entry { get; } = new();
    public IStartAtSignIn SignIn => Entry;

    public bool IsMetered
    {
        get => _metered;
        set
        {
            _metered = value;
            NetworkChanged?.Invoke();
        }
    }

    public event Action? NetworkChanged;
    public event Action? PackagesChanged;

    public bool Awake { get; private set; }
    public List<(string Title, string? Message, string Link)> Notifications { get; } = [];
    public (TaskbarState State, double Value) Taskbar { get; private set; }

    public void Start() { }
    public void KeepAwake(bool on) => Awake = on;

    public bool Notify(string title, string? message, string link)
    {
        Notifications.Add((title, message, link));
        return true;
    }

    public void SetTaskbarProgress(nint window, TaskbarState state, double value) => Taskbar = (state, value);

    /// <summary>As if Windows had installed or removed an app.</summary>
    public void RaisePackagesChanged() => PackagesChanged?.Invoke();

    public bool OpensStoreLinks { get; set; }

    /// <summary>Whether Windows Settings opens when asked, and how many times it was asked.</summary>
    public bool CanOpenSettings { get; set; } = true;
    public int SettingsOpened { get; private set; }

    public bool ChooseStoreLinkApp()
    {
        SettingsOpened++;
        return CanOpenSettings;
    }

    public void Dispose() { }

    public sealed class MemorySignIn : IStartAtSignIn
    {
        public string? Command { get; private set; }
        public void Add(string command) => Command = command;
        public void Remove() => Command = null;
    }
}
