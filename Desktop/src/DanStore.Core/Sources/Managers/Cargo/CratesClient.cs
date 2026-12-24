using DanStore.Core.Sources.Process;

namespace DanStore.Core.Sources.Managers.Cargo;

/// <summary>
/// Asks crates.io. Search and details use its JSON API. "Is there a newer
/// version" uses the sparse index (index.crates.io), which crates.io offers
/// for exactly this: it's a plain file per crate on a CDN, so checking a long
/// list of installed crates doesn't hit the API's one-request-a-second limit.
/// </summary>
public sealed class CratesClient(HttpClient http)
{
    private const string Api = "https://crates.io/api/v1/crates";
    private const string Index = "https://index.crates.io/";
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(15);

    public async Task<IReadOnlyList<PackageInfo>> SearchAsync(string query, Func<string, PackageRef> reference, CancellationToken ct)
    {
        var words = SafeText.Query(query);
        if (words.Length == 0) return [];
        var json = await GetAsync($"{Api}?q={Uri.EscapeDataString(words)}&per_page=20", ct).ConfigureAwait(false);
        return json is null ? [] : CargoOutput.Search(json, reference);
    }

    public async Task<PackageDetails?> DetailsAsync(string id, Func<string, PackageRef> reference, CancellationToken ct)
    {
        if (!SafeText.IsPackageId(id)) return null;
        var json = await GetAsync($"{Api}/{Uri.EscapeDataString(id)}", ct).ConfigureAwait(false);
        return json is null ? null : CargoOutput.Details(json, reference);
    }

    /// <summary>The newest ordinary version of a crate, or null when crates.io can't say.</summary>
    public async Task<string?> NewestVersionAsync(string name, CancellationToken ct)
    {
        if (!SafeText.IsPackageId(name)) return null;
        var index = await GetAsync(Index + IndexPath(name.ToLowerInvariant()), ct).ConfigureAwait(false);
        return index is null ? null : CargoOutput.NewestVersion(index);
    }

    /// <summary>Where the index keeps a crate: "1/a", "2/ab", "3/a/abc", "ab/cd/abcd…".</summary>
    public static string IndexPath(string name) => name.Length switch
    {
        1 => $"1/{name}",
        2 => $"2/{name}",
        3 => $"3/{name[0]}/{name}",
        _ => $"{name[..2]}/{name[2..4]}/{name}",
    };

    private async Task<string?> GetAsync(string url, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(Wait);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            // crates.io turns away requests that don't say who they're from.
            request.Headers.UserAgent.ParseAdd("DanStore");
            using var response = await http.SendAsync(request, timeout.Token).ConfigureAwait(false);
            return response.IsSuccessStatusCode ? await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false) : null;
        }
        catch (Exception ex) when (ex is HttpRequestException || (ex is OperationCanceledException && !ct.IsCancellationRequested))
        {
            Log.Info($"cargo: crates.io didn't answer for {url}: {Log.Causes(ex)}");
            return null;
        }
    }
}
