using DanStore.Core.Sources.Process;

namespace DanStore.Core.Sources;

/// <summary>
/// A source that works by running a package manager's own command-line tool
/// (winget, scoop, brew, npm…). Subclasses say which tool, which arguments
/// for each job, and how to read what it prints; this class finds the tool,
/// runs it safely and turns the outcome into plain words.
/// </summary>
public abstract class CommandLineSource(IProcessRunner runner, ExecutableFinder finder) : PackageSource
{
    private SourceStatus? _status;
    private string? _tool;

    /// <summary>The tool's names, most likely first ("winget"; "pip3", "pip").</summary>
    protected abstract IReadOnlyList<string> ToolNames { get; }
    /// <summary>Folders the tool installs itself to, which PATH may miss until the next sign-in.</summary>
    protected virtual IReadOnlyList<string> ExtraFolders => [];
    /// <summary>The arguments that print the tool's version.</summary>
    protected virtual IReadOnlyList<string> VersionArguments => ["--version"];
    /// <summary>Where people learn how to install the tool.</summary>
    protected abstract string GetItUrl { get; }

    /// <summary>The arguments for an install, update or uninstall.</summary>
    protected abstract IReadOnlyList<string> OperationArguments(PackageOperation operation);
    /// <summary>Plain words for why this operation can't run now (it needs administrator rights, say), checked before anything runs; null when it can.</summary>
    protected virtual string? CannotRunReason(PackageOperation operation) => null;

    /// <summary>Why this can't run now, for the app to say up front (Update all leaves it out).</summary>
    public override string? WhyNot(PackageOperation operation) => CannotRunReason(operation);
    /// <summary>How long an install may take before it's stopped.</summary>
    protected virtual TimeSpan OperationTimeout => TimeSpan.FromMinutes(30);
    /// <summary>Whether the run worked: exit code 0 by default; some tools also succeed with "already installed" codes, or fail while exiting 0.</summary>
    protected virtual bool IsSuccess(ProcessResult result) => result.ExitCode == 0;
    /// <summary>Exit codes that mean it worked but takes effect after a restart.</summary>
    protected virtual bool NeedsRestart(int exitCode) => false;

    public override async Task<SourceStatus> DetectAsync(CancellationToken ct)
    {
        if (_status is { } known) return known;
        var tool = finder.Find(ToolNames, ExtraFolders, AcceptTool);
        if (tool is null) return _status = SourceStatus.Missing($"{Name} isn't installed on this computer.", GetItUrl);
        var result = await runner.RunAsync(new CommandSpec(tool, VersionArguments) { Timeout = TimeSpan.FromSeconds(20) }, null, ct).ConfigureAwait(false);
        // Not kept: a tool that was busy (winget while App Installer updates) is asked again next time.
        if (result.NotStarted || result.TimedOut) return SourceStatus.Missing($"{Name} is installed but didn't answer. Try again in a moment.", GetItUrl);
        if (!IsUsable(result)) return _status = SourceStatus.Missing(NotUsableProblem, GetItUrl);
        _tool = tool;
        return _status = new SourceStatus { Found = true, Path = tool, Version = ReadVersion(result.Output + result.Error) };
    }

    /// <summary>Whether the tool that answered can do the job (a Python without pip answers, but can't).</summary>
    protected virtual bool IsUsable(ProcessResult versionResult) => true;
    /// <summary>Plain words for a tool that answered but can't do the job.</summary>
    protected virtual string NotUsableProblem => $"{Name} is installed but isn't set up to install apps.";

    /// <summary>Forgets what DetectAsync found, after the person installs or removes the tool.</summary>
    public override void Recheck() => (_status, _tool) = (null, null);

    /// <summary>Whether a file found on PATH is really the tool (not, say, the Store's "python" placeholder).</summary>
    protected virtual bool AcceptTool(string path) => true;

    /// <summary>The version number in the tool's --version output.</summary>
    protected virtual string? ReadVersion(string output)
    {
        foreach (var word in output.Split([' ', '\n', '\r', '\t', ','], StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = word.TrimStart('v', 'V');
            if (candidate.Length > 0 && char.IsDigit(candidate[0]) && candidate.Contains('.')) return candidate;
        }
        return null;
    }

    /// <summary>
    /// The tool can't run twice at once (winget's local index and Scoop's
    /// buckets break when two commands use them together), so its runs take
    /// turns: installs with installs, lookups with lookups. A lookup doesn't
    /// wait for an install, or a search would wait for a whole Update all.
    /// </summary>
    protected virtual bool OneAtATime => false;
    private readonly SemaphoreSlim _lookupTurn = new(1, 1);
    private readonly SemaphoreSlim _changeTurn = new(1, 1);

    /// <summary>Runs the tool (after finding it), or returns null when it isn't here.</summary>
    /// <param name="changes">An install, update or uninstall, rather than a lookup.</param>
    protected async Task<ProcessResult?> RunToolAsync(IReadOnlyList<string> arguments, CancellationToken ct, TimeSpan? timeout = null, Action<string>? onLine = null, bool changes = false)
    {
        if (_tool is null && !(await DetectAsync(ct).ConfigureAwait(false)).Found) return null;
        var spec = new CommandSpec(_tool!, arguments) { Timeout = timeout ?? TimeSpan.FromSeconds(60), Environment = ToolEnvironment };
        var turn = changes ? _changeTurn : _lookupTurn;
        if (OneAtATime) await turn.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var result = await runner.RunAsync(spec, onLine, ct).ConfigureAwait(false);
            if (!result.Succeeded) Log.Info($"{Name}: \"{spec}\" ended with {result.ExitCode}{(result.TimedOut ? " (timed out)" : "")}");
            return result;
        }
        finally
        {
            if (OneAtATime) turn.Release();
        }
    }

    /// <summary>Environment variables the tool needs to behave (no prompts, no colours).</summary>
    protected virtual IReadOnlyDictionary<string, string>? ToolEnvironment => null;

    public override async Task<OperationResult> RunAsync(PackageOperation operation, IProgress<OperationProgress>? progress, CancellationToken ct)
    {
        var verb = Verb(operation.Kind);
        if (!SafeText.IsPackageId(operation.Package.Id) || (operation.Version is { } v && !SafeText.IsVersion(v)))
        {
            return OperationResult.Failed($"DanStore won't {verb} \"{operation.Package.Id}\": the name has characters a package can't have.");
        }
        if (CannotRunReason(operation) is { } reason) return OperationResult.Failed(reason);
        progress?.Report(new OperationProgress($"{Doing(operation.Kind)} with {Name}…"));
        var result = await RunToolAsync(OperationArguments(operation), ct, OperationTimeout, line => Progress(line, progress), changes: true).ConfigureAwait(false);
        if (result is null) return OperationResult.Failed($"{Name} isn't installed on this computer, so DanStore can't {verb} {operation.DisplayName} with it.");
        var log = (result.Output + result.Error).Trim();
        if (result.TimedOut) return OperationResult.Failed($"{Name} took too long to {verb} {operation.DisplayName}, so DanStore stopped it.", null, log);
        if (IsSuccess(result))
        {
            var restart = NeedsRestart(result.ExitCode);
            var message = restart ? $"{Finished(operation)} Restart your computer to finish." : Finished(operation);
            return OperationResult.Done(message, log) with { NeedsRestart = restart, ExitCode = result.ExitCode };
        }
        return OperationResult.Failed(FailureMessage(operation, result), result.ExitCode, log);
    }

    /// <summary>A line of the tool's output as progress (a percentage when it prints one).</summary>
    protected virtual void Progress(string line, IProgress<OperationProgress>? progress)
    {
        if (progress is null || string.IsNullOrWhiteSpace(line)) return;
        progress.Report(new OperationProgress(line.Trim(), ProgressParsing.Percent(line)));
    }

    protected virtual string Finished(PackageOperation operation) => operation.Kind switch
    {
        OperationKind.Uninstall => $"{operation.DisplayName} was uninstalled.",
        OperationKind.Update => $"{operation.DisplayName} was updated.",
        _ => $"{operation.DisplayName} was installed.",
    };

    /// <summary>Plain words for a failed run; subclasses know their tool's exit codes.</summary>
    protected virtual string FailureMessage(PackageOperation operation, ProcessResult result) =>
        $"{Name} couldn't {Verb(operation.Kind)} {operation.DisplayName}. Details has what it said.";

    private static string Doing(OperationKind kind) => kind switch
    {
        OperationKind.Update => "Updating",
        OperationKind.Uninstall => "Uninstalling",
        _ => "Installing",
    };
}
