#if WINDOWS
using System.Globalization;
using System.Runtime.InteropServices;
using DanStore.Core;
using DanStore.Core.Packages;

namespace DanStore.App.Platform;

/// <summary>
/// What Windows looks at when it picks a bundle's parts: the processor, each
/// display's scale and the user's languages (Settings › Time &amp; language).
/// </summary>
internal static unsafe partial class WindowsDevice
{
    public static DeviceProfile Read(string architecture, Version osVersion) =>
        new(architecture, DisplayScales(), Languages(), osVersion);

    /// <summary>
    /// Each display's scale in percent (100, 125, 150…). Empty, meaning "all
    /// of them", when this process can't see per-display scales.
    /// </summary>
    internal static IReadOnlyList<int> DisplayScales()
    {
        var scales = new List<int>();
        try
        {
            // Only a per-monitor aware process gets each display's own DPI; others see 96 or the primary's.
            if (GetAwarenessFromDpiAwarenessContext(GetThreadDpiAwarenessContext()) != PerMonitorAware) return [];
            var handle = GCHandle.Alloc(scales);
            try
            {
                if (!EnumDisplayMonitors(0, 0, &OnMonitor, GCHandle.ToIntPtr(handle))) return [];
            }
            finally
            {
                handle.Free();
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            Log.Warn($"Couldn't read the display scales: {ex.Message}");
            return [];
        }
        return scales.Distinct().Order().ToList();
    }

    /// <summary>The user's preferred languages, most preferred first.</summary>
    internal static IReadOnlyList<string> Languages()
    {
        try
        {
            var languages = Windows.System.UserProfile.GlobalizationPreferences.Languages.Where(l => !string.IsNullOrWhiteSpace(l)).ToList();
            if (languages.Count > 0) return languages;
        }
        catch (Exception ex)
        {
            Log.Warn($"Couldn't read the Windows language list: {ex.Message}");
        }
        return [CultureInfo.CurrentUICulture.Name];
    }

    [UnmanagedCallersOnly]
    private static int OnMonitor(nint monitor, nint dc, nint rect, nint data)
    {
        if (GCHandle.FromIntPtr(data).Target is List<int> scales && GetDpiForMonitor(monitor, EffectiveDpi, out var dpi, out _) == 0 && dpi > 0)
            scales.Add((int)Math.Round(dpi * 100.0 / 96));
        return 1;
    }

    private const int PerMonitorAware = 2;
    private const int EffectiveDpi = 0;

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EnumDisplayMonitors(nint dc, nint clip, delegate* unmanaged<nint, nint, nint, nint, int> callback, nint data);

    [LibraryImport("user32.dll")]
    private static partial nint GetThreadDpiAwarenessContext();

    [LibraryImport("user32.dll")]
    private static partial int GetAwarenessFromDpiAwarenessContext(nint context);

    [LibraryImport("shcore.dll")]
    private static partial int GetDpiForMonitor(nint monitor, int type, out uint dpiX, out uint dpiY);
}
#endif
