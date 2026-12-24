namespace DanStore.Core.Sources;

/// <summary>One app as a search shows it, with every source that has it (the best match first).</summary>
public sealed record SearchHit(string Name, IReadOnlyList<PackageInfo> Offers)
{
    public PackageInfo Best => Offers[0];
}

/// <summary>What a search across sources found, and which sources didn't answer.</summary>
public sealed record UnifiedResults(IReadOnlyList<SearchHit> Hits, IReadOnlyList<string> Unanswered);

/// <summary>
/// Asks every ready source at once and merges the answers: the same app
/// from winget, Scoop and Chocolatey becomes one result with three ways to
/// get it. A slow or broken source is left out rather than holding the rest.
/// </summary>
public sealed class UnifiedSearch(SourceRegistry registry)
{
    /// <summary>How long one source gets to answer.</summary>
    public TimeSpan PerSourceTimeout { get; init; } = TimeSpan.FromSeconds(15);

    /// <summary>Which source wins when several have the same app (lower first); others follow in this order.</summary>
    public IReadOnlyList<string> Preference { get; init; } = ["kavangi", "msstore", "winget", "homebrew", "flatpak", "scoop", "chocolatey"];

    public async Task<UnifiedResults> SearchAsync(string query, CancellationToken ct)
    {
        var words = Process.SafeText.Query(query);
        if (words.Length < 2) return new([], []);
        var sources = await registry.ReadyAsync(SourceCapabilities.Search, ct).ConfigureAwait(false);
        var answers = await Task.WhenAll(sources.Select(s => AskAsync(s, words, ct))).ConfigureAwait(false);
        var unanswered = answers.Where(a => a.Results is null).Select(a => a.Source.Name).ToList();
        var all = answers.Where(a => a.Results is not null).SelectMany(a => a.Results!).ToList();
        return new(Merge(all, words), unanswered);
    }

    private async Task<(IPackageSource Source, IReadOnlyList<PackageInfo>? Results)> AskAsync(IPackageSource source, string words, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(PerSourceTimeout);
        try
        {
            return (source, await source.SearchAsync(words, timeout.Token).ConfigureAwait(false));
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            Log.Warn($"{source.Name} search for \"{words}\" failed: {Log.Causes(ex)}");
            return (source, null);
        }
    }

    /// <summary>Groups results that are the same app and orders them by how well they match.</summary>
    internal IReadOnlyList<SearchHit> Merge(IEnumerable<PackageInfo> results, string query)
    {
        return results
            .GroupBy(r => Key(r.Name))
            .Select(g => new SearchHit(g.First().Name, g.OrderBy(SourceRank).ThenByDescending(r => r.Version, VersionOrder.Instance).ToList()))
            .OrderByDescending(h => h.Offers.Max(o => Relevance(o, query)))
            .ThenBy(h => SourceRank(h.Best))
            .ThenBy(h => h.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private int SourceRank(PackageInfo package)
    {
        var index = Preference.ToList().FindIndex(p => string.Equals(p, package.Source, StringComparison.OrdinalIgnoreCase));
        return index < 0 ? Preference.Count : index;
    }

    /// <summary>"Visual Studio Code" and "visual-studio-code" are the same app.</summary>
    internal static string Key(string name) => new(name.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

    /// <summary>3 for the exact name or id, 2 when it starts with the words, 1 when it holds them, 0 otherwise.</summary>
    internal static int Relevance(PackageInfo package, string query)
    {
        var q = Key(query);
        if (q.Length == 0) return 0;
        var name = Key(package.Name);
        var id = Key(package.Id.Split('/', '.').Last());
        if (name == q || id == q) return 3;
        if (name.StartsWith(q, StringComparison.Ordinal) || id.StartsWith(q, StringComparison.Ordinal)) return 2;
        return name.Contains(q, StringComparison.Ordinal) || id.Contains(q, StringComparison.Ordinal) ? 1 : 0;
    }

    private sealed class VersionOrder : IComparer<string?>
    {
        public static VersionOrder Instance { get; } = new();
        public int Compare(string? x, string? y) => PackageVersion.Compare(x, y);
    }
}
