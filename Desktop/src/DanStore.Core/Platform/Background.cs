namespace DanStore.Core.Platform;

/// <summary>Why the window is closing.</summary>
public enum CloseKind
{
    /// <summary>The close button, Alt+F4, or the taskbar's "Close window".</summary>
    User,
    /// <summary>Windows is shutting down, restarting or signing out.</summary>
    WindowsShutdown,
    /// <summary>DanStore itself is quitting (the tray's Quit, a self-update).</summary>
    AppShutdown,
}

public enum CloseAction
{
    /// <summary>Close now (downloads pause and carry on next time).</summary>
    Close,
    /// <summary>Hide the window and keep going in the tray until the work is done.</summary>
    HideToTray,
    /// <summary>Ask whether to quit with downloads still running.</summary>
    Ask,
}

public static class CloseDecision
{
    /// <summary>
    /// What closing the window does. Windows shutting down or DanStore
    /// quitting is never held up by a question; a user closing the window
    /// with work in progress gets the tray (or, with that setting off, a question).
    /// </summary>
    public static CloseAction Decide(CloseKind kind, int working, bool keepRunningInTray) =>
        kind != CloseKind.User || working == 0 ? CloseAction.Close
        : keepRunningInTray ? CloseAction.HideToTray
        : CloseAction.Ask;
}

/// <summary>An entry that starts DanStore when the user signs in to Windows.</summary>
public interface IStartAtSignIn
{
    /// <summary>The command line the entry runs, or null when there is no entry.</summary>
    string? Command { get; }
    void Add(string command);
    void Remove();
}

public static class SignInStart
{
    /// <summary>The argument that starts DanStore hidden, to finish its queue and close.</summary>
    public const string BackgroundArgument = "--background";

    public static string CommandFor(string exePath) => $"\"{exePath}\" {BackgroundArgument}";

    /// <summary>
    /// Keeps the sign-in entry only while it's wanted and there is
    /// something left to finish: added (or corrected) when needed, removed
    /// as soon as it isn't. Returns whether the entry is there afterwards.
    /// </summary>
    public static bool Update(IStartAtSignIn entry, bool wanted, bool unfinishedWork, string exePath)
    {
        try
        {
            if (wanted && unfinishedWork)
            {
                var command = CommandFor(exePath);
                if (!string.Equals(entry.Command, command, StringComparison.OrdinalIgnoreCase))
                {
                    entry.Add(command);
                    Log.Info("DanStore will finish its downloads at the next sign-in.");
                }
                return true;
            }
            if (entry.Command is not null)
            {
                entry.Remove();
                Log.Info("Removed the sign-in start: nothing is left to finish.");
            }
            return false;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException or InvalidOperationException)
        {
            Log.Warn($"Couldn't change the sign-in start: {ex.Message}");
            return false;
        }
    }
}
