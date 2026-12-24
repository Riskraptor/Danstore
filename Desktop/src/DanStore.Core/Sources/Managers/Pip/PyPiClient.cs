using System.Text.Json;
using DanStore.Core.Sources.Process;

namespace DanStore.Core.Sources.Managers.Pip;

/// <summary>
/// Asks the Python Package Index about projects. pip itself can't search
/// (PyPI turned its search off years ago), and its full list of names is tens
/// of megabytes, so a search looks up the names the words could be: one
/// small request each, all at once. That finds a package by its name, which
/// is how people look for Python tools; it doesn't search descriptions.
/// </summary>
public sealed class PyPiClient(HttpClient http)
{
    private const string Api = "https://pypi.org/pypi/";
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(15);

    /// <summary>The names a search for these words could mean: "data frame" → "data-frame", "dataframe", "data", "frame".</summary>
    public static IReadOnlyList<string> Candidates(string query)
    {
        var words = SafeText.Query(query).Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w => w.TrimStart('-')).Where(w => w.Length > 0).Take(4).ToList();
        if (words.Count == 0) return [];
        List<string> names = words.Count > 1 ? [string.Join('-', words), string.Concat(words), .. words] : [words[0]];
        return names.Where(SafeText.IsPackageId).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    public async Task<IReadOnlyList<PackageInfo>> SearchAsync(string query, Func<string, PackageRef> reference, CancellationToken ct)
    {
        var lookups = Candidates(query).Select(name => ProjectAsync(name, ct)).ToList();
        var projects = await Task.WhenAll(lookups).ConfigureAwait(false);
        return projects.Select(p => p is null ? null : PipOutput.Project(p.RootElement, reference)).OfType<PackageInfo>().ToList();
    }

    public async Task<PackageDetails?> DetailsAsync(string id, Func<string, PackageRef> reference, CancellationToken ct)
    {
        if (!SafeText.IsPackageId(id)) return null;
        using var project = await ProjectAsync(id, ct).ConfigureAwait(false);
        return project is null ? null : PipOutput.Details(project.RootElement, reference);
    }

    /// <summary>A project's JSON, or null when PyPI hasn't got it or can't be reached.</summary>
    private async Task<JsonDocument?> ProjectAsync(string name, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(Wait);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"{Api}{Uri.EscapeDataString(name)}/json");
            request.Headers.UserAgent.ParseAdd("DanStore");
            using var response = await http.SendAsync(request, timeout.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return null;
            var body = await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
            return JsonDocument.Parse(body);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or OperationCanceledException && !ct.IsCancellationRequested)
        {
            Log.Info($"pip: PyPI didn't answer for {name}: {Log.Causes(ex)}");
            return null;
        }
    }
}
