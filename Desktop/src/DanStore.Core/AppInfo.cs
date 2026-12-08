using System.Reflection;

namespace DanStore.Core;

public static class AppInfo
{
    public const string Name = "DanStore";
    public const string Website = "https://danstore.kavangi.co.ke";
    /// <summary>Where the published build describes itself (version, download, checksum).</summary>
    public const string UpdateManifestUrl = Website + "/downloads/windows/latest.json";

    public static Version Version { get; } = ReadVersion();

    public static string VersionText => $"{Version.Major}.{Version.Minor}.{Version.Build}";

    private static Version ReadVersion()
    {
        var informational = typeof(AppInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        var core = informational?.Split('+', '-')[0];
        return Version.TryParse(core, out var v) ? v : typeof(AppInfo).Assembly.GetName().Version ?? new Version(1, 0, 0);
    }
}
