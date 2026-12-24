#if WINDOWS
using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using DanStore.Core;
using DanStore.Core.Platform;
using DanStore.Core.Sources;
using Microsoft.Win32;

namespace DanStore.App.Platform;

/// <summary>
/// Classic programs, read the way Settings › Apps reads them: the Uninstall
/// keys of the machine (64- and 32-bit views) and of the user.
/// </summary>
[SupportedOSPlatform("windows")]
internal static partial class WindowsPrograms
{
    private const string UninstallKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";

    /// <param name="shortcuts">The Start menu's shortcuts, for programs that don't say how they're opened.</param>
    public static IReadOnlyList<InstalledApp> Read(string iconCache, IReadOnlyList<LaunchCandidate> shortcuts, CancellationToken ct)
    {
        var list = new Dictionary<string, InstalledApp>(StringComparer.OrdinalIgnoreCase);
        foreach (var (hive, view, machine) in new[]
                 {
                     (RegistryHive.LocalMachine, RegistryView.Registry64, true),
                     (RegistryHive.LocalMachine, RegistryView.Registry32, true),
                     (RegistryHive.CurrentUser, RegistryView.Registry64, false),
                     (RegistryHive.CurrentUser, RegistryView.Registry32, false),
                 })
        {
            try
            {
                using var root = RegistryKey.OpenBaseKey(hive, view);
                using var uninstall = root.OpenSubKey(UninstallKey);
                if (uninstall is null) continue;
                foreach (var name in uninstall.GetSubKeyNames())
                {
                    ct.ThrowIfCancellationRequested();
                    using var key = uninstall.OpenSubKey(name);
                    if (key is null || Describe(key, name, machine, view, iconCache, shortcuts) is not { } app) continue;
                    // The same program can appear in both views; keep one.
                    var dedupe = app.Name + "|" + app.Version;
                    list.TryAdd(dedupe, app);
                }
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
            {
                Log.Warn($"Couldn't read {hive} {view}: {ex.Message}");
            }
        }
        return list.Values.ToList();
    }

    private static InstalledApp? Describe(RegistryKey key, string keyName, bool machine, RegistryView view, string iconCache, IReadOnlyList<LaunchCandidate> shortcuts)
    {
        var name = Str(key, "DisplayName");
        var uninstall = Str(key, "UninstallString");
        if (name is null || uninstall is null) return null;
        if (key.GetValue("SystemComponent") is int sc && sc == 1) return null;
        if (Str(key, "ParentKeyName") is not null || Str(key, "ParentDisplayName") is not null) return null;
        if (Str(key, "ReleaseType") is "Update" or "Hotfix" or "Security Update") return null;

        DateTime? installed = null;
        if (Str(key, "InstallDate") is { Length: 8 } date && DateTime.TryParseExact(date, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var d))
            installed = d.ToUniversalTime();
        long? size = key.GetValue("EstimatedSize") is int kb && kb > 0 ? kb * 1024L : null;
        // Without a program file as its icon (Adobe Acrobat, Photoshop, Git), its Start menu shortcut opens it.
        var opens = LaunchTarget(Str(key, "DisplayIcon")) is not null;
        var shortcut = opens ? null : LaunchMatch.Named(shortcuts, name)?.Target;
        var isMsi = key.GetValue("WindowsInstaller") is int wi && wi == 1;

        return new InstalledApp
        {
            Id = $"{(machine ? "HKLM" : "HKCU")}{(view == RegistryView.Registry32 ? "32" : "")}\\{keyName}",
            Name = name,
            Publisher = Str(key, "Publisher"),
            Version = Str(key, "DisplayVersion"),
            Kind = InstalledKind.Program,
            InstallLocation = Str(key, "InstallLocation")?.Trim('"'),
            LogoPath = IconFor(Str(key, "DisplayIcon"), iconCache),
            InstalledUtc = installed,
            Size = size,
            ProductCode = keyName,
            CanUninstall = !(key.GetValue("NoRemove") is int nr && nr == 1),
            UninstallNeedsAdmin = machine,
            CanLaunch = opens || shortcut is not null,
            Shortcut = shortcut,
            Architecture = view == RegistryView.Registry32 ? "x86" : null,
            IsMsi = isMsi,
            UninstallCommand = uninstall,
            DisplayIcon = Str(key, "DisplayIcon"),
        };
    }

    private static string? Str(RegistryKey key, string name) =>
        key.GetValue(name) is string s && !string.IsNullOrWhiteSpace(s) ? s.Trim() : null;

    /// <summary>The program's own executable, when its icon points at one (not at its uninstaller).</summary>
    public static string? LaunchTarget(InstalledApp app) => LaunchTarget(app.DisplayIcon);

    private static string? LaunchTarget(string? displayIcon)
    {
        var path = IconPath(displayIcon, out _);
        if (path is null || !path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return null;
        var file = Path.GetFileName(path);
        if (file.Contains("unins", StringComparison.OrdinalIgnoreCase) || file.Contains("setup", StringComparison.OrdinalIgnoreCase)
            || file.Contains("install", StringComparison.OrdinalIgnoreCase) || file.Equals("msiexec.exe", StringComparison.OrdinalIgnoreCase))
            return null;
        return File.Exists(path) ? path : null;
    }

    /// <summary>"file.exe,0" or "\"C:\x\app.exe\",-101" → the path and icon index.</summary>
    private static string? IconPath(string? displayIcon, out int index)
    {
        index = 0;
        if (string.IsNullOrWhiteSpace(displayIcon)) return null;
        var value = displayIcon.Trim();
        var comma = value.LastIndexOf(',');
        if (comma > 0 && int.TryParse(value[(comma + 1)..].Trim(), out var i))
        {
            index = i;
            value = value[..comma];
        }
        value = Environment.ExpandEnvironmentVariables(value.Trim().Trim('"'));
        return value.Length > 3 && Path.IsPathFullyQualified(value) ? value : null;
    }

    /// <summary>(file, arguments) to run a program's uninstaller.</summary>
    public static (string File, string? Arguments)? UninstallCommand(InstalledApp app)
    {
        if (app.IsMsi && app.ProductCode is { } productCode && productCode.StartsWith('{'))
            return ("msiexec.exe", $"/x {productCode}");
        var command = app.UninstallCommand;
        if (string.IsNullOrWhiteSpace(command)) return null;
        command = Environment.ExpandEnvironmentVariables(command.Trim());
        if (command.StartsWith('"'))
        {
            var end = command.IndexOf('"', 1);
            if (end > 1) return (command[1..end], command[(end + 1)..].Trim() is { Length: > 0 } a ? a : null);
        }
        // Unquoted paths with spaces: take the longest prefix that is a file.
        var exe = command.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        if (exe > 0)
        {
            var file = command[..(exe + 4)];
            var rest = command[(exe + 4)..].Trim();
            return (file, rest.Length > 0 ? rest : null);
        }
        var space = command.IndexOf(' ');
        return space > 0 ? (command[..space], command[(space + 1)..]) : (command, null);
    }

    // ----- Icons: the program's own icon, extracted once to a PNG cache -----

    private static string? IconFor(string? displayIcon, string cache)
    {
        var path = IconPath(displayIcon, out var index);
        if (path is null || !File.Exists(path)) return null;
        try
        {
            var stamp = File.GetLastWriteTimeUtc(path).Ticks;
            var hash = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes($"{path}|{index}|{stamp}")))[..16];
            var png = Path.Combine(cache, hash + ".png");
            if (File.Exists(png)) return png;
            return IconExtractor.TryExtract(path, index, 64, png) ? png : null;
        }
        catch (Exception ex)
        {
            // An icon is decoration: whatever goes wrong, the program is still listed.
            Log.Warn($"Icon of {path}: {ex.Message}");
            return null;
        }
    }
}

/// <summary>Pulls a sized icon out of an .exe/.dll/.ico and saves it as PNG.</summary>
[SupportedOSPlatform("windows")]
internal static partial class IconExtractor
{
    public static bool TryExtract(string file, int index, int size, string pngPath)
    {
        var icons = new IntPtr[1];
        var ids = new uint[1];
        if (PrivateExtractIconsW(file, index, size, size, icons, ids, 1, 0) == 0 || icons[0] == IntPtr.Zero) return false;
        try
        {
            var pixels = IconPixels(icons[0], size);
            if (pixels is null) return false;
            Png.SaveBgra(pixels, size, size, pngPath);
            return true;
        }
        finally
        {
            DestroyIcon(icons[0]);
        }
    }

    private static byte[]? IconPixels(IntPtr icon, int size)
    {
        if (!GetIconInfo(icon, out var info)) return null;
        try
        {
            var bmi = new BITMAPINFOHEADER
            {
                biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                biWidth = size,
                biHeight = -size, // top-down
                biPlanes = 1,
                biBitCount = 32,
            };
            var pixels = new byte[size * size * 4];
            var dc = GetDC(IntPtr.Zero);
            try
            {
                if (GetDIBits(dc, info.hbmColor, 0, (uint)size, pixels, ref bmi, 0) == 0) return null;
                // Icons without an alpha channel: use the mask instead.
                var anyAlpha = false;
                for (var i = 3; i < pixels.Length; i += 4) if (pixels[i] != 0) { anyAlpha = true; break; }
                if (!anyAlpha)
                {
                    var mask = new byte[size * size * 4];
                    if (GetDIBits(dc, info.hbmMask, 0, (uint)size, mask, ref bmi, 0) != 0)
                        for (var i = 0; i < pixels.Length; i += 4) pixels[i + 3] = mask[i] == 0 ? (byte)255 : (byte)0;
                }
            }
            finally
            {
                ReleaseDC(IntPtr.Zero, dc);
            }
            return pixels;
        }
        finally
        {
            if (info.hbmColor != IntPtr.Zero) DeleteObject(info.hbmColor);
            if (info.hbmMask != IntPtr.Zero) DeleteObject(info.hbmMask);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ICONINFO
    {
        public int fIcon;
        public int xHotspot;
        public int yHotspot;
        public IntPtr hbmMask;
        public IntPtr hbmColor;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public uint biSize;
        public int biWidth;
        public int biHeight;
        public ushort biPlanes;
        public ushort biBitCount;
        public uint biCompression;
        public uint biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public uint biClrUsed;
        public uint biClrImportant;
    }

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint PrivateExtractIconsW(string file, int index, int cx, int cy, [Out] IntPtr[] icons, [Out] uint[] ids, uint count, uint flags);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyIcon(IntPtr icon);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetIconInfo(IntPtr icon, out ICONINFO info);

    [LibraryImport("user32.dll")]
    private static partial IntPtr GetDC(IntPtr hwnd);

    [LibraryImport("user32.dll")]
    private static partial int ReleaseDC(IntPtr hwnd, IntPtr dc);

    [LibraryImport("gdi32.dll")]
    private static partial int GetDIBits(IntPtr dc, IntPtr bitmap, uint start, uint lines, [Out] byte[] bits, ref BITMAPINFOHEADER info, uint usage);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeleteObject(IntPtr obj);
}
#endif
