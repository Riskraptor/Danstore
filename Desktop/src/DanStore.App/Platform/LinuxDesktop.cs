using DanStore.Core.Platform;
using DanStore.Core.Sources.Process;

namespace DanStore.App.Platform;

/// <summary>
/// The Linux desktop: notifications through notify-send, the sign-in start
/// and the update schedule as autostart entries (the update run a few
/// minutes after signing in), metered connections as NetworkManager reports
/// them, and staying awake through systemd-inhibit.
/// </summary>
public sealed class LinuxDesktop : UnixDesktop
{
    /// <summary>How long after signing in the update run starts, so it doesn't slow the start of the day.</summary>
    private static readonly int UpdateDelaySeconds = (int)UpdateSchedule.AfterSignIn.TotalSeconds;

    public LinuxDesktop()
    {
        var folder = XdgAutostartEntry.Folder(Environment.GetEnvironmentVariable, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
        var appImage = Environment.GetEnvironmentVariable("APPIMAGE");
        SignIn = new XdgAutostartEntry(folder, "danstore-finish.desktop", "DanStore", "Finishes DanStore's downloads after you sign in", null, appImage);
        Schedule = new XdgAutostartEntry(folder, "danstore-updates.desktop", "DanStore updates", "Keeps your apps up to date after you sign in", UpdateDelaySeconds, appImage);
    }

    public override IStartAtSignIn SignIn { get; }

    public override IUpdateSchedule Schedule { get; }

    /// <summary>
    /// notify-send, when the desktop has it. The title and message are its
    /// arguments (after "--", so neither is ever read as an option). Clicking
    /// it can't open a page here, so <paramref name="link"/> isn't used.
    /// </summary>
    public override bool Notify(string title, string? message, string link)
    {
        if (UnixProcess.Find("notify-send") is not { } notifySend) return false;
        return UnixProcess.StartDetached(notifySend, ["--app-name=DanStore", "--icon=danstore", "--", title, message ?? ""]);
    }

    /// <summary>systemd-inhibit holds off sleep for as long as "tail --pid" waits, which ends with DanStore at the latest.</summary>
    protected override (string Program, IReadOnlyList<string> Arguments)? StayAwake(int processId) =>
        UnixProcess.Find("systemd-inhibit") is { } inhibit && UnixProcess.Find("tail") is { } tail
            ? (inhibit, ["--what=sleep:idle", "--who=DanStore", "--why=Downloading and installing apps", "--mode=block", tail, $"--pid={processId}", "-f", "/dev/null"])
            : null;

    protected override bool ReadMetered()
    {
        if (UnixProcess.Find("busctl") is not { } busctl) return false;
        var result = new ProcessRunner().RunAsync(new CommandSpec(busctl, NetworkManagerMetered.BusctlArguments) { Timeout = TimeSpan.FromSeconds(5) }, null, CancellationToken.None)
            .GetAwaiter().GetResult();
        return result.Succeeded && NetworkManagerMetered.IsMetered(result.Output);
    }
}
