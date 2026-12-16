using System.ComponentModel;
using System.Diagnostics;
using DanStore.Core;
using DanStore.Core.Sources.Process;

namespace DanStore.App.Platform;

/// <summary>
/// Starts the small system tools Linux and macOS integration uses
/// (xdg-open, notify-send, open, osascript…). Arguments are always passed
/// one by one, never as a line a shell would read, so no text DanStore shows
/// or opens can ever run as a command.
/// </summary>
public static class UnixProcess
{
    /// <summary>The full path of a tool on PATH, or null.</summary>
    public static string? Find(string name) => ExecutableFinder.ForThisComputer.Find(name);

    /// <summary>Starts <paramref name="program"/> and leaves it running; false when it couldn't start.</summary>
    public static bool StartDetached(string program, IEnumerable<string> arguments) => Start(program, arguments) is { } process && Forget(process);

    /// <summary>Starts <paramref name="program"/>; the caller owns (and disposes) the process. Null when it couldn't start.</summary>
    public static Process? Start(string program, IEnumerable<string> arguments)
    {
        var info = new ProcessStartInfo(program) { UseShellExecute = false };
        foreach (var argument in arguments) info.ArgumentList.Add(argument);
        try
        {
            return Process.Start(info);
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            Log.Warn($"Couldn't start {Path.GetFileName(program)}: {ex.Message}");
            return null;
        }
    }

    /// <summary>Lets the process run on and frees what DanStore holds of it once it ends.</summary>
    private static bool Forget(Process process)
    {
        try
        {
            process.EnableRaisingEvents = true;
            process.Exited += (_, _) => process.Dispose();
            if (process.HasExited) process.Dispose();
        }
        catch (InvalidOperationException)
        {
            process.Dispose();
        }
        return true;
    }
}
