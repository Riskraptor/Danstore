using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace DanStore.Core.Sources.Process;

/// <summary>Runs a real program, hidden, reading what it prints as UTF-8.</summary>
public sealed class ProcessRunner : IProcessRunner
{
    public async Task<ProcessResult> RunAsync(CommandSpec command, Action<string>? onLine, CancellationToken ct)
    {
        if (StartInfo(command) is not { } info) return ProcessResult.CouldNotStart($"DanStore won't pass that text to {Path.GetFileName(command.FileName)}.");
        // Tools that colour or page their output would fill it with escape codes.
        info.Environment["NO_COLOR"] = "1";
        info.Environment["TERM"] = "dumb";
        if (command.Environment is { } extra) foreach (var (key, value) in extra) info.Environment[key] = value;

        using var process = new System.Diagnostics.Process { StartInfo = info, EnableRaisingEvents = true };
        var output = new StringBuilder();
        var error = new StringBuilder();
        process.OutputDataReceived += (_, e) => Collect(e.Data, output, onLine);
        // Some tools (cargo) print their progress on the error stream.
        process.ErrorDataReceived += (_, e) => Collect(e.Data, error, onLine);
        try
        {
            if (!process.Start()) return ProcessResult.CouldNotStart($"{command.FileName} didn't start.");
        }
        catch (Win32Exception ex)
        {
            return ProcessResult.CouldNotStart(ex.Message);
        }
        // Nothing is ever typed in: a tool that stops to ask gets an end of input and carries on or fails.
        process.StandardInput.Close();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(command.Timeout);
        // Exited, not "exited and its output closed": an installer that starts the app it
        // installed can leave that app holding the output open, and that's not the tool waiting.
        var exited = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        process.Exited += (_, _) => exited.TrySetResult();
        if (process.HasExited) exited.TrySetResult();
        try
        {
            await exited.Task.WaitAsync(timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            Stop(process);
            if (ct.IsCancellationRequested) throw;
            return new ProcessResult(-1, output.ToString(), error.ToString()) { TimedOut = true };
        }
        // The last lines of output arrive, unless something else holds it open.
        process.WaitForExit(3000);
        return new ProcessResult(process.ExitCode, output.ToString(), error.ToString());
    }

    /// <summary>
    /// How to start the command. Tools that are .cmd scripts (npm, Scoop) run
    /// through cmd.exe, which reads its line differently from every other
    /// program, so their arguments must be plain text or nothing runs.
    /// </summary>
    internal static ProcessStartInfo? StartInfo(CommandSpec command)
    {
        var info = new ProcessStartInfo
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = command.WorkingDirectory ?? "",
        };
        if (OperatingSystem.IsWindows() && IsScript(command.FileName))
        {
            if (!command.Arguments.All(SafeText.IsPlainForCmd) || command.FileName.Contains('"')) return null;
            info.FileName = Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe";
            var line = string.Join(' ', command.Arguments.Select(a => a.Contains(' ') ? $"\"{a}\"" : a));
            info.Arguments = $"/d /s /c \"\"{command.FileName}\" {line}\"";
            return info;
        }
        info.FileName = command.FileName;
        foreach (var argument in command.Arguments) info.ArgumentList.Add(argument);
        return info;
    }

    private static bool IsScript(string fileName) =>
        Path.GetExtension(fileName) is { } extension &&
        (extension.Equals(".cmd", StringComparison.OrdinalIgnoreCase) || extension.Equals(".bat", StringComparison.OrdinalIgnoreCase));

    private static void Collect(string? line, StringBuilder into, Action<string>? onLine)
    {
        if (line is null) return;
        lock (into) into.AppendLine(line);
        onLine?.Invoke(line);
    }

    private static void Stop(System.Diagnostics.Process process)
    {
        try
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
        {
            // Already gone.
        }
    }
}
