using System.Globalization;

namespace DanStore.Core.Store;

/// <summary>Helpers for MSIX package identities and the values Windows Update publishes about them.</summary>
public static class PackageNames
{
    /// <summary>
    /// Splits a package full name ("Name_Version_Arch_ResourceId_PublisherId").
    /// Names cannot contain '_', so a well-formed one has exactly five parts.
    /// </summary>
    public static bool TryParseFullName(string? fullName, out string name, out Version version, out string architecture, out string publisherId)
    {
        name = architecture = publisherId = "";
        version = new Version(0, 0);
        if (string.IsNullOrEmpty(fullName)) return false;
        var parts = fullName.Split('_');
        if (parts.Length != 5 || parts[0].Length == 0 || !Version.TryParse(parts[1], out var v)) return false;
        name = parts[0];
        version = v;
        architecture = parts[2].ToLowerInvariant();
        publisherId = parts[4];
        return true;
    }

    /// <summary>"Name_PublisherId" from a full name, or null.</summary>
    public static string? FamilyNameOf(string? fullName) =>
        TryParseFullName(fullName, out var name, out _, out _, out var publisher) ? $"{name}_{publisher}" : null;

    /// <summary>The identity name part of a family name ("Microsoft.WindowsTerminal").</summary>
    public static string? IdentityNameOf(string? familyName)
    {
        if (string.IsNullOrEmpty(familyName)) return null;
        var underscore = familyName.LastIndexOf('_');
        return underscore > 0 ? familyName[..underscore] : null;
    }

    /// <summary>
    /// The packed 64-bit version used by the catalogs (four 16-bit fields),
    /// e.g. 3940651686166528 → 14.0.0.0.
    /// </summary>
    public static Version? DecodeVersion(ulong packed) =>
        packed == 0
            ? null
            : new Version((int)((packed >> 48) & 0xFFFF), (int)((packed >> 32) & 0xFFFF), (int)((packed >> 16) & 0xFFFF), (int)(packed & 0xFFFF));

    /// <summary>A base64 digest as lower-case hex (what Get-FileHash prints); null when it isn't base64.</summary>
    public static string? DigestToHex(string? base64)
    {
        if (string.IsNullOrWhiteSpace(base64)) return null;
        try { return Convert.ToHexString(Convert.FromBase64String(base64.Trim())).ToLowerInvariant(); }
        catch (FormatException) { return null; }
    }

    /// <summary>When a signed Windows Update link expires (its P1 parameter, in Unix seconds).</summary>
    public static DateTime? LinkExpiryUtc(Uri? uri)
    {
        if (uri is null || string.IsNullOrEmpty(uri.Query)) return null;
        foreach (var pair in uri.Query.TrimStart('?').Split('&'))
        {
            if (!pair.StartsWith("P1=", StringComparison.Ordinal)) continue;
            if (long.TryParse(pair[3..], NumberStyles.None, CultureInfo.InvariantCulture, out var seconds)
                && seconds is > 1_000_000_000 and < 4_102_444_800)
                return DateTimeOffset.FromUnixTimeSeconds(seconds).UtcDateTime;
        }
        return null;
    }

    /// <summary>
    /// Architectures a Windows machine can run, best first. x64 Windows runs
    /// x86; Windows on Arm runs arm64, emulated x64 and x86, and arm32 on
    /// builds that still ship it.
    /// </summary>
    public static IReadOnlyList<string> RunnableArchitectures(string systemArchitecture) => systemArchitecture.ToLowerInvariant() switch
    {
        "arm64" => ["arm64", "x64", "x86", "arm"],
        "x86" => ["x86"],
        "arm" => ["arm"],
        _ => ["x64", "x86"],
    };

    public static string FormatSize(long bytes)
    {
        if (bytes <= 0) return "—";
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double value = bytes;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }
        return unit == 0 ? $"{bytes} B" : value.ToString(value >= 100 ? "0" : value >= 10 ? "0.0" : "0.00", CultureInfo.CurrentCulture) + " " + units[unit];
    }
}
