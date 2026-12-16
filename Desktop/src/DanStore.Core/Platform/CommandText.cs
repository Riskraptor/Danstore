namespace DanStore.Core.Platform;

/// <summary>
/// The command lines DanStore writes down for the sign-in start and the
/// update schedule: the program in double quotes, then plain arguments
/// ("\"/opt/danstore/DanStore\" --background"), as <see cref="SignInStart.CommandFor"/>
/// makes them. Linux and macOS keep the program and its arguments apart,
/// so these are split back into them.
/// </summary>
public static class CommandText
{
    public static string Join(string program, IEnumerable<string> arguments)
    {
        var rest = string.Join(' ', arguments);
        return rest.Length == 0 ? $"\"{program}\"" : $"\"{program}\" {rest}";
    }

    /// <summary>The program and its arguments, or null when the text isn't a command line of that form.</summary>
    public static (string Program, string[] Arguments)? Split(string? command)
    {
        if (string.IsNullOrWhiteSpace(command)) return null;
        var text = command.Trim();
        string program;
        string rest;
        if (text.StartsWith('"'))
        {
            var end = text.IndexOf('"', 1);
            if (end <= 1) return null;
            program = text[1..end];
            rest = text[(end + 1)..];
        }
        else
        {
            var space = text.IndexOf(' ');
            program = space < 0 ? text : text[..space];
            rest = space < 0 ? "" : text[space..];
        }
        return (program, rest.Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }
}
