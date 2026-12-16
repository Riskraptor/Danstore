using DanStore.Core.Platform;

namespace DanStore.App.Platform;

/// <summary>
/// A launch agent in ~/Library/LaunchAgents that starts DanStore when the
/// person signs in to their Mac (and, for the update schedule, once a day
/// while they stay signed in). It serves both the sign-in start and the
/// update schedule, each with its own label and file. macOS reads it at the
/// next sign-in.
/// </summary>
public sealed class LaunchAgentEntry(string folder, string label, int? everySeconds) : IStartAtSignIn, IUpdateSchedule
{
    private string FilePath => Path.Combine(folder, label + ".plist");

    /// <summary>~/Library/LaunchAgents.</summary>
    public static string Folder(string home) => Path.Combine(home, "Library", "LaunchAgents");

    public string? Command =>
        File.Exists(FilePath) && LaunchAgentPlist.ReadProgram(File.ReadAllText(FilePath)) is { } program
            ? CommandText.Join(program.Program, program.Arguments)
            : null;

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
        Directory.CreateDirectory(folder);
        var tmp = FilePath + ".tmp";
        File.WriteAllText(tmp, LaunchAgentPlist.Build(label, program, arguments, everySeconds));
        File.Move(tmp, FilePath, overwrite: true);
    }
}
