using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DanStore.Core.Serialization;
using DanStore.Core.Store;

namespace DanStore.Core;

/// <summary>latest.json on the website: the newest DanStore for Windows.</summary>
public sealed class ReleaseManifest
{
    public string Version { get; set; } = "";
    public DateTime? Released { get; set; }
    public string? Notes { get; set; }
    public Dictionary<string, ReleaseFile> Setup { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, ReleaseFile> Portable { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class ReleaseFile
{
    public string Url { get; set; } = "";
    public string? Sha256 { get; set; }
    public long Size { get; set; }
}

public sealed record AvailableRelease(Version Version, string? Notes, ReleaseFile File);

public static class SelfUpdate
{
    public static async Task<AvailableRelease?> CheckAsync(StoreHttp http, string architecture, CancellationToken ct)
    {
        var stamp = "?v=" + AppInfo.VersionText;
        var manifest = await http.GetBytesAsync(AppInfo.UpdateManifestUrl + stamp, ct).ConfigureAwait(false);
        if (manifest is null) return null;
        // Only a release signed with DanStore's own key: whoever gets into the
        // website, its hosting or the network can't hand out a fake update.
        var signature = await http.GetStringAsync(AppInfo.UpdateManifestUrl + ".sig" + stamp, ct, "text/plain").ConfigureAwait(false);
        if (!IsSigned(manifest, signature, AppInfo.ReleaseKeys))
            throw new StoreServiceException("The update on the website isn't signed with DanStore's release key, so DanStore won't install it.");
        return Evaluate(Encoding.UTF8.GetString(manifest), AppInfo.Version, architecture);
    }

    /// <summary>
    /// Whether <paramref name="signature"/> (base64, DER as openssl makes it)
    /// is one of <paramref name="publicKeys"/>' ECDSA P-256 / SHA-256
    /// signature of exactly <paramref name="data"/>.
    /// </summary>
    public static bool IsSigned(byte[] data, string? signature, IEnumerable<string> publicKeys)
    {
        if (string.IsNullOrWhiteSpace(signature)) return false;
        byte[] der;
        try { der = Convert.FromBase64String(signature.Trim()); }
        catch (FormatException) { return false; }
        foreach (var key in publicKeys)
        {
            using var ecdsa = ECDsa.Create();
            try
            {
                ecdsa.ImportSubjectPublicKeyInfo(Convert.FromBase64String(key), out _);
                if (ecdsa.VerifyData(data, der, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence)) return true;
            }
            catch (Exception ex) when (ex is CryptographicException or FormatException)
            {
                Log.Warn($"Release key check: {ex.Message}");
            }
        }
        return false;
    }

    /// <summary>
    /// Whether a downloaded setup may run: a copy of DanStore that isn't
    /// code-signed takes any (the release key and SHA-256 already vouch for
    /// it); a signed copy only takes a setup signed by the same publisher.
    /// </summary>
    public static bool AcceptsPublisher(string? runningPublisher, string? setupPublisher) =>
        runningPublisher is null || string.Equals(runningPublisher, setupPublisher, StringComparison.OrdinalIgnoreCase);

    public static AvailableRelease? Evaluate(string? json, Version current, string architecture)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        ReleaseManifest? manifest;
        try { manifest = JsonSerializer.Deserialize(json, CoreJson.Default.ReleaseManifest); }
        catch (JsonException) { return null; }
        if (manifest is null || !System.Version.TryParse(manifest.Version, out var latest) || Normalize(latest) <= Normalize(current)) return null;
        if (!manifest.Setup.TryGetValue(architecture, out var file) && !manifest.Setup.TryGetValue("x64", out file)) return null;
        if (!Uri.TryCreate(file.Url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps) return null;
        return new AvailableRelease(latest, manifest.Notes, file);
    }

    private static Version Normalize(Version v) => new(v.Major, Math.Max(0, v.Minor), Math.Max(0, v.Build), Math.Max(0, v.Revision));
}
