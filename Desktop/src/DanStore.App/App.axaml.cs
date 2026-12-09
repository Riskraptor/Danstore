using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using DanStore.App.Services;
using DanStore.App.ViewModels;
using DanStore.App.Views;
using DanStore.Core;
using DanStore.Core.Platform;
using DanStore.Core.Settings;

namespace DanStore.App;

public partial class App : Application
{
    internal static string[] StartupArgs { get; set; } = [];
    internal static SingleInstance? Instance { get; set; }

    /// <summary>Services made in Main before Avalonia starts (see Program).</summary>
    internal static Task<AppServices>? EarlyServices { get; set; }

    public override void Initialize()
    {
        StartupTimer.Mark("platform ready");
        AvaloniaXamlLoader.Load(this);
        StartupTimer.Mark("styles loaded");
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // Started at sign-in to finish unfinished downloads, or by the update
            // schedule (with --update-apps): no window, just the tray.
            var hidden = StartupArgs.Contains(SignInStart.BackgroundArgument, StringComparer.OrdinalIgnoreCase);
            // Ready long before now; a failure there surfaces here, as before.
            var services = EarlyServices?.GetAwaiter().GetResult() ?? new AppServices(new AppPaths());
            StartupTimer.Mark("services ready");
            ApplyTheme(services.Settings.Theme);
            // Windows' accent colour, and its colours while high contrast is on.
            SystemTheme.Follow(this);
            var main = new MainViewModel(services);
            StartupTimer.Mark("view models ready");
            CatchUnexpectedErrors(main);
            var window = new MainWindow { DataContext = main };
            StartupTimer.Mark("window made");
            var background = new BackgroundMode(main, window, () => desktop.Shutdown());
            window.BackgroundMode = background;
            StartupTimer.Mark("tray ready");
            // Before the queue comes back, so a metered connection holds its downloads from the start.
            services.Desktop.Start();
            background.ApplyNetwork();
            StartupTimer.Mark("windows events followed");
            // After the view models subscribe, so restored jobs count in badges and toasts.
            services.Installs.EnablePersistence(services.Paths.QueueFile);
            StartupTimer.Mark("queue restored");
            services.Images.Follow(window);
            Prefetch.Handler = id => services.Details.Prefetch(id);
            Motion.Attach(window);
            StartupTimer.Watch(window);
            desktop.Exit += (_, _) =>
            {
                background.Dispose();
                services.Dispose();
            };

            if (Instance is { } instance)
            {
                instance.Activated += args => Dispatcher.UIThread.Post(() => main.HandleActivation(args));
                instance.Listen();
            }
            var started = false;
            window.Opened += async (_, _) =>
            {
                if (started) return;
                started = true;
                // Only needed once a page has failed: after the first frame, not before it.
                Dispatcher.UIThread.Post(services.Connectivity.Start, DispatcherPriority.ApplicationIdle);
                await main.StartAsync(StartupArgs);
            };
            // Keeps the update schedule in step with Settings (and with where DanStore is now).
            _ = Task.Run(services.SyncUpdateSchedule);
            if (hidden && StartupArgs.Contains(UpdateSchedule.Argument, StringComparer.OrdinalIgnoreCase))
            {
                // Started by the update schedule: update quietly, then close.
                var run = new QuietUpdateRun(services, background.Quit);
                background.Summarized = run.Started;
                _ = background.HoldOpenWhile(run.RunAsync());
                background.StartHidden("to keep apps up to date");
            }
            else if (hidden)
            {
                background.StartHidden();
                _ = services.State.RefreshAsync();
            }
            else
            {
                // The queue is back: what no line refers to any more can go.
                _ = services.CleanUpLeftoversAsync();
                desktop.MainWindow = window;
            }
        }
        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>
    /// A bug in one corner of the app shouldn't close it: errors that escape
    /// on the UI thread are logged and shown as a note, and background task
    /// failures are logged instead of tearing the process down.
    /// </summary>
    private static void CatchUnexpectedErrors(MainViewModel main)
    {
        Dispatcher.UIThread.UnhandledException += (_, e) =>
        {
            Log.Error("Unexpected error", e.Exception);
            e.Handled = true;
            try
            {
                main.Toast(ToastKind.Error, "Something went wrong", $"{e.Exception.Message} DanStore kept running; details are in the log (Settings › This PC › Open log).");
            }
            catch (Exception toastError)
            {
                Log.Error("Couldn't show the error", toastError);
            }
        };
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Log.Error("A background task failed", e.Exception);
            e.SetObserved();
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            Log.Error("DanStore is closing after an unexpected error", e.ExceptionObject as Exception);
    }

    /// <summary>The theme chosen in Settings (Windows high contrast, when on, comes first: see SystemTheme).</summary>
    public static void ApplyTheme(ThemeChoice theme)
    {
        if (Current is { } app) SystemTheme.UseTheme(app, theme);
    }
}
