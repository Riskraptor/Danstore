using DanStore.Core.Sources.Process;

namespace DanStore.Core.Sources.Managers.Winget;

/// <summary>
/// winget, the Windows Package Manager: the community repository of
/// installers (about 10,000 apps). Store apps stay with DanStore's own
/// Microsoft Store source, so every command here keeps to "--source winget".
/// </summary>
public sealed class WingetSource(IProcessRunner runner, ExecutableFinder finder) : CommandLineSource(runner, finder)
{
    public override string Id => "winget";
    public override string Name => "winget";
    public override string About => "Thousands of desktop programs from the Windows Package Manager community.";
    public override SourceCapabilities Capabilities =>
        SourceCapabilities.Search | SourceCapabilities.ListInstalled | SourceCapabilities.ListUpdates | SourceCapabilities.Details |
        SourceCapabilities.Install | SourceCapabilities.Update | SourceCapabilities.Uninstall | SourceCapabilities.ChooseVersion | SourceCapabilities.ChooseScope;

    protected override IReadOnlyList<string> ToolNames => ["winget"];
    protected override IReadOnlyList<string> ExtraFolders => [@"%LOCALAPPDATA%\Microsoft\WindowsApps"];
    protected override string GetItUrl => "https://learn.microsoft.com/windows/package-manager/winget/";

    /// <summary>Said on every call, so winget never stops to ask (there's nobody to answer).</summary>
    private static readonly string[] Quiet = ["--source", "winget", "--accept-source-agreements", "--disable-interactivity"];

    public override bool RunsOn(OsKind os) => os == OsKind.Windows;

    /// <summary>winget's local index isn't safe with two commands at once.</summary>
    protected override bool OneAtATime => true;

    public override async Task<IReadOnlyList<PackageInfo>> SearchAsync(string query, CancellationToken ct)
    {
        var words = SafeText.Query(query);
        if (words.Length == 0) return [];
        var result = await RunToolAsync(["search", "--query", words, "--count", "40", .. Quiet], ct, TimeSpan.FromSeconds(40)).ConfigureAwait(false);
        return result is null ? [] : WingetOutput.Packages(result.Output, Ref);
    }

    public override async Task<IReadOnlyList<PackageInfo>> ListInstalledAsync(CancellationToken ct)
    {
        var result = await RunToolAsync(["list", .. Quiet], ct, TimeSpan.FromSeconds(60)).ConfigureAwait(false);
        return result is null ? [] : WingetOutput.Packages(result.Output, Ref);
    }

    public override async Task<IReadOnlyList<PackageUpdate>> ListUpdatesAsync(CancellationToken ct)
    {
        var result = await RunToolAsync(["upgrade", .. Quiet], ct, TimeSpan.FromSeconds(90)).ConfigureAwait(false);
        return result is null ? [] : WingetOutput.Updates(result.Output, Ref);
    }

    public override async Task<PackageDetails?> GetDetailsAsync(string id, CancellationToken ct)
    {
        if (!SafeText.IsPackageId(id)) return null;
        var result = await RunToolAsync(["show", "--id", id, "--exact", .. Quiet], ct, TimeSpan.FromSeconds(40)).ConfigureAwait(false);
        return result is { Succeeded: true } ? WingetOutput.Details(result.Output, Ref) : null;
    }

    protected override IReadOnlyList<string> OperationArguments(PackageOperation operation)
    {
        var verb = operation.Kind switch
        {
            OperationKind.Update => "upgrade",
            OperationKind.Uninstall => "uninstall",
            _ => "install",
        };
        List<string> arguments = [verb, "--id", operation.Package.Id, "--exact", "--silent", .. Quiet];
        if (operation.Kind != OperationKind.Uninstall) arguments.Add("--accept-package-agreements");
        if (operation.Version is { } version && operation.Kind == OperationKind.Install) arguments.AddRange(["--version", version]);
        if (operation.Scope != InstallScope.Default && operation.Kind == OperationKind.Install) arguments.AddRange(["--scope", operation.Scope == InstallScope.Machine ? "machine" : "user"]);
        return arguments;
    }

    protected override bool IsSuccess(ProcessResult result) => result.ExitCode == 0 || WingetCodes.MeansDone(result.ExitCode);
    protected override bool NeedsRestart(int exitCode) => WingetCodes.NeedsRestart(exitCode);

    protected override string FailureMessage(PackageOperation operation, ProcessResult result) =>
        WingetCodes.Describe(result.ExitCode, operation.DisplayName, operation.Kind, result.Output) ?? base.FailureMessage(operation, result);

    /// <summary>
    /// An update winget lists but can't install here (another installer
    /// type, scope or processor) ends "done" with nothing changed: it's said
    /// as such, and the app doesn't offer the same update again and again.
    /// </summary>
    public override async Task<OperationResult> RunAsync(PackageOperation operation, IProgress<OperationProgress>? progress, CancellationToken ct)
    {
        var result = await base.RunAsync(operation, progress, ct).ConfigureAwait(false);
        if (operation.Kind == OperationKind.Update && result is { Succeeded: true, ExitCode: { } code } && WingetCodes.MeansNoUpdateHere(code))
            return result with { Message = $"winget has no newer version of {operation.DisplayName} that installs on this PC.", NothingChanged = true };
        return result;
    }
}
