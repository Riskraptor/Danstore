using System.Globalization;
using System.Net;
using System.Security;
using System.Text.RegularExpressions;

namespace DanStore.Core.Platform;

/// <summary>
/// The Windows scheduled task that starts DanStore hidden shortly after
/// sign-in and once a day, so apps stay up to date while it is closed.
/// </summary>
public interface IUpdateSchedule
{
    /// <summary>The command line the task runs, or null when there is no task.</summary>
    string? Command { get; }

    /// <summary>Adds the task, or replaces it, to run <paramref name="exePath"/> with <paramref name="arguments"/>.</summary>
    void Add(string exePath, string arguments);

    void Remove();
}

public static partial class UpdateSchedule
{
    /// <summary>With <see cref="SignInStart.BackgroundArgument"/>: check for updates, install them quietly, then close.</summary>
    public const string Argument = "--update-apps";

    /// <summary>Removes the task and exits at once: what the uninstaller runs.</summary>
    public const string RemoveArgument = "--remove-update-schedule";

    public static string Arguments => $"{SignInStart.BackgroundArgument} {Argument}";

    public static string CommandFor(string exePath) => $"\"{exePath}\" {Arguments}";

    /// <summary>How long after signing in the task runs, so it doesn't slow the start of the day.</summary>
    public static readonly TimeSpan AfterSignIn = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Keeps the task only while automatic updates are on: added (or
    /// corrected after DanStore moved) when wanted, removed when not.
    /// Never throws: the window keeps apps up to date either way.
    /// </summary>
    public static void Update(IUpdateSchedule schedule, bool wanted, string exePath)
    {
        try
        {
            var current = schedule.Command;
            if (wanted)
            {
                if (string.Equals(current, CommandFor(exePath), StringComparison.OrdinalIgnoreCase)) return;
                schedule.Add(exePath, Arguments);
                Log.Info("Apps will be kept up to date while DanStore is closed (once a day and after signing in).");
            }
            else if (current is not null)
            {
                schedule.Remove();
                Log.Info("Removed the daily update check.");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception or SecurityException)
        {
            Log.Warn($"Couldn't {(wanted ? "set up" : "remove")} the daily update check: {ex.Message}");
        }
    }

    /// <summary>
    /// The task in Task Scheduler's own words: for this user only and with
    /// no administrator rights, a few minutes after signing in (when
    /// <paramref name="atSignIn"/>) and once a day from <paramref name="dailyFrom"/>
    /// (local time), caught up after the PC was off, and only with a network.
    /// No time limit: Windows would end DanStore mid-install; it closes by
    /// itself once nothing is left (and its tray icon can close it sooner).
    /// </summary>
    public static string TaskXml(string exePath, string arguments, string userId, bool atSignIn, DateTime dailyFrom)
    {
        var user = SecurityElement.Escape(userId);
        var signIn = atSignIn
            ? $"""
                  <LogonTrigger>
                    <Enabled>true</Enabled>
                    <UserId>{user}</UserId>
                    <Delay>{Duration(AfterSignIn)}</Delay>
                  </LogonTrigger>

              """
            : "";
        return $"""
            <?xml version="1.0" encoding="UTF-16"?>
            <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <RegistrationInfo>
                <Author>DanStore</Author>
                <Description>Keeps your apps up to date while DanStore is closed. To stop it, turn off "Keep apps up to date" in DanStore's Settings.</Description>
              </RegistrationInfo>
              <Triggers>
            {signIn}      <CalendarTrigger>
                    <StartBoundary>{dailyFrom.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture)}</StartBoundary>
                    <Enabled>true</Enabled>
                    <RandomDelay>PT1H</RandomDelay>
                    <ScheduleByDay>
                      <DaysInterval>1</DaysInterval>
                    </ScheduleByDay>
                  </CalendarTrigger>
              </Triggers>
              <Principals>
                <Principal id="Author">
                  <UserId>{user}</UserId>
                  <LogonType>InteractiveToken</LogonType>
                  <RunLevel>LeastPrivilege</RunLevel>
                </Principal>
              </Principals>
              <Settings>
                <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                <StartWhenAvailable>true</StartWhenAvailable>
                <RunOnlyIfNetworkAvailable>true</RunOnlyIfNetworkAvailable>
                <IdleSettings>
                  <StopOnIdleEnd>false</StopOnIdleEnd>
                  <RestartOnIdle>false</RestartOnIdle>
                </IdleSettings>
                <AllowStartOnDemand>true</AllowStartOnDemand>
                <Enabled>true</Enabled>
                <Hidden>false</Hidden>
                <RunOnlyIfIdle>false</RunOnlyIfIdle>
                <WakeToRun>false</WakeToRun>
                <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
                <Priority>7</Priority>
              </Settings>
              <Actions Context="Author">
                <Exec>
                  <Command>{SecurityElement.Escape(exePath)}</Command>
                  <Arguments>{SecurityElement.Escape(arguments)}</Arguments>
                </Exec>
              </Actions>
            </Task>
            """;
    }

    /// <summary>The command line in a task's XML, written as <see cref="CommandFor"/> writes it; null when it has none.</summary>
    public static string? CommandIn(string xml)
    {
        if (CommandElement().Match(xml) is not { Success: true } command) return null;
        var exe = WebUtility.HtmlDecode(command.Groups[1].Value).Trim().Trim('"');
        var arguments = ArgumentsElement().Match(xml) is { Success: true } a ? WebUtility.HtmlDecode(a.Groups[1].Value).Trim() : "";
        return arguments.Length > 0 ? $"\"{exe}\" {arguments}" : $"\"{exe}\"";
    }

    private static string Duration(TimeSpan span) => $"PT{(int)span.TotalMinutes}M";

    [GeneratedRegex("<Command>(.*?)</Command>", RegexOptions.Singleline)]
    private static partial Regex CommandElement();

    [GeneratedRegex("<Arguments>(.*?)</Arguments>", RegexOptions.Singleline)]
    private static partial Regex ArgumentsElement();
}
