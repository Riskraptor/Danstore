using DanStore.Core.Platform;

namespace DanStore.App.Platform;

/// <summary>
/// macOS: opens files and links with open (Finder's own choice of app). It
/// has no way to ask for an administrator's password for one program that
/// doesn't go through a shell, so installers that need one are refused
/// plainly instead.
/// </summary>
public sealed class MacPlatform : UnixPlatform
{
    protected override string OsName => "macOS";

    protected override string SourcesHere => "Homebrew and its other sources";

    /// <summary>"macOS 14.5 · arm64".</summary>
    public override string OsDescription => $"macOS {VersionText(OsVersion)} · {SystemArchitecture}";

    public override string DeviceFamily => "Mac.Desktop";

    protected override void Open(string target) => OpenWith("/usr/bin/open", target);

    protected override (string Program, IReadOnlyList<string> Arguments) Elevated(string fileName, IReadOnlyList<string> arguments) =>
        throw new InstallFailedException($"{Path.GetFileName(fileName)} needs an administrator, which DanStore can't ask for on macOS. Install it from Terminal with sudo instead.");

    private static string VersionText(Version v) => v.Build > 0 ? $"{v.Major}.{v.Minor}.{v.Build}" : $"{v.Major}.{v.Minor}";
}
