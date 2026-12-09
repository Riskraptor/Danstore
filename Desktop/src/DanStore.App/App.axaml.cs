using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using DanStore.App.Services;
using DanStore.App.ViewModels;
using DanStore.App.Views;
using DanStore.Core;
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
            // Ready long before now; a failure there surfaces here, as before.
            var services = EarlyServices?.GetAwaiter().GetResult() ?? new AppServices(new AppPaths());
            StartupTimer.Mark("services ready");
            ApplyTheme(services.Settings.Theme);
            var main = new MainViewModel(services);
            StartupTimer.Mark("view models ready");
            CatchUnexpectedErrors(main);
            // After the view models subscribe, so restored jobs count in badges and toasts.
            services.Installs.EnablePersistence(services.Paths.QueueFile);
            var window = new MainWindow { DataContext = main };
            services.Images.Follow(window);
            Prefetch.Handler = id => services.Details.Prefetch(id);
            Motion.Attach(window);
            services.Connectivity.Start();
            StartupTimer.Watch(window);
            desktop.MainWindow = window;
            desktop.Exit += (_, _) => services.Dispose();

            if (Instance is { } instance)
            {
                instance.Activated += args => Dispatcher.UIThread.Post(() => main.HandleActivation(args));
                instance.Listen();
            }
            window.Opened += async (_, _) => await main.StartAsync(StartupArgs);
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

    public static void ApplyTheme(ThemeChoice theme)
    {
        if (Current is { } app) app.RequestedThemeVariant = SettingsViewModel.VariantFor(theme);
    }
}
