namespace DanStore.Core.Platform;

/// <summary>
/// The words that run DanStore without its window ("danstore install …").
/// Shared by the app and by the small danstore command, which compiles this
/// file on its own (src/DanStore.Command): keep it free of other code.
/// </summary>
public static class CommandWords
{
    /// <summary>Whether these arguments are a command, rather than nothing, a link or a file for the window to open.</summary>
    public static bool RunWithoutWindow(IReadOnlyList<string> args) =>
        args.Count > 0 && args[0].ToLowerInvariant() is "install" or "update" or "search" or "check" or "repair" or "--version" or "version" or "--help" or "help" or "/?";

    /// <summary>
    /// What was typed after the program's own name, exactly as it was typed, so
    /// it can be handed on without quoting it again. Windows ends the name at
    /// the first space that isn't inside quotes.
    /// </summary>
    public static string AfterProgramName(string commandLine)
    {
        var quoted = false;
        var i = 0;
        for (; i < commandLine.Length; i++)
        {
            var c = commandLine[i];
            if (c == '"') quoted = !quoted;
            else if (!quoted && c is ' ' or '\t') break;
        }
        return commandLine[i..].TrimStart(' ', '\t');
    }
}
