using DanStore.Core.Sources.Process;

namespace DanStore.Core.Sources.Managers.Pip;

/// <summary>
/// Python packages (pip). Every command runs as "&lt;python&gt; -m pip", so the
/// Python that is found is always the one whose packages are listed and changed.
/// Python is looked for in this order: python3 / python (Windows: python,
/// python3, py) on PATH, then the folders the Python installers use. The first
/// that answers "-m pip --version" is used; a Python without pip, or the
/// Microsoft Store's "python" placeholder, is reported as not set up.
/// Search and details come from PyPI over HTTP, because pip can't search.
/// </summary>
public sealed class PipSource(IProcessRunner runner, ExecutableFinder finder, HttpClient http, OsKind? hostOs = null) : CommandLineSource(runner, finder)
{
    private readonly PyPiClient _pypi = new(http);
    private OsKind Os => hostOs ?? HostOs.Current;

    public override string Id => "pip";
    public override string Name => "pip";
    public override string About => "Python tools and libraries from the Python Package Index.";
    public override SourceCapabilities Capabilities =>
        SourceCapabilities.Search | SourceCapabilities.ListInstalled | SourceCapabilities.ListUpdates | SourceCapabilities.Details |
        SourceCapabilities.Install | SourceCapabilities.Update | SourceCapabilities.Uninstall | SourceCapabilities.ChooseVersion | SourceCapabilities.ChooseScope;

    public override bool RunsOn(OsKind os) => true;

    protected override IReadOnlyList<string> ToolNames => Os == OsKind.Windows ? ["python", "python3", "py"] : ["python3", "python"];

    protected override IReadOnlyList<string> ExtraFolders => Os switch
    {
        OsKind.Windows => [.. new[] { "315", "314", "313", "312", "311", "310" }.SelectMany(v => new[] { $@"%LOCALAPPDATA%\Programs\Python\Python{v}", $@"%ProgramFiles%\Python{v}" })],
        OsKind.MacOS => ["/opt/homebrew/bin", "/usr/local/bin", "/Library/Frameworks/Python.framework/Versions/Current/bin", "/usr/bin"],
        _ => ["/usr/local/bin", "/usr/bin", "~/.local/bin"],
    };

    protected override IReadOnlyList<string> VersionArguments => ["-m", "pip", "--version"];
    protected override string GetItUrl => "https://www.python.org/downloads/";

    /// <summary>"pip 24.0 from /usr/lib/python3/dist-packages/pip (python 3.12)" → "24.0". Anything else means pip isn't there.</summary>
    /// <summary>Not the Microsoft Store's "python" placeholder, which only opens the Store.</summary>
    protected override bool AcceptTool(string path) => !path.Contains(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase);

    protected override string? ReadVersion(string output)
    {
        var words = output.Split([' ', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries);
        return words.Length >= 2 && words[0] == "pip" && char.IsDigit(words[1][0]) ? words[1] : null;
    }

    /// <summary>Found a program called python, but "-m pip" didn't answer as pip: no pip in it, or the Store's placeholder.</summary>
    protected override bool IsUsable(ProcessResult versionResult) => ReadVersion(versionResult.Output + versionResult.Error) is not null;
    protected override string NotUsableProblem => "pip needs Python with pip set up, and this computer doesn't have that yet.";

    /// <summary>Runs "python -m pip …", or returns null when there's no working pip.</summary>
    private async Task<ProcessResult?> PipAsync(IReadOnlyList<string> arguments, CancellationToken ct, TimeSpan? timeout = null) =>
        (await DetectAsync(ct).ConfigureAwait(false)).Found ? await RunToolAsync(["-m", "pip", .. arguments, "--disable-pip-version-check"], ct, timeout).ConfigureAwait(false) : null;

    public override async Task<IReadOnlyList<PackageInfo>> SearchAsync(string query, CancellationToken ct) =>
        // Looking up packages you can't install would only tease.
        (await DetectAsync(ct).ConfigureAwait(false)).Found ? await _pypi.SearchAsync(query, Ref, ct).ConfigureAwait(false) : [];

    public override async Task<IReadOnlyList<PackageInfo>> ListInstalledAsync(CancellationToken ct)
    {
        var result = await PipAsync(["list", "--format=json"], ct).ConfigureAwait(false);
        return result is null ? [] : PipOutput.Installed(result.Output, Ref);
    }

    public override async Task<IReadOnlyList<PackageUpdate>> ListUpdatesAsync(CancellationToken ct)
    {
        var result = await PipAsync(["list", "--outdated", "--format=json"], ct, TimeSpan.FromSeconds(120)).ConfigureAwait(false);
        if (result is null) return [];
        var updates = PipOutput.Updates(result.Output, Ref);
        // An update another package doesn't allow would break that package, so it isn't offered.
        if (await BrokenByAsync(updates.Select(u => (u.Package.Id, u.NewVersion)).ToList(), ct).ConfigureAwait(false) is not { Count: > 0 } broken) return updates;
        var held = broken.ToLookup(n => n.Package);
        foreach (var update in updates.Where(u => held.Contains(PipNeeds.Key(u.Package.Id))))
            Log.Info($"pip: {update.Package.Id} {update.NewVersion} isn't offered, because {PipNeeds.Describe(held[PipNeeds.Key(update.Package.Id)].ToList())}");
        return updates.Where(u => !held.Contains(PipNeeds.Key(u.Package.Id))).ToList();
    }

    /// <summary>The installed packages' rules these new versions would break; null when that can't be told (a Python too old or unusual to ask).</summary>
    private async Task<IReadOnlyList<PipNeed>?> BrokenByAsync(IReadOnlyList<(string Name, string Version)> versions, CancellationToken ct)
    {
        var asked = versions.Where(v => SafeText.IsPackageId(v.Name) && v.Version.Length < 64).Select(v => $"{v.Name}=={v.Version}").ToList();
        if (asked.Count == 0) return [];
        var result = await RunToolAsync(["-c", PipNeeds.Script, .. asked], ct, TimeSpan.FromSeconds(60)).ConfigureAwait(false);
        return result is { Succeeded: true } ? PipNeeds.Parse(result.Output) : null;
    }

    public override Task<PackageDetails?> GetDetailsAsync(string id, CancellationToken ct) => _pypi.DetailsAsync(id, Ref, ct);

    /// <summary>
    /// pip changes a package, and whatever it brings along, without looking at
    /// what the other installed packages allow. So it's asked first what it
    /// would change (nothing is touched), and a change that would break
    /// another package isn't made. When pip can't say (before 22.2), it runs
    /// as before and what it says afterwards about broken packages is passed on.
    /// </summary>
    public override async Task<OperationResult> RunAsync(PackageOperation operation, IProgress<OperationProgress>? progress, CancellationToken ct)
    {
        if (!(await DetectAsync(ct).ConfigureAwait(false)).Found)
            return OperationResult.Failed($"pip isn't set up on this computer, so DanStore can't {Verb(operation.Kind)} {operation.DisplayName} with it.");
        if (operation.Kind != OperationKind.Uninstall && await CheckFirstAsync(operation, progress, ct).ConfigureAwait(false) is { } settled) return settled;
        var result = await base.RunAsync(operation, progress, ct).ConfigureAwait(false);
        if (result.Succeeded && operation.Kind != OperationKind.Uninstall && PipOutput.Conflicts(result.Log ?? "") is { Count: > 0 } conflicts)
            return result with { Message = $"{result.Message} pip warns that these may not work with it: {string.Join(", ", conflicts.Take(4))}{(conflicts.Count > 4 ? "…" : "")}." };
        return result;
    }

    /// <summary>Asks pip what an install or update would change. The result when that settles it (it can't be done, or would break another package); null to go ahead.</summary>
    private async Task<OperationResult?> CheckFirstAsync(PackageOperation operation, IProgress<OperationProgress>? progress, CancellationToken ct)
    {
        // Refused with a message by the run itself.
        if (!SafeText.IsPackageId(operation.Package.Id) || (operation.Version is { } v && !SafeText.IsVersion(v))) return null;
        progress?.Report(new OperationProgress("Checking that it fits with your other Python packages…"));
        var plan = await RunToolAsync([.. OperationArguments(operation), "--dry-run", "--quiet", "--report", "-"], ct, TimeSpan.FromMinutes(5), changes: true).ConfigureAwait(false);
        // 1 is pip's "it can't be done", and trying for real ends the same way. 2 is an option this pip doesn't know.
        if (plan is { ExitCode: 1 }) return OperationResult.Failed(FailureMessage(operation, plan), plan.ExitCode, (plan.Output + plan.Error).Trim());
        if (plan is not { Succeeded: true } || PipOutput.WouldInstall(plan.Output) is not { Count: > 0 } changes) return null;

        // A package that is replaced too brings its new rules, which pip has already met.
        var replaced = changes.Select(c => PipNeeds.Key(c.Name)).ToHashSet();
        var broken = (await BrokenByAsync(changes, ct).ConfigureAwait(false))?.Where(n => !replaced.Contains(PipNeeds.Key(n.By))).ToList();
        if (broken is not { Count: > 0 }) return null;
        var why = PipNeeds.Describe(broken);
        Log.Info($"pip: {operation.Package.Id} was left alone, because {why}");
        return operation.Kind == OperationKind.Update
            ? OperationResult.Done($"{operation.DisplayName} stays as it is: the new version would break other Python packages ({why}).") with { NothingChanged = true }
            : OperationResult.Failed($"{operation.DisplayName} wasn't installed, because it would break other Python packages ({why}).");
    }

    /// <summary>pip writes its report in UTF-8, whatever this computer's own encoding is.</summary>
    protected override IReadOnlyDictionary<string, string> ToolEnvironment { get; } = new Dictionary<string, string> { ["PYTHONIOENCODING"] = "utf-8" };

    /// <summary>
    /// A new install goes to the user's own folder ("--user") unless the person
    /// chose "for everyone": it needs no administrator rights and leaves the
    /// system's Python alone. An update has no flag unless asked, so pip upgrades
    /// the copy that is already there (and falls back to the user's folder by
    /// itself when it can't write to the system one). An uninstall never takes it.
    /// </summary>
    protected override IReadOnlyList<string> OperationArguments(PackageOperation operation)
    {
        var id = operation.Package.Id;
        var requirement = operation.Version is { } version ? $"{id}=={version}" : id;
        string[] quiet = ["--no-input", "--no-color", "--disable-pip-version-check"];
        return operation.Kind switch
        {
            OperationKind.Uninstall => ["-m", "pip", "uninstall", id, "--yes", .. quiet],
            OperationKind.Update => ["-m", "pip", "install", "--upgrade", requirement, .. quiet, .. operation.Scope == InstallScope.User ? new[] { "--user" } : []],
            _ => ["-m", "pip", "install", requirement, .. quiet, .. operation.Scope == InstallScope.Machine ? [] : new[] { "--user" }],
        };
    }

    protected override string FailureMessage(PackageOperation operation, ProcessResult result) =>
        PipErrors.Describe(result.Output + result.Error, operation.DisplayName) ?? base.FailureMessage(operation, result);
}
