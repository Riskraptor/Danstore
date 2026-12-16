using DanStore.Core.Platform;

namespace DanStore.App.Platform;

/// <summary>
/// The Mac desktop: notifications through osascript, the sign-in start and
/// the update schedule as launch agents (the update run once a day), and
/// staying awake through caffeinate.
/// </summary>
public sealed class MacDesktop : UnixDesktop
{
    /// <summary>The bundle identifier, also the start of the launch agents' names.</summary>
    public const string BundleId = "ke.co.kavangi.danstore";

    public MacDesktop()
    {
        var folder = LaunchAgentEntry.Folder(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
        SignIn = new LaunchAgentEntry(folder, BundleId + ".finish", null);
        Schedule = new LaunchAgentEntry(folder, BundleId + ".updates", (int)TimeSpan.FromDays(1).TotalSeconds);
    }

    public override IStartAtSignIn SignIn { get; }

    public override IUpdateSchedule Schedule { get; }

    /// <summary>
    /// A notification from osascript. The script is fixed and reads the title
    /// and message as its own arguments, so their text is never part of the
    /// script. Clicking it can't open a page here, so <paramref name="link"/> isn't used.
    /// </summary>
    public override bool Notify(string title, string? message, string link) =>
        UnixProcess.StartDetached("/usr/bin/osascript",
        [
            "-e", "on run argv",
            "-e", "display notification (item 2 of argv) with title (item 1 of argv)",
            "-e", "end run",
            title, message ?? "",
        ]);

    /// <summary>caffeinate holds off idle sleep until it's stopped or DanStore ends ("-w").</summary>
    protected override (string Program, IReadOnlyList<string> Arguments)? StayAwake(int processId) =>
        ("/usr/bin/caffeinate", ["-i", "-w", processId.ToString(System.Globalization.CultureInfo.InvariantCulture)]);
}
