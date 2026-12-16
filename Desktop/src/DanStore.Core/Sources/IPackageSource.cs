namespace DanStore.Core.Sources;

/// <summary>
/// A place apps come from: a package manager (winget, Scoop, Homebrew, npm…)
/// or a catalogue. Each source says what it can do (Capabilities); the
/// methods it can't do return nothing rather than throw.
/// </summary>
public interface IPackageSource
{
    /// <summary>Short and stable, the first half of a PackageRef: "winget", "npm".</summary>
    string Id { get; }
    /// <summary>How people know it: "winget", "Chocolatey", "Python packages (pip)".</summary>
    string Name { get; }
    /// <summary>One plain sentence about what it offers.</summary>
    string About { get; }
    SourceCapabilities Capabilities { get; }

    /// <summary>Whether it can work on this operating system at all.</summary>
    bool RunsOn(OsKind os);

    /// <summary>Whether its tool is on this computer (cheap to call again: sources keep the answer).</summary>
    Task<SourceStatus> DetectAsync(CancellationToken ct);

    Task<IReadOnlyList<PackageInfo>> SearchAsync(string query, CancellationToken ct);
    Task<IReadOnlyList<PackageInfo>> ListInstalledAsync(CancellationToken ct);
    Task<IReadOnlyList<PackageUpdate>> ListUpdatesAsync(CancellationToken ct);
    Task<PackageDetails?> GetDetailsAsync(string id, CancellationToken ct);

    /// <summary>Installs, updates or uninstalls. Never throws for a failed tool run: the result says so.</summary>
    Task<OperationResult> RunAsync(PackageOperation operation, IProgress<OperationProgress>? progress, CancellationToken ct);

    /// <summary>Plain words for why this can't run now (Chocolatey without administrator rights), or null when it can.</summary>
    string? WhyNot(PackageOperation operation) => null;

    /// <summary>Forgets whether its tool is installed, so the next look checks again (after the person installs it).</summary>
    void Recheck() { }
}

/// <summary>
/// The shared parts of every source: capability checks, and "nothing" for
/// what a source doesn't do, so each source writes only what it has.
/// </summary>
public abstract class PackageSource : IPackageSource
{
    public abstract string Id { get; }
    public abstract string Name { get; }
    public abstract string About { get; }
    public abstract SourceCapabilities Capabilities { get; }

    public abstract bool RunsOn(OsKind os);
    public abstract Task<SourceStatus> DetectAsync(CancellationToken ct);

    public bool Can(SourceCapabilities capability) => (Capabilities & capability) == capability;

    public virtual Task<IReadOnlyList<PackageInfo>> SearchAsync(string query, CancellationToken ct) => Task.FromResult<IReadOnlyList<PackageInfo>>([]);
    public virtual Task<IReadOnlyList<PackageInfo>> ListInstalledAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<PackageInfo>>([]);
    public virtual Task<IReadOnlyList<PackageUpdate>> ListUpdatesAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<PackageUpdate>>([]);
    public virtual Task<PackageDetails?> GetDetailsAsync(string id, CancellationToken ct) => Task.FromResult<PackageDetails?>(null);

    public virtual Task<OperationResult> RunAsync(PackageOperation operation, IProgress<OperationProgress>? progress, CancellationToken ct) =>
        Task.FromResult(OperationResult.Failed($"{Name} can't {Verb(operation.Kind)} apps."));

    public virtual void Recheck() { }

    public virtual string? WhyNot(PackageOperation operation) => null;

    /// <summary>A package of this source.</summary>
    protected PackageRef Ref(string id) => new(Id, id);

    protected static string Verb(OperationKind kind) => kind switch
    {
        OperationKind.Update => "update",
        OperationKind.Uninstall => "uninstall",
        _ => "install",
    };
}
