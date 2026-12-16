namespace DanStore.Core.Sources.Managers.Homebrew;

/// <summary>
/// Homebrew ends with 0 or 1 whatever went wrong, so the reason is read
/// from what it printed to its error output, in plain words.
/// </summary>
public static class HomebrewMessages
{
    /// <summary>Why a run failed, or null when the error text isn't one we know.</summary>
    public static string? Describe(string error, string app)
    {
        bool Says(params string[] phrases) => phrases.Any(p => error.Contains(p, StringComparison.OrdinalIgnoreCase));

        if (Says("No available formula", "No formulae or casks found", "is unavailable", "No cask with this name", "No formula with this name"))
            return $"Homebrew doesn't have {app}. It may have been renamed or removed.";
        if (Says("No installed keg", "is not installed", "No such keg"))
            return $"{app} isn't installed with Homebrew.";
        if (Says("has already locked", "already running", "Another active Homebrew"))
            return $"Homebrew is busy with another job. Wait for it to finish, then try again.";
        if (Says("a password is required", "no tty present", "terminal is required to read the password", "sudo: "))
            return $"{app} needs your administrator password, which DanStore can't ask for. Install it once from a terminal with \"brew install\", then DanStore can manage it.";
        if (Says("Could not resolve host", "curl: (6)", "curl: (7)", "curl: (28)", "Failed to download", "Connection refused", "Operation timed out"))
            return $"{app} needs the internet to install. Check your connection and try again.";
        if (Says("SHA256 mismatch", "checksum mismatch"))
            return $"The {app} download isn't the one Homebrew expected, so it wasn't installed. Try again later.";
        if (Says("No space left on device"))
            return $"There isn't enough free space for {app}. Free some space and try again.";
        if (Says("Permission denied", "not writable"))
            return $"Homebrew isn't allowed to change its own folders. Fix this in a terminal with \"brew doctor\", then try again.";
        if (Says("only on macOS", "not supported on Linux", "requires macOS", "depends on macOS"))
            return $"{app} doesn't run on this computer.";
        if (Says("because it is required by", "is required by"))
            return $"Other apps need {app}, so Homebrew won't remove it.";
        if (Says("Command Line Tools", "xcode-select"))
            return $"{app} needs Apple's command line tools. Install them from a terminal with \"xcode-select --install\", then try again.";
        return null;
    }
}
