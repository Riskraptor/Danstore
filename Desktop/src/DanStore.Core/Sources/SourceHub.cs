using DanStore.Core.Sources.Catalog;

namespace DanStore.Core.Sources;

/// <summary>
/// Everything the app asks of the sources, in one place: search across all
/// of them, every update and installed package, a package's page, and
/// installs. A source that fails or is slow is left out; it never breaks the rest.
/// </summary>
public sealed class SourceHub(SourceRegistry registry, KavangiSource kavangi)
{
    public SourceRegistry Registry => registry;
    public KavangiSource Kavangi => kavangi;
    public UnifiedSearch Search { get; } = new(registry);

    /// <summary>How long one source gets for a list of installed packages or updates (winget can take a minute).</summary>
    public TimeSpan ListTimeout { get; init; } = TimeSpan.FromSeconds(120);

    public Task<UnifiedResults> SearchAsync(string query, CancellationToken ct) => Search.SearchAsync(query, ct);

    /// <summary>Updates from every ready source, with the names of those that couldn't say.</summary>
    public Task<(IReadOnlyList<PackageUpdate> Items, IReadOnlyList<string> Unanswered)> UpdatesAsync(CancellationToken ct) =>
        FromEverySourceAsync(SourceCapabilities.ListUpdates, (s, t) => s.ListUpdatesAsync(t), ct);

    /// <summary>Installed packages from every ready source.</summary>
    public Task<(IReadOnlyList<PackageInfo> Items, IReadOnlyList<string> Unanswered)> InstalledAsync(CancellationToken ct) =>
        FromEverySourceAsync(SourceCapabilities.ListInstalled, (s, t) => s.ListInstalledAsync(t), ct);

    public async Task<PackageDetails?> DetailsAsync(PackageRef package, CancellationToken ct) =>
        registry.Find(package.Source) is { } source ? await source.GetDetailsAsync(package.Id, ct).ConfigureAwait(false) : null;

    /// <summary>Installs, updates or uninstalls with the package's own source.</summary>
    public async Task<OperationResult> RunAsync(PackageOperation operation, IProgress<OperationProgress>? progress, CancellationToken ct)
    {
        if (registry.Find(operation.Package.Source) is not { } source)
            return OperationResult.Failed($"DanStore doesn't know where {operation.DisplayName} comes from ({operation.Package.Source}).");
        try
        {
            return await source.RunAsync(operation, progress, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.Error($"{source.Name} couldn't {operation.Kind.ToString().ToLowerInvariant()} {operation.Package}", ex);
            return OperationResult.Failed($"Something went wrong while {source.Name} worked on {operation.DisplayName}. Try again.", log: ex.Message);
        }
    }

    private async Task<(IReadOnlyList<T> Items, IReadOnlyList<string> Unanswered)> FromEverySourceAsync<T>(
        SourceCapabilities need, Func<IPackageSource, CancellationToken, Task<IReadOnlyList<T>>> ask, CancellationToken ct)
    {
        var sources = await registry.ReadyAsync(need, ct).ConfigureAwait(false);
        var answers = await Task.WhenAll(sources.Select(async source =>
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(ListTimeout);
            try
            {
                return (source, Items: await ask(source, timeout.Token).ConfigureAwait(false));
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                Log.Warn($"{source.Name} didn't answer: {ex.Message}");
                return (source, Items: (IReadOnlyList<T>?)null);
            }
        })).ConfigureAwait(false);
        return (answers.Where(a => a.Items is not null).SelectMany(a => a.Items!).ToList(), answers.Where(a => a.Items is null).Select(a => a.source.Name).ToList());
    }
}
