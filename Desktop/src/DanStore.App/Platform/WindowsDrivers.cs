#if WINDOWS
using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using DanStore.Core;
using DanStore.Core.Platform;
using Microsoft.Win32;

namespace DanStore.App.Platform;

/// <summary>
/// The drivers installed for this PC's devices, read the way Device Manager
/// shows them and without administrator rights: each device's driver key
/// under Control\Class has its provider, version, date and INF. Windows
/// renames third-party INFs to oemNN.inf when it installs them, and app
/// packages name the original INF ("Advanced_Micro_Devices,_Inc.-UWPPair.inf"),
/// so the driver store is asked which INF each oemNN.inf came from.
/// </summary>
[SupportedOSPlatform("windows")]
internal static partial class WindowsDrivers
{
    private const string ClassKey = @"SYSTEM\CurrentControlSet\Control\Class";
    private static readonly TimeSpan Fresh = TimeSpan.FromMinutes(1);
    private static readonly object Gate = new();
    private static IReadOnlyList<InstalledDriver>? _cached;
    private static DateTime _readUtc;

    /// <summary>
    /// The installed drivers, read again at most once a minute (a driver
    /// update while DanStore is open shows up soon after).
    /// </summary>
    public static IReadOnlyList<InstalledDriver> Read()
    {
        lock (Gate)
        {
            if (_cached is not null && DateTime.UtcNow - _readUtc < Fresh) return _cached;
            var started = DateTime.UtcNow;
            _cached = ReadNow();
            _readUtc = DateTime.UtcNow;
            Log.Info($"Read {_cached.Count} installed drivers in {(_readUtc - started).TotalMilliseconds:0} ms");
            return _cached;
        }
    }

    private static List<InstalledDriver> ReadNow()
    {
        var list = new List<InstalledDriver>();
        var originals = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        using var classes = Registry.LocalMachine.OpenSubKey(ClassKey)
                            ?? throw new InvalidOperationException("Windows' device class list isn't readable.");
        foreach (var classId in classes.GetSubKeyNames())
        {
            RegistryKey? deviceClass;
            try { deviceClass = classes.OpenSubKey(classId); }
            catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException) { continue; }
            if (deviceClass is null) continue;
            using (deviceClass)
            {
                foreach (var instance in deviceClass.GetSubKeyNames())
                {
                    // Driver keys are "0000", "0001"...; "Properties" isn't one (and isn't readable).
                    if (instance.Length != 4 || !instance.All(char.IsAsciiDigit)) continue;
                    try
                    {
                        using var key = deviceClass.OpenSubKey(instance);
                        if (key is null) continue;
                        if (Describe(key, originals) is { } driver) list.Add(driver);
                    }
                    catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
                    {
                        // One unreadable device doesn't hide the rest.
                    }
                }
            }
        }
        return list;
    }

    private static InstalledDriver? Describe(RegistryKey key, Dictionary<string, string?> originals)
    {
        if (key.GetValue("InfPath") is not string infPath || string.IsNullOrWhiteSpace(infPath)) return null;
        if (key.GetValue("ProviderName") is not string provider || string.IsNullOrWhiteSpace(provider)) return null;
        if (key.GetValue("DriverVersion") is not string versionText || !Version.TryParse(versionText.Trim(), out var version)) return null;

        if (!originals.TryGetValue(infPath, out var inf))
        {
            inf = OriginalInfName(infPath);
            originals[infPath] = inf;
        }
        if (inf is null) return null;

        DateTime? date = null;
        if (key.GetValue("DriverDate") is string dateText
            && DateTime.TryParseExact(dateText.Trim(), ["M-d-yyyy", "MM-dd-yyyy"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
        {
            date = parsed;
        }
        else if (key.GetValue("DriverDateData") is byte[] { Length: 8 } fileTime)
        {
            try { date = DateTime.FromFileTimeUtc(BitConverter.ToInt64(fileTime)).Date; }
            catch (ArgumentOutOfRangeException) { }
        }

        return new InstalledDriver(InstalledDriver.ConstraintNameFor(provider, inf), provider.Trim(), inf, version, date, key.GetValue("DriverDesc") as string);
    }

    /// <summary>"oem97.inf" → "uwppair.inf"; an INF that shipped with Windows keeps its name.</summary>
    private static string? OriginalInfName(string infPath)
    {
        var name = Path.GetFileName(infPath.Trim());
        if (!name.StartsWith("oem", StringComparison.OrdinalIgnoreCase)) return name;
        var buffer = new char[260];
        for (var attempt = 0; attempt < 2; attempt++)
        {
            if (SetupGetInfDriverStoreLocationW(name, IntPtr.Zero, null, buffer, (uint)buffer.Length, out var required))
            {
                var path = new string(buffer, 0, Math.Max(0, Math.Min(buffer.Length, (int)required) - 1)).TrimEnd('\0');
                return Path.GetFileName(path) is { Length: > 0 } original ? original : null;
            }
            var error = Marshal.GetLastPInvokeError();
            if (error == 122 /* ERROR_INSUFFICIENT_BUFFER */ && required > buffer.Length)
            {
                buffer = new char[required];
                continue;
            }
            Log.Warn($"Couldn't find where {name} came from: {new Win32Exception(error).Message}");
            return null;
        }
        return null;
    }

    [LibraryImport("setupapi.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetupGetInfDriverStoreLocationW(string fileName, IntPtr alternatePlatformInfo, string? localeName, [Out] char[] returnBuffer, uint returnBufferSize, out uint requiredSize);
}
#endif
