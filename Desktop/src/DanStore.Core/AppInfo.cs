using System.Reflection;

namespace DanStore.Core;

public static class AppInfo
{
    public const string Name = "DanStore";
    public const string Website = "https://danstore.kavangi.co.ke";
    /// <summary>Where the published build describes itself (version, download, checksum).</summary>
    public const string UpdateManifestUrl = Website + "/downloads/windows/latest.json";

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
