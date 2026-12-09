using Avalonia;
using DanStore.App.Services;

namespace DanStore.App;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
#if WINDOWS
        // Elevated helper runs (all-users provisioning) never show a window.
        if (args.Length > 0 && args[0] == "--worker") return Platform.WindowsPlatform.RunWorker(args);
#endif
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
        try
        {
            return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        catch (Exception ex)
        {
            // Last resort: say what happened instead of vanishing.
            Core.Log.Error("DanStore stopped", ex);
            ShowFatal($"DanStore had to close: {ex.Message}\n\nYour downloads are kept and carry on next time. Details are in {new Core.Settings.AppPaths().LogFile}");
            return 1;
        }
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
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
#if !WINDOWS
            .WithInterFont()
#endif
            .LogToTrace();
}
