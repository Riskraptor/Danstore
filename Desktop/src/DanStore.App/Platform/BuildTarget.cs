using DanStore.Core.Sources;

namespace DanStore.App.Platform;

/// <summary>
/// The OS this build of DanStore is the real app for, fixed when it is
/// compiled: the Windows build and the simulated one (previews and tests,
/// which behave as on Windows wherever they run) say Windows; the Linux and
/// macOS builds say theirs. What DanStore updates itself from follows it.
/// </summary>
public static class BuildTarget
{
#if LINUX
    public const OsKind Os = OsKind.Linux;
#elif MACOS
    public const OsKind Os = OsKind.MacOS;
#else
    public const OsKind Os = OsKind.Windows;
#endif

    /// <summary>The real Linux or macOS app (not the Windows one, nor the simulated one).</summary>
    public static bool IsLinuxOrMac => Os != OsKind.Windows;
}
