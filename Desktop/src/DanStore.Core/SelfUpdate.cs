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
        var json = await http.GetStringAsync(AppInfo.UpdateManifestUrl + "?v=" + AppInfo.VersionText, ct).ConfigureAwait(false);
        return Evaluate(json, AppInfo.Version, architecture);
    }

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
