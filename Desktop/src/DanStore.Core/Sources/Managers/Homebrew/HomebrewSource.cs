using DanStore.Core.Sources.Process;

namespace DanStore.Core.Sources.Managers.Homebrew;

/// <summary>
/// Homebrew, "the missing package manager" for macOS and Linux: formulae
/// (command-line tools and libraries, both systems) and casks (whole apps,
/// macOS only). Package ids tell the two apart, see <see cref="HomebrewIds"/>.
/// Lists come from Homebrew's JSON output so nothing depends on column layouts.
/// </summary>
/// <param name="os">Which system this is. Casks exist only on macOS, so on Linux they aren't searched for.</param>
public sealed class HomebrewSource(IProcessRunner runner, ExecutableFinder finder, OsKind? os = null) : CommandLineSource(runner, finder)
{
    private readonly OsKind _os = os ?? HostOs.Current;
    private DateTime _indexRefreshed = DateTime.MinValue;

    public override string Id => "homebrew";
    public override string Name => "Homebrew";
    public override string About => "Command-line tools and libraries on Mac and Linux, and apps on Mac, from Homebrew.";
    public override SourceCapabilities Capabilities =>
        SourceCapabilities.Search | SourceCapabilities.ListInstalled | SourceCapabilities.ListUpdates | SourceCapabilities.Details |
        SourceCapabilities.Install | SourceCapabilities.Update | SourceCapabilities.Uninstall;

    protected override IReadOnlyList<string> ToolNames => ["brew"];
    protected override IReadOnlyList<string> ExtraFolders => ["/opt/homebrew/bin", "/usr/local/bin", "/home/linuxbrew/.linuxbrew/bin", "~/.linuxbrew/bin"];
    protected override string GetItUrl => "https://brew.sh/";

    public override bool RunsOn(OsKind system) => system is OsKind.MacOS or OsKind.Linux;

    /// <summary>brew keeps one lock for its whole Cellar: two installs at once fail.</summary>
    protected override bool OneAtATime => true;

    /// <summary>
    /// No hidden update before every command (it can take minutes), no hints
    /// printed, and no questions asked: nobody is at a terminal to answer.
    /// </summary>
    protected override IReadOnlyDictionary<string, string>? ToolEnvironment { get; } = new Dictionary<string, string>
    {
        ["HOMEBREW_NO_AUTO_UPDATE"] = "1",
        ["HOMEBREW_NO_ENV_HINTS"] = "1",
        ["NONINTERACTIVE"] = "1",
    };

    private bool HasCasks => _os == OsKind.MacOS;

    public override async Task<IReadOnlyList<PackageInfo>> SearchAsync(string query, CancellationToken ct)
    {
        var words = HomebrewOutput.SearchWords(query);
        if (words.Length == 0) return [];
        var found = new List<PackageInfo>();
        var formulae = await RunToolAsync(["search", "--formula", words], ct, TimeSpan.FromSeconds(40)).ConfigureAwait(false);
        if (formulae is null) return [];
        found.AddRange(HomebrewOutput.Search(formulae.Output, false, Ref));
        if (HasCasks)
        {
            var casks = await RunToolAsync(["search", "--cask", words], ct, TimeSpan.FromSeconds(40)).ConfigureAwait(false);
            if (casks is not null) found.AddRange(HomebrewOutput.Search(casks.Output, true, Ref));
        }
        return found;
    }

    public override async Task<IReadOnlyList<PackageInfo>> ListInstalledAsync(CancellationToken ct)
    {
        var result = await RunToolAsync(["info", "--json=v2", "--installed"], ct, TimeSpan.FromSeconds(90)).ConfigureAwait(false);
        return result is { Succeeded: true } ? HomebrewJson.Installed(result.Output, Ref) : [];
    }

    public override async Task<IReadOnlyList<PackageUpdate>> ListUpdatesAsync(CancellationToken ct)
    {
        await RefreshIndexAsync(ct).ConfigureAwait(false);
        var result = await RunToolAsync(["outdated", "--json=v2"], ct, TimeSpan.FromSeconds(90)).ConfigureAwait(false);
        return result is { Succeeded: true } ? HomebrewJson.Updates(result.Output, Ref) : [];
    }

    /// <summary>
    /// Homebrew only knows about new versions as of its last "update", and
    /// we've turned its automatic one off, so it's done here, at most once an hour.
    /// </summary>
    private async Task RefreshIndexAsync(CancellationToken ct)
    {
        if (DateTime.UtcNow - _indexRefreshed < TimeSpan.FromHours(1)) return;
        var result = await RunToolAsync(["update", "--quiet"], ct, TimeSpan.FromMinutes(3)).ConfigureAwait(false);
        if (result is { Succeeded: true }) _indexRefreshed = DateTime.UtcNow;
    }

    public override async Task<PackageDetails?> GetDetailsAsync(string id, CancellationToken ct)
    {
        if (!SafeText.IsPackageId(id)) return null;
        var result = await RunToolAsync(["info", "--json=v2", HomebrewIds.KindFlag(id), HomebrewIds.BrewName(id)], ct, TimeSpan.FromSeconds(40)).ConfigureAwait(false);
        return result is { Succeeded: true } ? HomebrewJson.Details(result.Output, Ref) : null;
    }

    protected override IReadOnlyList<string> OperationArguments(PackageOperation operation)
    {
        var verb = operation.Kind switch
        {
            OperationKind.Update => "upgrade",
            OperationKind.Uninstall => "uninstall",
            _ => "install",
        };
        var id = operation.Package.Id;
        return HomebrewIds.IsCask(id) ? [verb, "--cask", HomebrewIds.BrewName(id)] : [verb, "--formula", id];
    }

    protected override string FailureMessage(PackageOperation operation, ProcessResult result) =>
        HomebrewMessages.Describe(result.Error + result.Output, operation.DisplayName) ?? base.FailureMessage(operation, result);
}
