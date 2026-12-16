using System.Reflection;

namespace DanStore.Core;

public static class AppInfo
{
    public const string Name = "DanStore";
    public const string Website = "https://danstore.kavangi.co.ke";
    /// <summary>Where the published Windows build describes itself (version, download, checksum); see <see cref="UpdateManifestUrlFor"/>.</summary>
    public const string UpdateManifestUrl = Website + "/downloads/windows/latest.json";

    /// <summary>
    /// Where each OS's published build describes itself: every OS has its own
    /// latest.json (and latest.json.sig) in its own folder, so a release for
    /// one never offers another's files.
    /// </summary>
    public static string UpdateManifestUrlFor(Sources.OsKind os) => $"{Website}/downloads/{DownloadsFolder(os)}/latest.json";

    /// <summary>"windows", "linux" or "macos": the folder under /downloads/ on the website.</summary>
    public static string DownloadsFolder(Sources.OsKind os) => os switch
    {
        Sources.OsKind.Linux => "linux",
        Sources.OsKind.MacOS => "macos",
        _ => "windows",
    };

    /// <summary>
    /// The page to download DanStore by hand, written the way people type it
    /// (no https://). Linux and macOS have their own part of the download page.
    /// </summary>
    public static string DownloadPageFor(Sources.OsKind os) => os switch
    {
        Sources.OsKind.Linux => "danstore.kavangi.co.ke/windows#linux",
        Sources.OsKind.MacOS => "danstore.kavangi.co.ke/windows#macos",
        _ => "danstore.kavangi.co.ke/windows",
    };

    /// <summary>
    /// The public halves (SubjectPublicKeyInfo, base64) of the keys a release
    /// is signed with: DanStore only updates itself to a latest.json whose
    /// latest.json.sig one of them verifies. The private key is the
    /// DANSTORE_RELEASE_KEY secret the release build signs with; its public
    /// half is also installer/danstore-release-public.pem. To change keys,
    /// add the new one here for a release before signing with it.
    /// </summary>
    public static IReadOnlyList<string> ReleaseKeys { get; } =
    [
        "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEjAnjU6F5nRQ2OQf/uMrEk/zGBfaPLPSPZckV9QLzW0Dnu0fcAv93yXK48iiWmtCp9tZtIbwlHbzzW/wfOXxoHg==",
    ];

    public static Version Version { get; } = ReadVersion();

    public static string VersionText => $"{Version.Major}.{Version.Minor}.{Version.Build}";

    private static Version ReadVersion()
    {
        var informational = typeof(AppInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        var core = informational?.Split('+', '-')[0];
        return Version.TryParse(core, out var v) ? v : typeof(AppInfo).Assembly.GetName().Version ?? new Version(1, 0, 0);
    }
}
