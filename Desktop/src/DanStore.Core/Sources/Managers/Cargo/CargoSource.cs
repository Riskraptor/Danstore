using DanStore.Core.Sources.Process;

namespace DanStore.Core.Sources.Managers.Cargo;

/// <summary>
/// Rust programs from crates.io, installed with "cargo install" (which builds
/// them on this computer). Search, details and "is there a newer version"
/// ask crates.io over HTTP rather than "cargo search": the API gives whole
/// descriptions and the newest stable version (the command cuts descriptions
/// short and prints no versions in a form worth reading), and one answer
/// format serves search, details and updates.
/// </summary>
public sealed class CargoSource(IProcessRunner runner, ExecutableFinder finder, HttpClient http) : CommandLineSource(runner, finder)
{
    private readonly CratesClient _crates = new(http);

    public override string Id => "cargo";
    public override string Name => "Cargo";
    public override string About => "Command-line programs written in Rust, built on this computer from crates.io.";
    public override SourceCapabilities Capabilities =>
        SourceCapabilities.Search | SourceCapabilities.ListInstalled | SourceCapabilities.ListUpdates | SourceCapabilities.Details |
        SourceCapabilities.Install | SourceCapabilities.Update | SourceCapabilities.Uninstall | SourceCapabilities.ChooseVersion;

    public override bool RunsOn(OsKind os) => true;

    protected override IReadOnlyList<string> ToolNames => ["cargo"];

    /// <summary>rustup puts Cargo in CARGO_HOME\bin, usually ~/.cargo/bin, and PATH may not know until the next sign-in.</summary>
    protected override IReadOnlyList<string> ExtraFolders => ["%CARGO_HOME%/bin", "~/.cargo/bin"];

    protected override string GetItUrl => "https://rustup.rs/";

    /// <summary>Building from source takes a while.</summary>
    protected override TimeSpan OperationTimeout => TimeSpan.FromMinutes(60);

    protected override IReadOnlyDictionary<string, string>? ToolEnvironment { get; } = new Dictionary<string, string>
    {
        ["CARGO_TERM_COLOR"] = "never",
        ["CARGO_TERM_PROGRESS_WHEN"] = "never",
    };

    public override async Task<IReadOnlyList<PackageInfo>> SearchAsync(string query, CancellationToken ct) =>
        // Looking up programs it can't build would only tease.
        (await DetectAsync(ct).ConfigureAwait(false)).Found ? await _crates.SearchAsync(query, Ref, ct).ConfigureAwait(false) : [];

    public override async Task<IReadOnlyList<PackageInfo>> ListInstalledAsync(CancellationToken ct)
    {
        var result = await RunToolAsync(["install", "--list"], ct).ConfigureAwait(false);
        return result is { Succeeded: true } ? CargoOutput.Installed(result.Output, Ref) : [];
    }

    /// <summary>
    /// Each crate built from crates.io is checked against its newest version.
    /// Crates built from git or a folder have no newer version to compare with, so they're left alone.
    /// </summary>
    public override async Task<IReadOnlyList<PackageUpdate>> ListUpdatesAsync(CancellationToken ct)
    {
        var result = await RunToolAsync(["install", "--list"], ct).ConfigureAwait(false);
        if (result is not { Succeeded: true }) return [];
        var crates = CargoOutput.InstalledCrates(result.Output).Where(CargoOutput.IsFromCratesIo).ToList();
        using var turn = new SemaphoreSlim(4);
        var checks = crates.Select(async crate =>
        {
            await turn.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                var newest = await _crates.NewestVersionAsync(crate.Name, ct).ConfigureAwait(false);
                return newest is not null && PackageVersion.IsNewer(newest, crate.Version)
                    ? new PackageUpdate(new PackageInfo { Ref = Ref(crate.Name), Name = crate.Name, Version = newest }, crate.Version, newest)
                    : null;
            }
            finally
            {
                turn.Release();
            }
        });
        return (await Task.WhenAll(checks).ConfigureAwait(false)).OfType<PackageUpdate>().ToList();
    }

    public override Task<PackageDetails?> GetDetailsAsync(string id, CancellationToken ct) => _crates.DetailsAsync(id, Ref, ct);

    /// <summary>
    /// An install builds from the crate's own lock file ("--locked") so the
    /// program is built from the versions its author tested. An update is
    /// the same command: Cargo replaces an older copy with the newer one.
    /// </summary>
    protected override IReadOnlyList<string> OperationArguments(PackageOperation operation)
    {
        if (operation.Kind == OperationKind.Uninstall) return ["uninstall", operation.Package.Id];
        List<string> arguments = ["install", operation.Package.Id];
        if (operation.Version is { } version) arguments.AddRange(["--version", version]);
        arguments.Add("--locked");
        return arguments;
    }

    protected override string FailureMessage(PackageOperation operation, ProcessResult result) =>
        CargoErrors.Describe(result.Output + result.Error, operation.DisplayName) ?? base.FailureMessage(operation, result);
}
