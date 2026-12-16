namespace DanStore.Core.Platform;

/// <summary>
/// Whether NetworkManager (most Linux desktops) says the connection is
/// metered: its Metered property, as busctl prints it ("u 4"). 1 is "yes"
/// and 3 "guessed yes" (a phone's hotspot); 0, 2 and 4 are unknown or no.
/// </summary>
public static class NetworkManagerMetered
{
    /// <summary>busctl's arguments: the system-wide NetworkManager's Metered property.</summary>
    public static readonly string[] BusctlArguments =
        ["--system", "get-property", "org.freedesktop.NetworkManager", "/org/freedesktop/NetworkManager", "org.freedesktop.NetworkManager", "Metered"];

    public static bool IsMetered(string? busctlOutput)
    {
        var parts = (busctlOutput ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return parts.Length == 2 && parts[0] == "u" && parts[1] is "1" or "3";
    }
}
