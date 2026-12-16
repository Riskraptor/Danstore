using System.Text;

namespace DanStore.Core.Platform;

/// <summary>
/// Linux desktop entry files (.desktop), as the freedesktop.org Desktop Entry
/// Specification writes them: what DanStore puts in ~/.config/autostart to
/// start at sign-in. The program and its arguments are quoted and escaped by
/// the specification's rules, so a folder name with spaces, quotes or a $
/// stays exactly that folder name and is never read as anything else.
/// </summary>
public static class DesktopEntry
{
    /// <summary>The characters that make an argument need quotes in Exec.</summary>
    private const string Reserved = " \t\n\"'\\><~|&;$*?#()`";

    /// <summary>An entry that starts <paramref name="program"/> with <paramref name="arguments"/> at sign-in.</summary>
    /// <param name="delaySeconds">How long after signing in (GNOME and others honour it; the rest start it at once).</param>
    public static string Autostart(string name, string comment, string program, IReadOnlyList<string> arguments, int? delaySeconds = null)
    {
        var text = new StringBuilder()
            .Append("[Desktop Entry]\n")
            .Append("Type=Application\n")
            .Append("Name=").Append(EscapeString(name)).Append('\n')
            .Append("Comment=").Append(EscapeString(comment)).Append('\n')
            .Append("Exec=").Append(Exec(program, arguments)).Append('\n')
            .Append("Icon=danstore\n")
            .Append("Terminal=false\n")
            .Append("NoDisplay=true\n")
            .Append("X-GNOME-Autostart-enabled=true\n");
        if (delaySeconds is > 0) text.Append("X-GNOME-Autostart-Delay=").Append(delaySeconds.Value).Append('\n');
        return text.ToString();
    }

    /// <summary>The Exec value for a program and its arguments.</summary>
    public static string Exec(string program, IReadOnlyList<string> arguments)
    {
        var parts = new[] { program }.Concat(arguments).Select(QuoteArgument);
        // Field codes start with %: a real % is written %%. Then the general
        // string escapes, which double every backslash once more.
        return EscapeString(string.Join(' ', parts).Replace("%", "%%", StringComparison.Ordinal));
    }

    /// <summary>The program and arguments an entry's Exec starts, or null when there is none.</summary>
    public static (string Program, string[] Arguments)? ReadExec(string text)
    {
        var inMain = false;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.StartsWith('[')) inMain = line == "[Desktop Entry]";
            else if (inMain && line.StartsWith("Exec=", StringComparison.Ordinal))
            {
                var words = SplitExec(UnescapeString(line[5..]));
                return words is { Count: > 0 } ? (words[0], words.Skip(1).ToArray()) : null;
            }
        }
        return null;
    }

    private static string QuoteArgument(string argument)
    {
        // A line break would end the Exec line early; no real path has one.
        if (argument.Any(char.IsControl)) throw new ArgumentException("A desktop entry can't hold control characters.", nameof(argument));
        if (argument.Length > 0 && argument.IndexOfAny(Reserved.ToCharArray()) < 0) return argument;
        var quoted = new StringBuilder("\"");
        foreach (var c in argument)
        {
            if (c is '"' or '`' or '$' or '\\') quoted.Append('\\');
            quoted.Append(c);
        }
        return quoted.Append('"').ToString();
    }

    private static List<string>? SplitExec(string value)
    {
        var words = new List<string>();
        var word = new StringBuilder();
        var quoted = false;
        var inWord = false;
        for (var i = 0; i < value.Length; i++)
        {
            var c = value[i];
            if (quoted)
            {
                if (c == '\\' && i + 1 < value.Length) word.Append(value[++i]);
                else if (c == '"') quoted = false;
                else word.Append(c);
            }
            else if (c == '"')
            {
                quoted = true;
                inWord = true;
            }
            else if (c == ' ')
            {
                if (inWord) words.Add(word.ToString());
                word.Clear();
                inWord = false;
            }
            else
            {
                word.Append(c);
                inWord = true;
            }
        }
        if (quoted) return null;
        if (inWord) words.Add(word.ToString());
        // Field codes are undone after the quotes: %% is a real %, and the others
        // (%u, %f…) are filled in by the desktop, so they aren't part of the command.
        return words.Where(w => !(w.Length == 2 && w[0] == '%' && w[1] != '%')).Select(w => w.Replace("%%", "%", StringComparison.Ordinal)).ToList();
    }

    private static string EscapeString(string value) => value
        .Replace("\\", "\\\\", StringComparison.Ordinal)
        .Replace("\n", "\\n", StringComparison.Ordinal)
        .Replace("\t", "\\t", StringComparison.Ordinal)
        .Replace("\r", "\\r", StringComparison.Ordinal);

    private static string UnescapeString(string value)
    {
        var text = new StringBuilder();
        for (var i = 0; i < value.Length; i++)
        {
            if (value[i] != '\\' || i + 1 >= value.Length)
            {
                text.Append(value[i]);
                continue;
            }
            text.Append(value[++i] switch { 's' => ' ', 'n' => '\n', 't' => '\t', 'r' => '\r', var other => other });
        }
        return text.ToString();
    }
}
