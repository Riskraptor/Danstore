using DanStore.Core.Platform;

namespace DanStore.App.Platform;

/// <summary>
/// A file in ~/.config/autostart that starts DanStore when the person signs
/// in to their Linux desktop (the freedesktop.org rule every desktop follows).
/// It serves both the sign-in start and the update schedule, each with its
/// own file.
/// </summary>
/// <param name="appImage">$APPIMAGE when DanStore runs as an AppImage: the entry starts that file, not the program inside it, whose folder is gone once DanStore closes.</param>
public sealed class XdgAutostartEntry(string folder, string fileName, string name, string comment, int? delaySeconds, string? appImage) : IStartAtSignIn, IUpdateSchedule
{
    private string FilePath => Path.Combine(folder, fileName);

    /// <summary>The autostart folder: $XDG_CONFIG_HOME/autostart, else ~/.config/autostart.</summary>
    public static string Folder(Func<string, string?> environment, string home) =>
        environment("XDG_CONFIG_HOME") is { Length: > 1 } config && config.StartsWith('/')
            ? Path.Combine(config, "autostart")
            : Path.Combine(home, ".config", "autostart");

    public string? Command
    {
        get
        {
            if (!File.Exists(FilePath)) return null;
            if (DesktopEntry.ReadExec(File.ReadAllText(FilePath)) is not { } exec) return null;
            // Written as the AppImage itself: that is this copy.
            var program = AppImageFile.IsUsable(appImage) && exec.Program == appImage && Environment.ProcessPath is { } running ? running : exec.Program;
            return CommandText.Join(program, exec.Arguments);
        }
    }

    public void Add(string command)
    {
        if (CommandText.Split(command) is not { } parts) throw new InvalidOperationException($"\"{command}\" isn't a command line DanStore can start at sign-in.");
        Write(parts.Program, parts.Arguments);
    }

    public void Add(string exePath, string arguments) => Write(exePath, arguments.Split(' ', StringSplitOptions.RemoveEmptyEntries));

    public void Remove()
    {
        if (File.Exists(FilePath)) File.Delete(FilePath);
    }

    private void Write(string program, IReadOnlyList<string> arguments)
    {
        var launch = SelfInstall.LaunchPath(appImage, program) ?? program;
        string text;
        try
        {
            text = DesktopEntry.Autostart(name, comment, launch, arguments, delaySeconds);
        }
        catch (ArgumentException ex)
        {
            throw new InvalidOperationException(ex.Message, ex);
        }
        Directory.CreateDirectory(folder);
        var tmp = FilePath + ".tmp";
        File.WriteAllText(tmp, text);
        File.Move(tmp, FilePath, overwrite: true);
    }
}
