using DanStore.Core.Platform;

namespace DanStore.App.Platform;

/// <summary>
/// Linux: opens files and links with xdg-open (the desktop's own choice of
/// app), and asks for an administrator's password through pkexec, in the
/// desktop's own window.
/// </summary>
public sealed class LinuxPlatform : UnixPlatform
{
    protected override string OsName => "Linux";

    protected override string SourcesHere => "Flathub, Homebrew and its other sources";

    /// <summary>"Ubuntu 24.04.1 LTS · x64".</summary>
    public override string OsDescription { get; } = $"{OsRelease.PrettyName(ReadOsRelease())} · {Core.Sources.HostOs.Architecture}";

    public override string DeviceFamily => "Linux.Desktop";

    protected override void Open(string target) => OpenWith(UnixProcess.Find("xdg-open") ?? "xdg-open", target);

    protected override (string Program, IReadOnlyList<string> Arguments) Elevated(string fileName, IReadOnlyList<string> arguments) =>
        (UnixProcess.Find("pkexec") ?? "pkexec", [fileName, .. arguments]);

    private static string? ReadOsRelease()
    {
        try
        {
            return File.Exists(OsRelease.File) ? File.ReadAllText(OsRelease.File) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
