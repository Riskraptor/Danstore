namespace DanStore.Core.Sources.Process;

/// <summary>A program to run and how. Arguments are passed one by one, never joined into a shell line.</summary>
public sealed record CommandSpec(string FileName, IReadOnlyList<string> Arguments)
{
    /// <summary>Stopped after this long (a hung tool must not hold the queue for ever).</summary>
    public TimeSpan Timeout { get; init; } = TimeSpan.FromMinutes(2);
    public string? WorkingDirectory { get; init; }
    /// <summary>Extra environment variables, on top of DanStore's own.</summary>
    public IReadOnlyDictionary<string, string>? Environment { get; init; }

    /// <summary>The command for the log; a script or list passed as one long argument is cut short.</summary>
    public override string ToString()
    {
        var line = $"{System.IO.Path.GetFileName(FileName)} {string.Join(' ', Arguments)}".ReplaceLineEndings(" ");
        return line.Length > 300 ? line[..300] + "…" : line;
    }
}

/// <summary>What a program printed and how it ended.</summary>
public sealed record ProcessResult(int ExitCode, string Output, string Error)
{
    public bool Succeeded => ExitCode == 0;
    /// <summary>Stopped because it ran past its time.</summary>
    public bool TimedOut { get; init; }
    /// <summary>The program couldn't be started (not found, blocked).</summary>
    public bool NotStarted { get; init; }

    public static ProcessResult CouldNotStart(string why) => new(-1, "", why) { NotStarted = true };
}

/// <summary>Runs command-line tools. Tests use a fake that answers from recorded output.</summary>
public interface IProcessRunner
{
    /// <param name="onLine">Called with each line as the tool prints it, for progress.</param>
    Task<ProcessResult> RunAsync(CommandSpec command, Action<string>? onLine, CancellationToken ct);
}
