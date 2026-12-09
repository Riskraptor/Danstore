using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace DanStore.Core.Platform;

/// <summary>
/// A driver installed for one of this PC's devices, named the way app
/// packages depend on it: the provider with spaces turned into underscores,
/// a hyphen, then the driver's original INF file name
/// ("Advanced_Micro_Devices,_Inc.-UWPPair.inf").
/// </summary>
public sealed record InstalledDriver(string ConstraintName, string Provider, string InfName, Version Version, DateTime? Date = null, string? Description = null)
{
    /// <summary>The name a package's DriverConstraint uses for a driver from this provider and INF.</summary>
    public static string ConstraintNameFor(string provider, string infName) => provider.Trim().Replace(' ', '_') + "-" + infName.Trim();
}

/// <summary>What DanStore knows about this PC when it decides whether a package can install here.</summary>
public sealed record PcProfile(string Architecture, Version OsVersion, string DeviceFamily, IReadOnlyList<InstalledDriver>? Drivers)
{
    public const string Desktop = "Windows.Desktop";

    public static PcProfile Of(IPlatform platform)
    {
        IReadOnlyList<InstalledDriver>? drivers;
        try
        {
            drivers = platform.GetInstalledDrivers();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Unknown, not "none": Windows still checks when it installs.
            Log.Warn($"Couldn't read the installed drivers: {ex.Message}");
            drivers = null;
        }
        return new PcProfile(platform.SystemArchitecture, platform.OsVersion, platform.DeviceFamily, drivers);
    }

    /// <summary>The newest installed driver with this constraint name, or null (also when drivers are unknown).</summary>
    public InstalledDriver? Driver(string constraintName)
    {
        if (Drivers is null) return null;
        InstalledDriver? best = null;
        foreach (var d in Drivers)
        {
            if (!string.Equals(d.ConstraintName, constraintName, StringComparison.OrdinalIgnoreCase)) continue;
            if (best is null || d.Version > best.Version) best = d;
        }
        return best;
    }

    /// <summary>
    /// A short text that changes when anything a held update depends on
    /// changes: the Windows build, and the named drivers (or, with no names,
    /// any installed driver).
    /// </summary>
    public string Fingerprint(IEnumerable<string> driverNames)
    {
        var text = new StringBuilder("os=").Append(OsVersion.ToString());
        if (Drivers is null) return text.Append(";drivers=unknown").ToString();
        var names = driverNames.Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList();
        if (names.Count == 0)
        {
            var all = string.Join("|", Drivers.Select(d => $"{d.ConstraintName}={d.Version}").Order(StringComparer.OrdinalIgnoreCase));
            var digest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(all)))[..16];
            return text.Append(";drivers=").Append(digest).ToString();
        }
        foreach (var name in names)
        {
            var d = Driver(name);
            text.Append(';').Append(name.ToLowerInvariant()).Append('=')
                .Append(d is null ? "none" : d.Version + (d.Date is { } date ? "@" + date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : ""));
        }
        return text.ToString();
    }
}
