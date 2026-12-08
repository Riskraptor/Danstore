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
            SingleInstance.Forward(args);
            return 0;
        }
        App.StartupArgs = args;
        App.Instance = instance;
        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
#if !WINDOWS
            .WithInterFont()
#endif
            .LogToTrace();
}
