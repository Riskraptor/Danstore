namespace DanStore.Core.Sources.Managers.Flatpak;

/// <summary>flatpak ends with 1 for nearly everything, so the reason is read from its error text, in plain words.</summary>
public static class FlatpakMessages
{
    /// <summary>Why a run failed, or null when the error text isn't one we know.</summary>
    public static string? Describe(string error, string app)
    {
        bool Says(params string[] phrases) => phrases.Any(p => error.Contains(p, StringComparison.OrdinalIgnoreCase));

        if (Says("No remote refs found", "Nothing matches"))
            return $"Flathub doesn't have {app}. It may have been renamed or removed.";
        if (Says("not installed"))
            return $"{app} isn't installed with Flatpak.";
        if (Says("already installed"))
            return $"{app} is already installed.";
        if (Says("Unable to connect", "Could not resolve host", "Failed to connect", "Network is unreachable", "Error contacting remote", "Unable to load summary", "Server returned status"))
            return $"{app} needs the internet to install. Check your connection and try again.";
        if (Says("No space left on device", "Not enough disk space"))
            return $"There isn't enough free space for {app}. Free some space and try again.";
        if (Says("Authorization required", "Authentication is required", "not allowed for user", "Permission denied", "polkit"))
            return $"{app} needs your administrator's permission, which DanStore couldn't get. Try again for just your own user, or install it from a terminal.";
        if (Says("needs a later flatpak version", "requires a newer"))
            return $"{app} needs a newer Flatpak than this computer has. Update Flatpak and try again.";
        if (Says("Remote \"flathub\" not found", "No remote chosen", "Remote 'flathub' not found"))
            return "Flatpak isn't connected to Flathub yet, so it can't find apps. Try again in a moment.";
        if (Says("runtime", "Required"))
            return $"{app} needs a part that Flatpak couldn't get. Try again later.";
        if (Says("is in use", "currently in use"))
            return $"{app} is open. Close it and try again.";
        return null;
    }
}
