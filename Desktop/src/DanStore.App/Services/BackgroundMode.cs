using System.Collections.Specialized;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;
using Avalonia.Threading;
using DanStore.App.ViewModels;
using DanStore.Core;
using DanStore.Core.Jobs;

namespace DanStore.App.Services;

/// <summary>
/// Keeps DanStore working when nobody is looking: the tray icon while the
/// window is hidden (closing by itself when the work is done), the PC kept
/// awake, taskbar progress, Windows notifications, downloads held on a
/// metered connection, and the library following what Windows installs and
/// removes. Lives on the UI thread.
/// </summary>
public sealed class BackgroundMode : IDisposable
{
    private readonly MainViewModel _main;
    private readonly Window _window;
    private readonly Action _quit;
    private readonly DispatcherTimer _tick;
    private readonly DispatcherTimer _packagesSettled;
    private TrayIcon? _tray;
    private bool _awake;
    private bool _unseenError;
    private bool _quitPending;
    private bool _quitting;
    private bool _finishingBeforeQuit;
    private DateTime _lastRefresh;
    private (TaskbarState, double) _taskbarShown = (TaskbarState.None, -1);

    /// <param name="quit">Ends the app (the desktop lifetime's Shutdown).</param>
    public BackgroundMode(MainViewModel main, Window window, Action quit)
    {
        _main = main;
        _window = window;
        _quit = quit;
        _tick = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
        _tick.Tick += (_, _) => Refresh();
        // Windows reports each package of an install separately; wait for the burst to end.
        _packagesSettled = new DispatcherTimer(DispatcherPriority.Background) { Interval = PackagesSettleDelay };
        _packagesSettled.Tick += (_, _) => RefreshLibrary();
        // Start-up reads the app list anyway.
        _lastRefresh = DateTime.UtcNow;

        var installs = Services.Installs;
        installs.Jobs.CollectionChanged += OnJobsChanged;
        foreach (var job in installs.Jobs) job.PropertyChanged += OnJobPropertyChanged;
        installs.JobFinished += OnJobFinished;
        main.PropertyChanged += OnMainPropertyChanged;
        Services.Desktop.NetworkChanged += OnNetworkChanged;
        Services.Desktop.PackagesChanged += OnPackagesChanged;
        window.Opened += (_, _) => Refresh();
        window.Activated += (_, _) => OnWindowActivated();
        ApplyNetwork();
    }

    /// <summary>How long to wait after Windows' last package change before reading the app list again.</summary>
    public static TimeSpan PackagesSettleDelay { get; set; } = TimeSpan.FromSeconds(1.5);

    /// <summary>How long to wait, once the work is done, before closing (so the last notification goes out).</summary>
    public static TimeSpan QuitDelay { get; set; } = TimeSpan.FromSeconds(2);

    private AppServices Services => _main.Services;

    /// <summary>The window is hidden and DanStore runs from the tray until the work is done.</summary>
    public bool InTray { get; private set; }

    public bool TrayVisible => _tray?.IsVisible == true;
    public string? TrayText => _tray?.ToolTipText;
    public bool HasUnseenError => _unseenError;

    // ---- Tray ----

    /// <summary>The window was closed with work in progress: hide it and keep going in the tray.</summary>
    public void HideToTray()
    {
        InTray = true;
        _window.Hide();
        // Notes inside the window wait until it's back.
        _main.SetWindowAway(true);
        ShowTray();
        Log.Info("Window closed with work in progress; carrying on in the tray.");
        if (!Services.Settings.ShownTrayNote)
        {
            Services.Settings.ShownTrayNote = true;
            Services.SaveSettings();
            Services.Desktop.Notify("DanStore is still finishing in the background",
                "It closes by itself when your downloads and installs finish. Select its icon in the corner of the taskbar to open it.",
                "danstore://downloads");
        }
        Refresh();
    }

    /// <summary>Started at sign-in or by the update schedule: no window, just the tray, and close when done.</summary>
    public void StartHidden(string why = "to finish unfinished downloads")
    {
        InTray = true;
        _main.SetWindowAway(true);
        ShowTray();
        Log.Info($"Started in the background {why}.");
        Refresh();
    }

    private int _holds;

    /// <summary>Keeps a hidden DanStore open until <paramref name="work"/> is done, even with nothing in the queue (an update check).</summary>
    public async Task HoldOpenWhile(Task work)
    {
        _holds++;
        try
        {
            await work;
        }
        catch (Exception ex)
        {
            Log.Error("Background work failed", ex);
        }
        finally
        {
            _holds--;
            Refresh();
        }
    }

    /// <summary>Jobs whose own notification gives way to a summary (those of an update run); null for none.</summary>
    public Func<InstallJob, bool>? Summarized { get; set; }

    /// <summary>Brings the window back (the tray's "Open DanStore", a link, a second launch).</summary>
    public void ShowWindow()
    {
        InTray = false;
        _quitPending = false;
        _finishingBeforeQuit = false;
        if (_tray is not null) _tray.IsVisible = false;
        if (Application.Current?.ApplicationLifetime is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime { MainWindow: null } desktop)
            desktop.MainWindow = _window;
        if (!_window.IsVisible) _window.Show();
        if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
        _window.Activate();
        _main.SetWindowAway(false);
        Refresh();
    }

    /// <summary>The tray's "Pause all and quit": downloads stop and carry on next start; an install already running finishes first.</summary>
    public void PauseAllAndQuit()
    {
        Services.Installs.PauseForQuit();
        _finishingBeforeQuit = Services.Installs.Jobs.Any(j => j.State == JobState.Installing);
        Log.Info(_finishingBeforeQuit ? "Pausing downloads; closing once the running install finishes." : "Pausing downloads and closing.");
        if (_finishingBeforeQuit) Refresh();
        else Quit();
    }

    /// <summary>Closes DanStore now (downloads pause and carry on next start).</summary>
    public void Quit()
    {
        if (_quitting) return;
        _quitting = true;
        _quit();
    }

    private void ShowTray()
    {
        if (_tray is null)
        {
            var open = new NativeMenuItem("Open DanStore");
            open.Click += (_, _) => ShowWindow();
            var pause = new NativeMenuItem("Pause all and quit");
            pause.Click += (_, _) => PauseAllAndQuit();
            var quit = new NativeMenuItem("Quit");
            quit.Click += (_, _) => Quit();
            _tray = new TrayIcon
            {
                ToolTipText = "DanStore",
                Menu = new NativeMenu { open, new NativeMenuItemSeparator(), pause, quit },
                IsVisible = false,
            };
            try
            {
                _tray.Icon = new WindowIcon(AssetLoader.Open(new Uri("avares://DanStore/Assets/danstore.ico")));
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or ArgumentException)
            {
                Log.Warn($"Couldn't load the tray icon: {ex.Message}");
            }
            _tray.Clicked += (_, _) => ShowWindow();
            if (Application.Current is { } app) TrayIcon.SetIcons(app, [_tray]);
        }
        _tray.IsVisible = true;
    }

    // ---- Keeping track of the work ----

    private void OnJobsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.NewItems is not null)
            foreach (InstallJob job in e.NewItems) job.PropertyChanged += OnJobPropertyChanged;
        if (e.OldItems is not null)
            foreach (InstallJob job in e.OldItems) job.PropertyChanged -= OnJobPropertyChanged;
        Refresh();
    }

    private void OnJobPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(InstallJob.State) or nameof(InstallJob.WaitingForUnmetered) or nameof(InstallJob.WaitingForInternet)) Refresh();
    }

    /// <summary>Brings the tray, the taskbar and staying awake up to date with the queue.</summary>
    public void Refresh()
    {
        if (_quitting) return;
        var work = BackgroundWork.Summarize(Services.Installs.Jobs);

        // Jobs waiting for the internet stay open for it, but don't keep the PC awake.
        var awake = work.KeepingAwake > 0;
        if (awake != _awake)
        {
            _awake = awake;
            Services.Desktop.KeepAwake(awake);
        }

        if (work.Working > 0) _tick.Start();
        else _tick.Stop();

        if (_window.IsVisible && _window.TryGetPlatformHandle()?.Handle is { } handle and not 0)
        {
            var taskbar = BackgroundWork.Taskbar(work, _unseenError);
            if (taskbar != _taskbarShown)
            {
                _taskbarShown = taskbar;
                Services.Desktop.SetTaskbarProgress(handle, taskbar.State, taskbar.Value);
            }
        }

        if (_tray is not null)
            _tray.ToolTipText = _finishingBeforeQuit && work.Installing > 0 ? "DanStore — finishing an install, then closing" : BackgroundWork.TrayText(work);

        // Hidden with nothing left to do: close, after a moment for the last notification.
        if (InTray && work.Working == 0 && _holds == 0 && !_quitPending)
        {
            _quitPending = true;
            DispatcherTimer.RunOnce(() =>
            {
                if (!_quitPending) return;
                _quitPending = false;
                if (InTray && _holds == 0 && BackgroundWork.Summarize(Services.Installs.Jobs).Working == 0)
                {
                    Log.Info("Nothing left to do in the background; closing.");
                    Quit();
                }
            }, QuitDelay);
        }
    }

    // ---- Notifications and errors ----

    private void OnJobFinished(InstallJob job)
    {
        var watching = _window.IsVisible && _window.IsActive;
        if (job.State == JobState.Failed && !(watching && _main.IsDownloads))
        {
            _unseenError = true;
            Refresh();
        }
        if (watching || Summarized?.Invoke(job) == true) return;
        // Nobody is looking at the window: say it in a Windows notification.
        if (Notification(job) is { } note && (note.IsError || Services.Settings.ShowNotifications))
            Services.Desktop.Notify(note.Title, note.Message, note.Link);
    }

    /// <summary>The Windows notification for a finished job, or null when there's nothing to say.</summary>
    public static (string Title, string? Message, string Link, bool IsError)? Notification(InstallJob job)
    {
        // A package from another source has no Store page to link to: its line in Downloads.
        var page = job.ProductId is { } id && job.Request.Package is null ? $"danstore://app/{Uri.EscapeDataString(id)}" : "danstore://downloads";
        return job.State switch
        {
            JobState.Completed when job.Kind == JobKind.Download => ($"{job.Title} downloaded", job.OutputFolder, "danstore://downloads", false),
            JobState.Completed when job.WasUpToDate => ($"{job.Title} is up to date", job.Version is { } v ? $"Version {v} is the newest for this PC" : null, page, false),
            JobState.Completed => ($"{job.Title} is {(job.Kind == JobKind.Update ? "updated" : "installed")}", FinishedMessage(job), page, false),
            JobState.Failed => ($"Couldn't {(job.Kind == JobKind.Update ? "update" : job.Kind == JobKind.Download ? "download" : "install")} {job.Title}", ErrorText.Brief(job.Error, job.Title), "danstore://downloads", true),
            _ => null,
        };
    }

    /// <summary>
    /// What a finished install's notification says under its title: the
    /// version, and what's left to do ("Version 6.2. Restart your PC to finish
    /// setting up Zoom.").
    /// </summary>
    public static string? FinishedMessage(InstallJob job) => (job.Version, job.FollowUp) switch
    {
        ({ } v, { } next) => $"Version {v}. {next}",
        ({ } v, null) => $"Version {v}",
        (null, { } next) => next,
        _ => null,
    };

    private void OnMainPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.CurrentPage) && _main.IsDownloads && _unseenError)
        {
            _unseenError = false;
            Refresh();
        }
    }

    // ---- Metered connections, and no internet ----

    private void OnNetworkChanged() => Dispatcher.UIThread.Post(ApplyNetwork);

    /// <summary>Tells the queue whether the connection is metered now, and whether there is one at all.</summary>
    public void ApplyNetwork()
    {
        Services.Installs.OnMeteredConnection = Services.Desktop.IsMetered;
        Services.Internet.IsOnline = Services.Desktop.IsOnline;
    }

    // ---- The library follows Windows ----

    private void OnPackagesChanged() => Dispatcher.UIThread.Post(() =>
    {
        _packagesSettled.Stop();
        _packagesSettled.Start();
    });

    private void RefreshLibrary()
    {
        _packagesSettled.Stop();
        _lastRefresh = DateTime.UtcNow;
        _ = Services.State.RefreshAsync();
    }

    /// <summary>Classic programs come and go without telling anyone: look again when the window comes back, at most every half minute.</summary>
    private void OnWindowActivated()
    {
        if (_unseenError && _main.IsDownloads)
        {
            _unseenError = false;
            Refresh();
        }
        if (DateTime.UtcNow - _lastRefresh < TimeSpan.FromSeconds(30)) return;
        RefreshLibrary();
    }

    public void Dispose()
    {
        _tick.Stop();
        _packagesSettled.Stop();
        if (_awake)
        {
            _awake = false;
            Services.Desktop.KeepAwake(false);
        }
        if (_tray is not null)
        {
            _tray.IsVisible = false;
            _tray.Dispose();
            _tray = null;
        }
    }
}
