using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DanStore.Core.Serialization;
using DanStore.Core.Sources;
using DanStore.Core.Store;

namespace DanStore.Core;

/// <summary>
/// latest.json on the website: the newest DanStore for one OS. Each OS has its
/// own (downloads/windows, downloads/linux, downloads/macos), signed the same
/// way, and lists only its own files, by processor ("x64", "arm64").
/// </summary>
public sealed class ReleaseManifest
{
    public string Version { get; set; } = "";
    public DateTime? Released { get; set; }
    public string? Notes { get; set; }

    /// <summary>Windows: the setup programs.</summary>
    public Dictionary<string, ReleaseFile> Setup { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Windows: the portable zips.</summary>
    public Dictionary<string, ReleaseFile> Portable { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Linux: the AppImage, which updates itself in place.</summary>
    public Dictionary<string, ReleaseFile> AppImage { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Linux: the .deb, which updates through apt.</summary>
    public Dictionary<string, ReleaseFile> Deb { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Linux: the .tar.gz, updated by hand.</summary>
    public Dictionary<string, ReleaseFile> Tarball { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>macOS: the disk image people download.</summary>
    public Dictionary<string, ReleaseFile> Dmg { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>macOS: the zipped app, which an installed DanStore updates itself from.</summary>
    public Dictionary<string, ReleaseFile> Zip { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class ReleaseFile
{
    public string Url { get; set; } = "";
    public string? Sha256 { get; set; }
    public long Size { get; set; }
}

public sealed record AvailableRelease(Version Version, string? Notes, ReleaseFile File);

/// <summary>
/// How this copy of DanStore was installed, which is also the file it updates
/// itself from: on Windows the setup; on Linux the AppImage, the .deb or the
/// .tar.gz (which is updated by hand); on macOS the zipped app.
/// </summary>
public enum UpdatePackage { WindowsSetup, AppImage, Deb, Tarball, MacApp }

public static class SelfUpdate
{
    /// <summary>The Windows check, as before Linux and macOS builds existed.</summary>
    public static Task<AvailableRelease?> CheckAsync(StoreHttp http, string architecture, CancellationToken ct) =>
        CheckAsync(http, UpdatePackage.WindowsSetup, architecture, ct);

    /// <summary>
    /// The newest release for this copy, from its own OS's latest.json, or
    /// null when it's up to date. Throws when the list isn't signed with the
    /// release key: DanStore never takes an unsigned release, on any OS.
    /// </summary>
    public static async Task<AvailableRelease?> CheckAsync(StoreHttp http, UpdatePackage package, string architecture, CancellationToken ct)
    {
        var url = ManifestUrl(package);
        var stamp = "?v=" + AppInfo.VersionText;
        var manifest = await http.GetBytesAsync(url + stamp, ct).ConfigureAwait(false);
        if (manifest is null) return null;
        // Only a release signed with DanStore's own key: whoever gets into the
        // website, its hosting or the network can't hand out a fake update.
        var signature = await http.GetStringAsync(url + ".sig" + stamp, ct, "text/plain").ConfigureAwait(false);
        if (!IsSigned(manifest, signature, AppInfo.ReleaseKeys))
            throw new StoreServiceException("DanStore didn't install this update. It isn't signed with DanStore's release key.");
        return Evaluate(Encoding.UTF8.GetString(manifest), AppInfo.Version, architecture, package);
    }

    /// <summary>The OS whose latest.json lists this kind of file.</summary>
    public static OsKind OsOf(UpdatePackage package) => package switch
    {
        UpdatePackage.AppImage or UpdatePackage.Deb or UpdatePackage.Tarball => OsKind.Linux,
        UpdatePackage.MacApp => OsKind.MacOS,
        _ => OsKind.Windows,
    };

    /// <summary>The latest.json this copy reads: its own OS's, never another's.</summary>
    public static string ManifestUrl(UpdatePackage package) => AppInfo.UpdateManifestUrlFor(OsOf(package));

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

    /// <summary>The Windows setup in a Windows latest.json, as before Linux and macOS builds existed.</summary>
    public static AvailableRelease? Evaluate(string? json, Version current, string architecture) =>
        Evaluate(json, current, architecture, UpdatePackage.WindowsSetup);

    /// <summary>
    /// The release to offer from a latest.json already checked against the
    /// release key: newer than <paramref name="current"/>, with a
    /// <paramref name="package"/> file for this processor, over https. On
    /// Linux and macOS, where DanStore replaces its own files with nothing
    /// else checking them, the file must also have a SHA-256 and a size.
    /// </summary>
    public static AvailableRelease? Evaluate(string? json, Version current, string architecture, UpdatePackage package)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        ReleaseManifest? manifest;
        try { manifest = JsonSerializer.Deserialize(json, CoreJson.Default.ReleaseManifest); }
        catch (JsonException) { return null; }
        if (manifest is null || !System.Version.TryParse(manifest.Version, out var latest) || Normalize(latest) <= Normalize(current)) return null;
        var files = FilesFor(manifest, package);
        if (!files.TryGetValue(architecture, out var file))
        {
            // Windows on Arm runs the x64 setup. Linux and macOS take their own
            // processor's build or nothing: an x64 AppImage doesn't run on Arm.
            if (package != UpdatePackage.WindowsSetup || !files.TryGetValue("x64", out file)) return null;
        }
        if (file is null || !Uri.TryCreate(file.Url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps) return null;
        if (package != UpdatePackage.WindowsSetup && (!IsSha256(file.Sha256) || file.Size <= 0)) return null;
        return new AvailableRelease(latest, manifest.Notes, file);
    }

    /// <summary>The files of one kind in a latest.json, by processor.</summary>
    public static IReadOnlyDictionary<string, ReleaseFile> FilesFor(ReleaseManifest manifest, UpdatePackage package) => package switch
    {
        UpdatePackage.AppImage => manifest.AppImage,
        UpdatePackage.Deb => manifest.Deb,
        UpdatePackage.Tarball => manifest.Tarball,
        UpdatePackage.MacApp => manifest.Zip,
        _ => manifest.Setup,
    };

    /// <summary>64 hex digits.</summary>
    public static bool IsSha256(string? value) => value is { Length: 64 } && value.All(Uri.IsHexDigit);

    private static Version Normalize(Version v) => new(v.Major, Math.Max(0, v.Minor), Math.Max(0, v.Build), Math.Max(0, v.Revision));
}
