using System.Runtime.InteropServices;
using Avalonia.Controls;
using DanStore.Core;

namespace DanStore.App.Services;

/// <summary>
/// Follows Windows' "Animation effects" switch (Settings › Accessibility ›
/// Visual effects). When it is off, the main window gets the
/// <c>reduce-motion</c> class: styles drop transitions, hover lifts, the
/// shimmer's movement and cross-fades, and Home stops rotating its banners.
/// </summary>
public static partial class Motion
{
    public const string ReduceMotionClass = "reduce-motion";

    private static Window? _window;

    /// <summary>True when Windows (or a test) asks for less motion.</summary>
    public static bool IsReduced { get; private set; }

    /// <summary>Raised on the UI thread when <see cref="IsReduced"/> changes.</summary>
    public static event Action? Changed;

    /// <summary>Sets the switch (for the system setting, or a test) and updates the window.</summary>
    public static void Set(bool reduced)
    {
        if (_window is { } window) window.Classes.Set(ReduceMotionClass, reduced);
        if (IsReduced == reduced) return;
        IsReduced = reduced;
        Log.Info(reduced ? "Animation effects are off: reducing motion." : "Animation effects are on.");
        Changed?.Invoke();
    }

    /// <summary>Applies the system setting to <paramref name="window"/> now and whenever it changes.</summary>
    public static void Attach(Window window)
    {
        _window = window;
        Refresh();
        // Re-read when the user comes back (they may have changed it in Settings meanwhile)…
        window.Activated += (_, _) => Refresh();
#if WINDOWS
        // …and straight away when Windows announces a settings change.
        Win32Properties.AddWndProcHookCallback(window, OnWndProc);
#endif
    }

    /// <summary>Reads the system setting again.</summary>
    public static void Refresh()
    {
        if (ReadSystemSetting() is { } animationsOn) Set(!animationsOn);
    }

    /// <summary>Whether Windows has "Animation effects" on, or null when it can't be told.</summary>
    public static bool? ReadSystemSetting()
    {
#if WINDOWS
        try
        {
            return SystemParametersInfoW(SPI_GETCLIENTAREAANIMATION, 0, out var on, 0) ? on : null;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
#else
        return null;
#endif
    }

#if WINDOWS
    private const uint SPI_GETCLIENTAREAANIMATION = 0x1042;
    private const uint SPI_SETCLIENTAREAANIMATION = 0x1043;
    private const uint WM_SETTINGCHANGE = 0x001A;

    private static nint OnWndProc(nint hWnd, uint msg, nint wParam, nint lParam, ref bool handled)
    {
        // wParam names the setting that changed (0 when unspecified).
        if (msg == WM_SETTINGCHANGE && (wParam == 0 || (uint)wParam == SPI_SETCLIENTAREAANIMATION)) Refresh();
        return 0;
    }

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SystemParametersInfoW(uint action, uint param, [MarshalAs(UnmanagedType.Bool)] out bool value, uint winIni);
#endif
}
