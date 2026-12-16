using DanStore.Core.Sources.Process;

namespace DanStore.Core.Sources.Managers.Flatpak;

/// <summary>
/// Flatpak, the sandboxed desktop apps of Linux (VLC, Firefox, GIMP…), by
/// default from Flathub. Apps are named by their id: "org.videolan.VLC".
///
/// Apps install for the current user (--user) unless the person asks for
/// everyone (Machine). A user installation needs no administrator password,
/// which DanStore has no way to ask for, so it's the choice that just works.
/// The one remote is Flathub; it's added to the user's Flatpak when missing,
/// because a fresh user installation starts with no remotes at all.
/// </summary>
public sealed class FlatpakSource(IProcessRunner runner, ExecutableFinder finder) : CommandLineSource(runner, finder)
{
    /// <summary>The remote apps come from, and where to add it from if this Flatpak doesn't have it.</summary>
    private const string Remote = "flathub";
    private const string RemoteFile = "https://dl.flathub.org/repo/flathub.flatpakrepo";

    public override string Id => "flatpak";
    public override string Name => "Flatpak";
    public override string About => "Sandboxed desktop apps for Linux, mostly from Flathub.";
    public override SourceCapabilities Capabilities =>
        SourceCapabilities.Search | SourceCapabilities.ListInstalled | SourceCapabilities.ListUpdates | SourceCapabilities.Details |
        SourceCapabilities.Install | SourceCapabilities.Update | SourceCapabilities.Uninstall | SourceCapabilities.ChooseScope;

    protected override IReadOnlyList<string> ToolNames => ["flatpak"];
    protected override IReadOnlyList<string> ExtraFolders => ["/usr/bin", "/usr/local/bin", "/var/lib/flatpak/exports/bin"];
    protected override string GetItUrl => "https://flatpak.org/setup/";

    public override bool RunsOn(OsKind os) => os == OsKind.Linux;

    /// <summary>English output whatever the person's language: the labels in "remote-info" are read by name.</summary>
    protected override IReadOnlyDictionary<string, string>? ToolEnvironment { get; } = new Dictionary<string, string>
    {
        ["LANG"] = "C",
        ["LC_ALL"] = "C",
    };

    private const string ListColumns = "--columns=name,application,version,origin,installation";

    public override async Task<IReadOnlyList<PackageInfo>> SearchAsync(string query, CancellationToken ct)
    {
        var words = FlatpakOutput.SearchWords(query);
        if (words.Length == 0) return [];
        var result = await RunToolAsync(["search", "--columns=name,application,version,remotes", words], ct, TimeSpan.FromSeconds(40)).ConfigureAwait(false);
        return result is null ? [] : FlatpakOutput.Search(result.Output, Ref);
    }

    public override async Task<IReadOnlyList<PackageInfo>> ListInstalledAsync(CancellationToken ct)
    {
        var result = await RunToolAsync(["list", "--app", ListColumns], ct, TimeSpan.FromSeconds(40)).ConfigureAwait(false);
        return result is { Succeeded: true } ? FlatpakOutput.Installed(result.Output, Ref) : [];
    }

    public override async Task<IReadOnlyList<PackageUpdate>> ListUpdatesAsync(CancellationToken ct)
    {
        var installed = await ListInstalledAsync(ct).ConfigureAwait(false);
        if (installed.Count == 0) return [];
        var result = await RunToolAsync(["remote-ls", "--updates", "--app", "--columns=name,application,version,origin"], ct, TimeSpan.FromSeconds(90)).ConfigureAwait(false);
        return result is { Succeeded: true } ? FlatpakOutput.Updates(result.Output, installed, Ref) : [];
    }

    public override async Task<PackageDetails?> GetDetailsAsync(string id, CancellationToken ct)
    {
        if (!SafeText.IsPackageId(id)) return null;
        var result = await RunToolAsync(["remote-info", Remote, id], ct, TimeSpan.FromSeconds(40)).ConfigureAwait(false);
        // Not on Flathub (an app from another remote): its own record on this computer still tells the story.
        if (result is { Succeeded: false }) result = await RunToolAsync(["info", id], ct, TimeSpan.FromSeconds(20)).ConfigureAwait(false);
        return result is { Succeeded: true } ? FlatpakOutput.Details(result.Output, Ref) : null;
    }

    protected override IReadOnlyList<string> OperationArguments(PackageOperation operation) => operation.Kind switch
    {
        // A new install says where it goes (the user's own, unless "everyone" was chosen) and where from.
        OperationKind.Install => ["install", ScopeFlag(operation.Scope) ?? "--user", "-y", "--noninteractive", Remote, operation.Package.Id],
        OperationKind.Update => WithScope(["update", "-y", "--noninteractive"], operation),
        _ => WithScope(["uninstall", "-y", "--noninteractive"], operation),
    };

    /// <summary>For an update or removal the app is wherever it already is, unless the person named a place.</summary>
    private static IReadOnlyList<string> WithScope(string[] start, PackageOperation operation) =>
        [.. start, .. (ScopeFlag(operation.Scope) is { } flag ? new[] { flag } : []), operation.Package.Id];

    private static string? ScopeFlag(InstallScope scope) => scope switch
    {
        InstallScope.User => "--user",
        InstallScope.Machine => "--system",
        _ => null,
    };

    /// <summary>Before an install, make sure Flathub is there: a fresh user installation has no remotes.</summary>
    public override async Task<OperationResult> RunAsync(PackageOperation operation, IProgress<OperationProgress>? progress, CancellationToken ct)
    {
        if (operation.Kind == OperationKind.Install && SafeText.IsPackageId(operation.Package.Id))
        {
            // If this fails (no network yet) the install says why; nothing to report twice.
            await RunToolAsync(["remote-add", ScopeFlag(operation.Scope) ?? "--user", "--if-not-exists", Remote, RemoteFile], ct, TimeSpan.FromMinutes(1)).ConfigureAwait(false);
        }
        return await base.RunAsync(operation, progress, ct).ConfigureAwait(false);
    }

    /// <summary>Installing an app that is already there is done, though flatpak exits 1 and says so on its error stream.</summary>
    protected override bool IsSuccess(ProcessResult result) =>
        result.ExitCode == 0 || (result.Output + result.Error).Contains("already installed", StringComparison.OrdinalIgnoreCase);

    protected override string FailureMessage(PackageOperation operation, ProcessResult result) =>
        FlatpakMessages.Describe(result.Error + result.Output, operation.DisplayName) ?? base.FailureMessage(operation, result);
}
