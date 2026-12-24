namespace DanStore.Core.Sources;

/// <summary>
/// Every source DanStore knows, and which of them work on this computer.
/// A source the person turned off, or whose tool isn't installed, is left
/// out of searches, lists and updates.
/// </summary>
public sealed class SourceRegistry
{
    private readonly IReadOnlyList<IPackageSource> _all;
    private readonly OsKind _os;
    private readonly Func<string, bool> _enabled;

    /// <param name="enabled">Whether the person keeps a source on (Settings), by source id.</param>
    public SourceRegistry(IEnumerable<IPackageSource> sources, OsKind os, Func<string, bool>? enabled = null)
    {
        _all = sources.ToList();
        _os = os;
        _enabled = enabled ?? (_ => true);
        var duplicate = _all.GroupBy(s => s.Id, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1);
        if (duplicate is not null) throw new ArgumentException($"Two sources are called {duplicate.Key}.", nameof(sources));
    }

    public OsKind Os => _os;

    /// <summary>The sources that can work on this operating system, on or off.</summary>
    public IReadOnlyList<IPackageSource> ForThisOs => _all.Where(s => s.RunsOn(_os)).ToList();

    public IPackageSource? Find(string id) => _all.FirstOrDefault(s => string.Equals(s.Id, id, StringComparison.OrdinalIgnoreCase));

    public bool IsEnabled(IPackageSource source) => _enabled(source.Id);

    /// <summary>Looks again for every source's tool (Settings opened: the person may have just installed one).</summary>
    public void RecheckAll()
    {
        foreach (var source in _all) source.Recheck();
    }

    /// <summary>Why a package's source can't do this now (needs administrator rights…), or null.</summary>
    public string? WhyNot(PackageOperation operation) => Find(operation.Package.Source)?.WhyNot(operation);

    /// <summary>The sources to use now: for this OS, turned on, their tool found, and able to do it.</summary>
    public async Task<IReadOnlyList<IPackageSource>> ReadyAsync(SourceCapabilities need, CancellationToken ct)
    {
        var candidates = ForThisOs.Where(s => IsEnabled(s) && (s.Capabilities & need) == need).ToList();
        var checks = candidates.Select(async s => (Source: s, Status: await SafeDetectAsync(s, ct).ConfigureAwait(false)));
        var results = await Task.WhenAll(checks).ConfigureAwait(false);
        return results.Where(r => r.Status.Found).Select(r => r.Source).ToList();
    }

    /// <summary>Each source for this OS with whether its tool is here, for Settings.</summary>
    public async Task<IReadOnlyList<(IPackageSource Source, SourceStatus Status)>> StatusesAsync(CancellationToken ct)
    {
        var checks = ForThisOs.Select(async s => (s, await SafeDetectAsync(s, ct).ConfigureAwait(false)));
        return await Task.WhenAll(checks).ConfigureAwait(false);
    }

    private static async Task<SourceStatus> SafeDetectAsync(IPackageSource source, CancellationToken ct)
    {
        try
        {
            return await source.DetectAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.Warn($"Couldn't check for {source.Name}: {Log.Causes(ex)}");
            return SourceStatus.Missing($"DanStore couldn't check for {source.Name}.");
        }
    }
}
