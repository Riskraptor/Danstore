using DanStore.Core.Sources.Process;

namespace DanStore.Core.Sources.Managers.Chocolatey;

/// <summary>
/// Chocolatey: the community catalogue of Windows installers. It installs
/// for everyone on the computer, so installing, updating and removing need
/// administrator rights; DanStore can't ask for them for a package manager
/// yet, so without them those jobs say so instead of failing halfway.
/// </summary>
/// <param name="isElevated">Whether DanStore runs as administrator (a test says yes or no).</param>
public sealed class ChocolateySource(IProcessRunner runner, ExecutableFinder finder, Func<bool>? isElevated = null) : CommandLineSource(runner, finder)
{
    private readonly Func<bool> _isElevated = isElevated ?? (() => Environment.IsPrivilegedProcess);

    public override string Id => "chocolatey";
    public override string Name => "Chocolatey";
    public override string About => "Thousands of Windows programs from the Chocolatey community. Installing needs administrator rights.";
    public override SourceCapabilities Capabilities =>
        SourceCapabilities.Search | SourceCapabilities.ListInstalled | SourceCapabilities.ListUpdates | SourceCapabilities.Details |
        SourceCapabilities.Install | SourceCapabilities.Update | SourceCapabilities.Uninstall | SourceCapabilities.ChooseVersion;

    protected override IReadOnlyList<string> ToolNames => ["choco"];
    protected override IReadOnlyList<string> ExtraFolders => [@"%ChocolateyInstall%\bin", @"%ProgramData%\chocolatey\bin"];
    protected override string GetItUrl => "https://chocolatey.org/install";

    /// <summary>"-y" answers every question, "--no-progress" keeps progress bars out of the log.</summary>
    private static readonly string[] Quiet = ["-y", "--no-progress"];

    public override bool RunsOn(OsKind os) => os == OsKind.Windows;

    public override async Task<IReadOnlyList<PackageInfo>> SearchAsync(string query, CancellationToken ct)
    {
        var words = SafeText.Query(query);
        if (words.Length == 0) return [];
        var result = await RunToolAsync(["search", words, "--limit-output"], ct, TimeSpan.FromSeconds(60)).ConfigureAwait(false);
        return result is null ? [] : ChocolateyOutput.Packages(result.Output, Ref).Take(40).ToList();
    }

    public override async Task<IReadOnlyList<PackageInfo>> ListInstalledAsync(CancellationToken ct)
    {
        // "--local-only" because older Chocolatey's "list" searches the catalogue.
        var result = await RunToolAsync(["list", "--local-only", "--limit-output"], ct, TimeSpan.FromSeconds(60)).ConfigureAwait(false);
        return result is null ? [] : ChocolateyOutput.Packages(result.Output, Ref);
    }

    public override async Task<IReadOnlyList<PackageUpdate>> ListUpdatesAsync(CancellationToken ct)
    {
        var result = await RunToolAsync(["outdated", "--limit-output"], ct, TimeSpan.FromSeconds(120)).ConfigureAwait(false);
        return result is null ? [] : ChocolateyOutput.Updates(result.Output, Ref);
    }

    public override async Task<PackageDetails?> GetDetailsAsync(string id, CancellationToken ct)
    {
        if (!SafeText.IsPackageId(id)) return null;
        var result = await RunToolAsync(["info", id], ct, TimeSpan.FromSeconds(40)).ConfigureAwait(false);
        return result is { Succeeded: true } ? ChocolateyOutput.Details(result.Output, id, Ref) : null;
    }

    public override Task<OperationResult> RunAsync(PackageOperation operation, IProgress<OperationProgress>? progress, CancellationToken ct) =>
        _isElevated() ? base.RunAsync(operation, progress, ct) : Task.FromResult(OperationResult.Failed(ChocolateyCodes.NeedsAdministrator));

    protected override IReadOnlyList<string> OperationArguments(PackageOperation operation)
    {
        var verb = operation.Kind switch
        {
            OperationKind.Update => "upgrade",
            OperationKind.Uninstall => "uninstall",
            _ => "install",
        };
        List<string> arguments = [verb, operation.Package.Id, .. Quiet];
        if (operation.Version is { } version && operation.Kind == OperationKind.Install) arguments.Add($"--version={version}");
        return arguments;
    }

    protected override bool IsSuccess(int exitCode, string output) => ChocolateyCodes.MeansDone(exitCode);
    protected override bool NeedsRestart(int exitCode) => ChocolateyCodes.NeedsRestart(exitCode);

    protected override string FailureMessage(PackageOperation operation, ProcessResult result) =>
        ChocolateyCodes.Describe(result.ExitCode, result.Output + result.Error, operation.DisplayName, Verb(operation.Kind)) ?? base.FailureMessage(operation, result);
}
