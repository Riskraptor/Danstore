using DanStore.Core.Sources.Process;

namespace DanStore.Core.Sources.Managers.Scoop;

/// <summary>
/// Scoop: command-line apps and portable programs from "buckets" (lists of
/// apps), installed for one person without asking for administrator rights.
/// Ids are "bucket/app" ("extras/vlc"); Scoop's own commands for updating
/// and removing take just the app name.
/// </summary>
public sealed class ScoopSource(IProcessRunner runner, ExecutableFinder finder) : CommandLineSource(runner, finder)
{
    public override string Id => "scoop";
    public override string Name => "Scoop";
    public override string About => "Portable programs and developer tools, installed without administrator rights.";
    public override SourceCapabilities Capabilities =>
        SourceCapabilities.Search | SourceCapabilities.ListInstalled | SourceCapabilities.ListUpdates | SourceCapabilities.Details |
        SourceCapabilities.Install | SourceCapabilities.Update | SourceCapabilities.Uninstall | SourceCapabilities.ChooseScope;

    /// <summary>The "scoop.cmd" shim; its arguments go through cmd.exe, so ProcessRunner only lets plain text pass.</summary>
    protected override IReadOnlyList<string> ToolNames => ["scoop.cmd"];
    protected override IReadOnlyList<string> ExtraFolders => [@"%USERPROFILE%\scoop\shims", @"%SCOOP%\shims", @"%ProgramData%\scoop\shims"];
    protected override string GetItUrl => "https://scoop.sh/";

    public override bool RunsOn(OsKind os) => os == OsKind.Windows;

    /// <summary>Scoop updates its buckets with git before an install, and two runs at once corrupt them.</summary>
    protected override bool OneAtATime => true;

    public override async Task<IReadOnlyList<PackageInfo>> SearchAsync(string query, CancellationToken ct)
    {
        var words = SafeText.Query(query);
        if (words.Length == 0) return [];
        var result = await RunToolAsync(["search", words], ct, TimeSpan.FromSeconds(60)).ConfigureAwait(false);
        return result is null ? [] : ScoopOutput.Search(result.Output, Ref).Take(40).ToList();
    }

    public override async Task<IReadOnlyList<PackageInfo>> ListInstalledAsync(CancellationToken ct)
    {
        var result = await RunToolAsync(["list"], ct, TimeSpan.FromSeconds(60)).ConfigureAwait(false);
        return result is null ? [] : ScoopOutput.Installed(result.Output, Ref);
    }

    public override async Task<IReadOnlyList<PackageUpdate>> ListUpdatesAsync(CancellationToken ct)
    {
        var result = await RunToolAsync(["status"], ct, TimeSpan.FromSeconds(120)).ConfigureAwait(false);
        return result is null ? [] : ScoopOutput.Updates(result.Output, Ref);
    }

    public override async Task<PackageDetails?> GetDetailsAsync(string id, CancellationToken ct)
    {
        if (!SafeText.IsPackageId(id)) return null;
        var result = await RunToolAsync(["cat", id], ct, TimeSpan.FromSeconds(30)).ConfigureAwait(false);
        return result is { Succeeded: true } ? ScoopOutput.Details(result.Output, id, Ref) : null;
    }

    protected override IReadOnlyList<string> OperationArguments(PackageOperation operation)
    {
        var id = operation.Package.Id;
        var app = id[(id.LastIndexOf('/') + 1)..];
        List<string> arguments = operation.Kind switch
        {
            // "--no-update-scoop": the install shouldn't stop to update Scoop itself first.
            OperationKind.Install => ["install", operation.Version is { } v ? $"{id}@{v}" : id, "--no-update-scoop"],
            OperationKind.Update => ["update", app],
            _ => ["uninstall", app],
        };
        if (operation.Scope == InstallScope.Machine) arguments.Add("--global");
        return arguments;
    }

    /// <summary>Scoop often exits 0 after an error, so what it printed counts too.</summary>
    protected override bool IsSuccess(ProcessResult result) => result.ExitCode == 0 && !ScoopFailures.PrintedError(result.Output + result.Error);

    protected override string FailureMessage(PackageOperation operation, ProcessResult result) =>
        ScoopFailures.Describe(result.Output + result.Error, operation.DisplayName, Verb(operation.Kind)) ?? base.FailureMessage(operation, result);
}
