using System.Globalization;

namespace DanStore.Core.Platform;

/// <summary>
/// After updating itself on Linux or macOS, DanStore starts the new version
/// and closes. The new one is told which process to wait for, so it doesn't
/// find the old one still open and hand its window over to it.
/// </summary>
public static class Relaunch
{
    public const string Argument = "--relaunch-after";

    /// <summary>The arguments that make the new DanStore wait for process <paramref name="processId"/> to close.</summary>
    public static string[] Arguments(int processId) => [Argument, processId.ToString(CultureInfo.InvariantCulture)];

    /// <summary>
    /// The process to wait for, if <paramref name="args"/> start with
    /// <see cref="Argument"/>, and the arguments without it.
    /// </summary>
    public static string[] Take(string[] args, out int? processId)
    {
        processId = null;
        if (args.Length < 2 || args[0] != Argument) return args;
        if (int.TryParse(args[1], NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0) processId = id;
        return args[2..];
    }
}
