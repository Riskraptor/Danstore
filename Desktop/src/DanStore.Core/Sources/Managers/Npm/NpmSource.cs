using DanStore.Core.Sources.Process;

namespace DanStore.Core.Sources.Managers.Npm;

/// <summary>
/// npm, Node's package manager. Only global packages (command-line tools
/// like typescript, @angular/cli) are managed: they're what a person installs
/// as an app, while project packages belong to their projects.
/// </summary>
public sealed class NpmSource(IProcessRunner runner, ExecutableFinder finder, OsKind? hostOs = null) : CommandLineSource(runner, finder)
{
    private OsKind Os => hostOs ?? HostOs.Current;

    public override string Id => "npm";
    public override string Name => "npm";
    public override string About => "Command-line tools and libraries from the npm registry (Node.js).";
    public override SourceCapabilities Capabilities =>
        SourceCapabilities.Search | SourceCapabilities.ListInstalled | SourceCapabilities.ListUpdates | SourceCapabilities.Details |
        SourceCapabilities.Install | SourceCapabilities.Update | SourceCapabilities.Uninstall | SourceCapabilities.ChooseVersion;

    public override bool RunsOn(OsKind os) => true;

    /// <summary>On Windows npm is a script, npm.cmd (ProcessRunner runs it through cmd.exe); elsewhere it's a plain program.</summary>
    protected override IReadOnlyList<string> ToolNames => Os == OsKind.Windows ? ["npm.cmd"] : ["npm"];

    /// <summary>Where Node's installers put npm, for when PATH doesn't have it yet (a fresh install, a GUI-launched app on macOS).</summary>
    protected override IReadOnlyList<string> ExtraFolders => Os switch
    {
        OsKind.Windows => [@"%ProgramFiles%\nodejs", @"%APPDATA%\npm"],
        OsKind.MacOS => ["/opt/homebrew/bin", "/usr/local/bin", "~/.volta/bin"],
        _ => ["/usr/local/bin", "/usr/bin", "~/.volta/bin"],
    };

    protected override string GetItUrl => "https://nodejs.org/en/download";

    /// <summary>No update notices, funding or audit chatter in the output, and no waiting on them.</summary>
    protected override IReadOnlyDictionary<string, string>? ToolEnvironment { get; } = new Dictionary<string, string>
    {
        ["npm_config_update_notifier"] = "false",
        ["npm_config_fund"] = "false",
        ["npm_config_audit"] = "false",
    };

    public override async Task<IReadOnlyList<PackageInfo>> SearchAsync(string query, CancellationToken ct)
    {
        // A word that starts with "-" would be read by npm as an option.
        var words = SafeText.Query(query).Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w => w.TrimStart('-')).Where(w => w.Length > 0).ToList();
        if (words.Count == 0) return [];
        var result = await RunToolAsync(["search", .. words, "--json", "--searchlimit=25"], ct, TimeSpan.FromSeconds(40)).ConfigureAwait(false);
        return result is null ? [] : NpmOutput.Search(result.Output, Ref);
    }

    public override async Task<IReadOnlyList<PackageInfo>> ListInstalledAsync(CancellationToken ct)
    {
        // npm exits 1 when it finds a problem in the tree but still prints the list, so the exit code isn't checked.
        var result = await RunToolAsync(["ls", "-g", "--json", "--depth=0"], ct).ConfigureAwait(false);
        return result is null ? [] : NpmOutput.Installed(result.Output, Ref);
    }

    public override async Task<IReadOnlyList<PackageUpdate>> ListUpdatesAsync(CancellationToken ct)
    {
        // npm exits 1 when something is outdated, so that's normal here too.
        var result = await RunToolAsync(["outdated", "-g", "--json"], ct, TimeSpan.FromSeconds(90)).ConfigureAwait(false);
        return result is null ? [] : NpmOutput.Updates(result.Output, Ref);
    }

    public override async Task<PackageDetails?> GetDetailsAsync(string id, CancellationToken ct)
    {
        if (!SafeText.IsPackageId(id)) return null;
        var result = await RunToolAsync(["view", id, .. NpmOutput.ViewFields, "--json"], ct, TimeSpan.FromSeconds(40)).ConfigureAwait(false);
        return result is { Succeeded: true } ? NpmOutput.Details(result.Output, Ref) : null;
    }

    protected override IReadOnlyList<string> OperationArguments(PackageOperation operation) => operation.Kind switch
    {
        OperationKind.Uninstall => ["uninstall", "-g", operation.Package.Id],
        // An update installs the newest version over the old one.
        OperationKind.Update => ["install", "-g", $"{operation.Package.Id}@{operation.Version ?? "latest"}"],
        _ => ["install", "-g", operation.Version is { } version ? $"{operation.Package.Id}@{version}" : operation.Package.Id],
    };

    protected override string FailureMessage(PackageOperation operation, ProcessResult result) =>
        NpmErrors.Describe(result.Output + result.Error, operation.DisplayName) ?? base.FailureMessage(operation, result);
}
