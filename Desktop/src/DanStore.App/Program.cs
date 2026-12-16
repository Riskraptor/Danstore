using Avalonia;
using DanStore.App.Services;

namespace DanStore.App;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        StartupTimer.Start();
#if WINDOWS
        // Elevated helper runs (all-users provisioning) never show a window.
        if (args.Length > 0 && args[0] == "--worker") return Platform.WindowsPlatform.RunWorker(args);
        // The uninstaller removes the update schedule this way, before DanStore's files go
        // (nothing else is started, and no data folder is made).
        if (args.Length > 0 && args[0] == Core.Platform.UpdateSchedule.RemoveArgument)
        {
            Core.Platform.UpdateSchedule.Update(new Platform.WindowsUpdateTask(), wanted: false, exePath: "");
            return 0;
        }
#endif
        // Started by a Linux or macOS self-update: wait for the old version to close first.
        args = WaitForUpdatedCopy(args);
        // "DanStore install …" and friends run without a window.
        if (Cli.Handles(args)) return Cli.Run(args);
        // A second launch (a link, a package file, or just the shortcut)
        // hands its arguments to the running window instead of opening another.
        using var instance = SingleInstance.TryAcquire();
        if (instance is null)
        {
            // "--background" (the sign-in start) only finishes the download
            // queue; a DanStore already running is doing that.
            if (!args.Contains(Core.Platform.SignInStart.BackgroundArgument, StringComparer.OrdinalIgnoreCase)) SingleInstance.Forward(args);
            return 0;
        }
#if WINDOWS
        // The same identity as the Start menu shortcut, for notifications and taskbar grouping.
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 17763)) Platform.WindowsDesktop.UseAppUserModelId();
#endif
        App.StartupArgs = args;
        App.Instance = instance;
        StartupTimer.Mark("single instance");
        try
        {
            // Home's saved copy and fresh data are asked for now, while Avalonia
            // sets up windowing and the GPU (about half a second), not after.
            // The services are made on another thread, so that setup isn't held up.
            App.EarlyServices = Task.Run(() =>
            {
                var services = new AppServices(new Core.Settings.AppPaths());
                services.StartHomeFeed();
                StartupTimer.Mark("services ready");
                return services;
            });
            return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        catch (Exception ex)
        {
            // Last resort: say what happened instead of vanishing.
            Core.Log.Error("DanStore stopped", ex);
            ShowFatal($"DanStore had to close because something went wrong.\n\nYour downloads are kept and carry on next time. Details are in {new Core.Settings.AppPaths().LogFile}");
            return 1;
        }
    }

    /// <summary>
    /// After a self-update on Linux or macOS, the new DanStore starts while the
    /// old one is still closing. It waits (up to half a minute) for that one
    /// to be gone, so it opens its own window instead of handing over to it.
    /// </summary>
    private static string[] WaitForUpdatedCopy(string[] args)
    {
        var rest = Core.Platform.Relaunch.Take(args, out var processId);
        if (processId is not { } id) return rest;
        try
        {
            using var old = System.Diagnostics.Process.GetProcessById(id);
            old.WaitForExit(TimeSpan.FromSeconds(30));
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // Already gone.
        }
        return rest;
    }

    private static void ShowFatal(string message)
    {
#if WINDOWS
        try
        {
            MessageBoxW(0, message, "DanStore", 0x10 /* MB_ICONERROR */);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
        }
#else
        Console.Error.WriteLine(message);
#endif
    }

#if WINDOWS
    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int MessageBoxW(nint owner, string text, string caption, uint type);
#endif

    public static AppBuilder BuildAvaloniaApp() =>
        Timed(AppBuilder.Configure<App>()
            .UsePlatformDetect()
#if !WINDOWS
            .WithInterFont()
#endif
            .LogToTrace());

    /// <summary>Notes in the start-up timings how long Avalonia's windowing and drawing set-up take.</summary>
    private static AppBuilder Timed(AppBuilder builder)
    {
        if (builder.RenderingSubsystemInitializer is { } rendering && builder.RenderingSubsystemName is { } renderingName)
            builder.UseRenderingSubsystem(() => { rendering(); StartupTimer.Mark("rendering ready"); }, renderingName);
        if (builder.WindowingSubsystemInitializer is { } windowing && builder.WindowingSubsystemName is { } windowingName)
            builder.UseWindowingSubsystem(() => { windowing(); StartupTimer.Mark("windowing ready"); }, windowingName);
        return builder;
    }
}
