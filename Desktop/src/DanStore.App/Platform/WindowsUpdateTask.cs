#if WINDOWS
using System.Diagnostics;
using System.Runtime.Versioning;
using System.Security.Principal;
using System.Text;
using DanStore.Core;
using DanStore.Core.Platform;

namespace DanStore.App.Platform;

/// <summary>
/// The update check that runs while DanStore is closed, as a Task Scheduler
/// task of this user's: no administrator rights, no service. It is made and
/// removed with Windows' own schtasks.exe from an XML description. Task
/// Scheduler's COM interface (ITaskService) is late-bound IDispatch, which
/// an ahead-of-time compiled app without built-in COM can't call reliably;
/// schtasks takes the same XML and has shipped with every Windows version.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class WindowsUpdateTask : IUpdateSchedule
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(30);
    private static readonly string Tool = Path.Combine(Environment.SystemDirectory, "schtasks.exe");

    /// <summary>The user's SID: tasks share one folder for everyone on the PC, so each user's gets its own name.</summary>
    private static string User => WindowsIdentity.GetCurrent().User?.Value ?? throw new InvalidOperationException("Windows didn't say who is signed in.");

    internal static string TaskName => $"DanStore update check {User}";

    public string? Command
    {
        get
        {
            var (code, output) = Run("/Query", "/TN", TaskName, "/XML", "ONE");
            return code == 0 ? UpdateSchedule.CommandIn(output) : null;
        }
    }

    public void Add(string exePath, string arguments)
    {
        var file = Path.Combine(Path.GetTempPath(), $"DanStore-task-{Guid.NewGuid():N}.xml");
        try
        {
            var dailyFrom = DateTime.Today.AddHours(12);
            File.WriteAllText(file, UpdateSchedule.TaskXml(exePath, arguments, User, atSignIn: true, dailyFrom), Encoding.Unicode);
            var (code, output) = Run("/Create", "/TN", TaskName, "/XML", file, "/F");
            if (code == 0) return;
            // Some PCs only let a standard user schedule by time: once a day still keeps apps up to date.
            Log.Warn($"Couldn't add the update check with a sign-in start ({output.Trim()}); adding it once a day only.");
            File.WriteAllText(file, UpdateSchedule.TaskXml(exePath, arguments, User, atSignIn: false, dailyFrom), Encoding.Unicode);
            (code, output) = Run("/Create", "/TN", TaskName, "/XML", file, "/F");
            if (code != 0) throw new InvalidOperationException(output.Trim());
        }
        finally
        {
            try { File.Delete(file); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    public void Remove()
    {
        var (code, output) = Run("/Delete", "/TN", TaskName, "/F");
        if (code != 0) throw new InvalidOperationException(output.Trim());
    }

    private static (int Code, string Output) Run(params string[] arguments)
    {
        var start = new ProcessStartInfo(Tool)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Couldn't start schtasks.exe.");
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(Wait))
        {
            try { process.Kill(); }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            throw new InvalidOperationException("Task Scheduler didn't answer in time.");
        }
        return (process.ExitCode, output.GetAwaiter().GetResult() + error.GetAwaiter().GetResult());
    }
}
#endif
