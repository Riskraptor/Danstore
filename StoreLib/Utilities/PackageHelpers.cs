using System;
using System.Globalization;
using System.Web;

namespace StoreLib.Utilities
{
    /// <summary>
    /// Pure helpers for values found in Windows Update / Store package metadata.
    /// </summary>
    public static class PackageHelpers
    {
        /// <summary>
        /// Splits a package moniker ("Name_Version_Arch_ResourceId_PublisherId")
        /// into its parts. Package names cannot contain '_', so a well-formed
        /// moniker always has exactly five segments; anything else returns false.
        /// </summary>
        public static bool TryParseMoniker(string? moniker, out string name, out string version, out string architecture)
        {
            name = version = architecture = null;
            if (string.IsNullOrEmpty(moniker)) return false;
            var parts = moniker.Split('_');
            if (parts.Length != 5) return false;
            name = parts[0];
            version = parts[1];
            architecture = parts[2].ToLowerInvariant();
            return name.Length > 0;
        }

        /// <summary>
        /// The architecture segment of a moniker ("x64", "arm64", "neutral" ...).
        /// Falls back to a token search for monikers that don't have five parts,
        /// matching whole '_'-separated tokens so a name like "Box64" is never
        /// mistaken for x64.
        /// </summary>
        public static string ArchitectureFromMoniker(string? moniker)
        {
            if (TryParseMoniker(moniker, out _, out _, out var arch)) return arch;
            if (string.IsNullOrEmpty(moniker)) return "neutral";
            foreach (var token in moniker.ToLowerInvariant().Split('_'))
            {
                if (token is "x64" or "x86" or "arm64" or "arm" or "neutral") return token;
            }
            return "neutral";
        }

        /// <summary>
        /// When a signed Microsoft download link expires. The delivery URLs carry
        /// the expiry as Unix seconds in their P1 query parameter; links without
        /// it (or with a value that doesn't parse) return null.
        /// </summary>
        public static DateTime? LinkExpiryUtc(Uri? uri)
        {
            if (uri == null || string.IsNullOrEmpty(uri.Query)) return null;
            var p1 = HttpUtility.ParseQueryString(uri.Query)["P1"];
            if (!long.TryParse(p1, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds)) return null;
            // Anything outside 2001..2100 is not a real expiry timestamp.
            if (seconds < 1_000_000_000 || seconds > 4_102_444_800) return null;
            return DateTimeOffset.FromUnixTimeSeconds(seconds).UtcDateTime;
        }

        /// <summary>
        /// Decodes the packed 64-bit Windows version used in applicability blobs
        /// (four 16-bit fields: major.minor.build.revision), e.g.
        /// 2814751014977536 → "10.0.19041.0".
        /// </summary>
        public static string DecodeWindowsVersion(ulong packed)
        {
            if (packed == 0) return null;
            var major = (packed >> 48) & 0xFFFF;
            var minor = (packed >> 32) & 0xFFFF;
            var build = (packed >> 16) & 0xFFFF;
            var revision = packed & 0xFFFF;
            return $"{major}.{minor}.{build}.{revision}";
        }

        /// <summary>
        /// The base64 digest Windows Update publishes, as lower-case hex: the
        /// form Get-FileHash prints. Null when the value is not valid base64.
        /// </summary>
        public static string? DigestToHex(string? base64Digest)
        {
            if (string.IsNullOrWhiteSpace(base64Digest)) return null;
            try
            {
                return Convert.ToHexString(Convert.FromBase64String(base64Digest.Trim())).ToLowerInvariant();
            }
            catch (FormatException)
            {
                return null;
            }
        }
    }
}
