using DanStore.Core.Platform;
using DanStore.Core.Settings;

namespace DanStore.App.Platform;

/// <summary>
/// The real operating system for this build, for the window and the command
/// line alike: Windows, Linux or macOS. The simulated one stands in where
/// none of them applies (previews, the interface tests, an old Windows).
/// </summary>
public static class PlatformFactory
{
    public static IPlatform CreatePlatform(AppPaths paths)
    {
#if WINDOWS
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 17763)) return new WindowsPlatform(Path.Combine(paths.Root, "Cache", "Icons"));
#elif LINUX
        if (OperatingSystem.IsLinux()) return new LinuxPlatform();
#elif MACOS
        if (OperatingSystem.IsMacOS()) return new MacPlatform();
#endif
        return new SimulatedPlatform();
    }

    public static IDesktop CreateDesktop()
    {
#if WINDOWS
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 17763)) return new WindowsDesktop();
#elif LINUX
        if (OperatingSystem.IsLinux()) return new LinuxDesktop();
#elif MACOS
        if (OperatingSystem.IsMacOS()) return new MacDesktop();
#endif
        return new SimulatedDesktop();
    }
}
