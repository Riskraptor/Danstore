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

    public async Task<UnifiedResults> SearchAsync(string query, CancellationToken ct)
    {
        var results = await Search.SearchAsync(query, ct).ConfigureAwait(false);
        // Only the catalogue already at hand: a slow site never holds up search results.
        var picks = IndexOf(kavangi.Feed.Current);
        if (picks.Count == 0) return results;
        // A result that is one of the hand-picked apps gets its proper name, icon and line about it.
        var hits = results.Hits.Select(h => h with { Offers = h.Offers.Select(o => picks.TryGetValue(o.Ref, out var pick) ? Dressed(o, pick) : o).ToList() }).ToList();
        return results with { Hits = hits };
    }

    /// <summary>The maker's own apps that have a file for this computer.</summary>
    public Task<IReadOnlyList<PackageInfo>> MakerAppsAsync(CancellationToken ct) => kavangi.AllAsync(ct);

    /// <summary>The hand-picked apps this computer can install now, each with the package of a ready source.</summary>
    public async Task<IReadOnlyList<PickedApp>> PicksAsync(CancellationToken ct)
    {
        var catalogue = await kavangi.Feed.GetAsync(ct).ConfigureAwait(false);
        if (catalogue.Picks.Count == 0) return [];
        var ready = (await registry.ReadyAsync(SourceCapabilities.Install, ct).ConfigureAwait(false)).Select(s => s.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return PickedApps.ForThisComputer(catalogue.Picks, registry.Os, ready);
    }

    /// <summary>The hand-picked app this package is, if it's one (its note, homepage and icon).</summary>
    public async Task<CatalogPick?> PickForAsync(PackageRef package, CancellationToken ct) =>
        (await PickIndexAsync(ct).ConfigureAwait(false)).GetValueOrDefault(package);

    /// <summary>Every pick's packages (for any OS), to recognise them in search results.</summary>
    private async Task<IReadOnlyDictionary<PackageRef, CatalogPick>> PickIndexAsync(CancellationToken ct)
    {
        try
        {
            return IndexOf(await kavangi.Feed.GetAsync(ct).ConfigureAwait(false));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.Warn($"Couldn't read the picks: {Log.Causes(ex)}");
            return new Dictionary<PackageRef, CatalogPick>();
        }
    }

    private static IReadOnlyDictionary<PackageRef, CatalogPick> IndexOf(CatalogDocument? catalogue)
    {
        var index = new Dictionary<PackageRef, CatalogPick>();
        foreach (var pick in catalogue?.Picks ?? [])
            foreach (var package in pick.Packages)
                if (PackageRef.TryParse(package.Ref, out var reference)) index.TryAdd(reference, pick);
        return index;
    }

    private static PackageInfo Dressed(PackageInfo package, CatalogPick pick) => package with
    {
        Name = pick.Name,
        Publisher = package.Publisher ?? pick.Publisher,
        Summary = pick.Summary ?? package.Summary,
        IconUrl = package.IconUrl ?? pick.Icon,
        Homepage = package.Homepage ?? pick.Homepage,
    };

    /// <summary>Updates from every ready source, with those that couldn't say.</summary>
    public Task<SourceAnswers<PackageUpdate>> UpdatesAsync(CancellationToken ct) =>
        FromEverySourceAsync(SourceCapabilities.ListUpdates, (s, t) => s.ListUpdatesAsync(t), ct);

    /// <summary>Installed packages from every ready source.</summary>
    public Task<SourceAnswers<PackageInfo>> InstalledAsync(CancellationToken ct) =>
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

    private async Task<SourceAnswers<T>> FromEverySourceAsync<T>(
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
                Log.Warn(ex is OperationCanceledException && timeout.IsCancellationRequested
                    ? $"{source.Name} didn't answer within {ListTimeout.TotalSeconds:0} s"
                    : $"{source.Name} didn't answer: {Log.Causes(ex)}");
                return (source, Items: (IReadOnlyList<T>?)null);
            }
        })).ConfigureAwait(false);
        return new SourceAnswers<T>(
            answers.Where(a => a.Items is not null).SelectMany(a => a.Items!).ToList(),
            answers.Where(a => a.Items is null).Select(a => a.source).ToList());
    }
}

/// <summary>What every ready source answered, and the sources that didn't answer in time.</summary>
public sealed record SourceAnswers<T>(IReadOnlyList<T> Items, IReadOnlyList<IPackageSource> Unanswered)
{
    public IReadOnlyList<string> UnansweredNames => Unanswered.Select(s => s.Name).ToList();
}
