namespace DanStore.Core.Platform;

/// <summary>
/// /etc/os-release: how a Linux system names itself ("Ubuntu 24.04.1 LTS"),
/// for the log and for reports.
/// </summary>
public static class OsRelease
{
    public const string File = "/etc/os-release";

    /// <summary>PRETTY_NAME, else NAME and VERSION_ID, else "Linux".</summary>
    public static string PrettyName(string? text)
    {
        var values = Parse(text);
        if (values.TryGetValue("PRETTY_NAME", out var pretty) && pretty.Length > 0) return pretty;
        var name = values.GetValueOrDefault("NAME") is { Length: > 0 } n ? n : "Linux";
        return values.GetValueOrDefault("VERSION_ID") is { Length: > 0 } version ? $"{name} {version}" : name;
    }

    /// <summary>The KEY=value lines, with the shell-style quotes taken off.</summary>
    public static Dictionary<string, string> Parse(string? text)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var raw in (text ?? "").Split('\n'))
        {
            var line = raw.Trim();
            var equals = line.IndexOf('=');
            if (line.StartsWith('#') || equals <= 0) continue;
            var value = line[(equals + 1)..].Trim();
            if (value.Length >= 2 && (value[0] == '"' || value[0] == '\'') && value[^1] == value[0])
                value = value[1..^1].Replace("\\\"", "\"", StringComparison.Ordinal).Replace("\\\\", "\\", StringComparison.Ordinal);
            values[line[..equals]] = value;
        }
        return values;
    }
}
