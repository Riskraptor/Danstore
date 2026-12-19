using DanStore.Core.Sources;

namespace DanStore.Core.Platform;

/// <summary>
/// What to type in a terminal to run this copy of DanStore. "danstore" where
/// it's a command there: Windows' setup puts its folder on PATH, and the .deb
/// puts it in /usr/bin. Anywhere else (a portable copy, an AppImage, the Mac
/// app) it is the program's full path, so what the app shows always works.
/// </summary>
public static class TerminalCommand
{
    public const string Name = "danstore";

    /// <summary>The folder inside DanStore's own, on Windows, that holds the command and goes on PATH (installer/DanStore.iss).</summary>
    public const string WindowsFolder = "bin";

    /// <param name="appImage">$APPIMAGE (see <see cref="SelfInstall"/>).</param>
    /// <param name="processPath">The running program.</param>
    /// <param name="path">Windows' PATH for new terminals: the one kept for the user and for the PC, not this process's older copy.</param>
    public static string Program(OsKind os, string? appImage, string? processPath, Func<string, bool> fileExists, string? path)
    {
        if (os == OsKind.Windows)
        {
            if (processPath is null || FolderOf(processPath) is not { } app) return Name;
            var folder = $@"{app}\{WindowsFolder}";
            var command = $@"{folder}\{Name}.exe";
            if (!fileExists(command)) return Quoted(os, processPath);
            return IsOnPath(folder, path) ? Name : Quoted(os, command);
        }
        if (SelfInstall.Detect(os, appImage, processPath, fileExists) == UpdatePackage.Deb) return Name;
        return SelfInstall.LaunchPath(appImage, processPath) is { } program ? Quoted(os, program) : Name;
    }

    /// <summary>"danstore install npm:@openai/codex".</summary>
    public static string Install(OsKind os, string program, PackageRef package) => $"{program} install {Argument(os, package.ToString())}";

    internal static bool IsOnPath(string folder, string? path) =>
        (path ?? "").Split(';').Any(p => p.Trim().Trim('"').TrimEnd('\\').Equals(folder.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase));

    /// <summary>Windows' way of cutting a path, whatever this runs on (tests run on Linux too).</summary>
    private static string? FolderOf(string path) => path.LastIndexOf('\\') is > 0 and var cut ? path[..cut] : null;

    /// <summary>A program's path as a terminal takes it. PowerShell runs a quoted path only after "&amp;".</summary>
    private static string Quoted(OsKind os, string program) =>
        IsPlain(program) ? program : os == OsKind.Windows ? $"& \"{program}\"" : Argument(os, program);

    private static string Argument(OsKind os, string value) =>
        IsPlain(value) ? value : os == OsKind.Windows ? $"\"{value}\"" : $"'{value.Replace("'", @"'\''", StringComparison.Ordinal)}'";

    /// <summary>Nothing in it that a terminal reads as something else: a space, a bracket, a quote…</summary>
    private static bool IsPlain(string value) => value.All(c => char.IsLetterOrDigit(c) || c is ':' or '/' or '\\' or '.' or '-' or '_' or '@' or '+');
}
