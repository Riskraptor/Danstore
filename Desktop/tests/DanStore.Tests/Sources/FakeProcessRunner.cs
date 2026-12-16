using System.Collections.Concurrent;
using DanStore.Core.Sources;
using DanStore.Core.Sources.Process;

namespace DanStore.Tests.Sources;

/// <summary>
/// Answers commands from recorded output, as a package manager printed it,
/// and remembers every command it was asked to run.
/// </summary>
internal sealed class FakeProcessRunner : IProcessRunner
{
    private readonly List<(Func<CommandSpec, bool> Match, Func<CommandSpec, ProcessResult> Answer)> _answers = [];

    public ConcurrentQueue<CommandSpec> Ran { get; } = new();

    /// <summary>Answers any command whose arguments start with these words.</summary>
    public FakeProcessRunner On(string startOfArguments, string output, int exitCode = 0, string error = "")
    {
        var words = startOfArguments.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        _answers.Add((c => c.Arguments.Take(words.Length).SequenceEqual(words, StringComparer.OrdinalIgnoreCase), _ => new ProcessResult(exitCode, output, error)));
        return this;
    }

    public FakeProcessRunner On(Func<CommandSpec, bool> match, ProcessResult result)
    {
        _answers.Add((match, _ => result));
        return this;
    }

    public IReadOnlyList<string> Commands => Ran.Select(c => string.Join(' ', c.Arguments)).ToList();

    public Task<ProcessResult> RunAsync(CommandSpec command, Action<string>? onLine, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        Ran.Enqueue(command);
        // The last matching answer wins, so a test can override a default.
        for (var i = _answers.Count - 1; i >= 0; i--)
        {
            if (!_answers[i].Match(command)) continue;
            var result = _answers[i].Answer(command);
            if (onLine is not null) foreach (var line in result.Output.Split('\n')) onLine(line.TrimEnd('\r'));
            return Task.FromResult(result);
        }
        return Task.FromResult(new ProcessResult(1, "", $"no answer recorded for: {command}"));
    }

    /// <summary>A finder that "finds" exactly these tools, in a pretend folder.</summary>
    public static ExecutableFinder FinderWith(OsKind os, params string[] tools)
    {
        var folder = os == OsKind.Windows ? @"C:\tools" : "/usr/bin";
        var separator = os == OsKind.Windows ? @"\" : "/";
        var files = tools.Select(t => folder + separator + t).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return new ExecutableFinder(os, name => name == "PATH" ? folder : null, files.Contains);
    }
}
