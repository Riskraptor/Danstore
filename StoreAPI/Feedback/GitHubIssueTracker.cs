using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;

namespace StoreAPI.Feedback;

/// <summary>What happened to a report: filed as a new issue, or added to an open one.</summary>
public sealed record FileResult(bool Grouped);

/// <summary>Thrown when a report could not be delivered; <see cref="Reason"/> is a short code.</summary>
public sealed class FeedbackDeliveryException(string reason, Exception? inner = null)
    : Exception($"Feedback delivery failed: {reason}", inner)
{
    public const string Refused = "github-refused";
    public const string Down = "github-down";

    public string Reason { get; } = reason;
}

/// <summary>Where reports end up. A fake stands in for it in tests.</summary>
public interface IIssueTracker
{
    /// <summary>Files the report. Throws <see cref="FeedbackDeliveryException"/> when it can't.</summary>
    Task<FileResult> FileAsync(FeedbackIssue issue, CancellationToken ct);

    /// <summary>Checks the setup and answers with a status reason: ok, not-set-up, github-refused or github-down.</summary>
    Task<string> CheckAsync(CancellationToken ct);
}

/// <summary>
/// Files reports as issues in the private feedback repository through
/// GitHub's REST API. A repeat of an open report becomes a comment on it
/// instead of a new issue.
/// </summary>
public sealed partial class GitHubIssueTracker(HttpClient http, FeedbackOptions options, TimeProvider time, ILogger? log = null) : IIssueTracker
{
    private readonly ILogger _log = log ?? NullLogger.Instance;

    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan LookBack = TimeSpan.FromDays(30);
    private const int RememberedGroups = 2000;
    private const int MaxLoggedMessage = 200;
    // Grouping looks through the open issues with the report's label, 100 at a time, up to 1,000.
    private const int PageSize = 100;
    private const int MaxPages = 10;
    private const string ApiRoot = "https://api.github.com";

    private static readonly TimeSpan CheckKeptFor = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan FailedCheckKeptFor = TimeSpan.FromMinutes(1);

    // Group key -> the open issue and how many reports it holds so far.
    private readonly object _gate = new();
    private readonly Dictionary<string, (int Number, int Reports)> _known = new();

    // The last status check, and the one in flight.
    private readonly object _checkGate = new();
    private (string Reason, DateTimeOffset Until)? _lastCheck;
    private Task<string>? _checking;

    public async Task<FileResult> FileAsync(FeedbackIssue issue, CancellationToken ct)
    {
        if (!options.IsConfigured) throw new FeedbackDeliveryException(FeedbackDeliveryException.Refused);

        // Already delivered (the first answer never reached the sender): nothing more to file.
        if (issue.ReportId is { } reportId && await AlreadyFiledAsync(reportId, ct)) return new FileResult(false);

        if (issue.GroupKey is { } key)
        {
            if (TryGetKnown(key, out var known))
            {
                var reports = known.Reports + 1;
                // Only an issue that is still open and was active in the last
                // 30 days counts; a closed or stale one must not keep growing.
                if (await IsStillOpenAsync(known.Number, ct)
                    && await CommentAsync(known.Number, issue, reports, ct))
                {
                    Remember(key, known.Number, reports);
                    return new FileResult(true);
                }
                Forget(key); // closed, stale or gone: look again, or start a new one
            }

            if (await FindOpenAsync(issue, key, ct) is { } found)
            {
                var reports = found.Comments + 2;
                if (await CommentAsync(found.Number, issue, reports, ct))
                {
                    Remember(key, found.Number, reports);
                    return new FileResult(true);
                }
            }
        }

        var number = await CreateAsync(issue, ct);
        if (issue.GroupKey is { } newKey) Remember(newKey, number, 1);
        return new FileResult(false);
    }

    /// <summary>
    /// Whether reports can be filed. The answer is kept for 5 minutes (a
    /// failure for 1), and callers who ask while a check is out share it, so
    /// the status page can never use up the token's GitHub allowance.
    /// </summary>
    public Task<string> CheckAsync(CancellationToken ct)
    {
        if (!options.IsConfigured) return Task.FromResult("not-set-up");
        TaskCompletionSource<string>? starting = null;
        Task<string> checking;
        lock (_checkGate)
        {
            if (_lastCheck is { } last && time.GetUtcNow() < last.Until) return Task.FromResult(last.Reason);
            if (_checking is null || _checking.IsCompleted)
            {
                starting = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
                _checking = starting.Task;
            }
            checking = _checking;
        }
        // Started once the lock is let go, so asking GitHub never runs while it is held.
        if (starting is not null) _ = FinishCheckAsync(starting);
        return checking.WaitAsync(ct);
    }

    private async Task FinishCheckAsync(TaskCompletionSource<string> check)
    {
        try
        {
            check.SetResult(await CheckNowAsync());
        }
        catch (Exception e)
        {
            check.SetException(e);
        }
    }

    private async Task<string> CheckNowAsync()
    {
        string reason;
        try
        {
            // Not tied to one caller's request: others are waiting on this answer too.
            using var response = await SendAsync(HttpMethod.Get, $"/repos/{options.Repo}/labels?per_page=1", null, CancellationToken.None);
            reason = "ok";
        }
        catch (FeedbackDeliveryException e)
        {
            reason = e.Reason;
        }
        catch (Exception e)
        {
            _log.LogWarning(e, "The GitHub status check failed unexpectedly");
            reason = FeedbackDeliveryException.Down;
        }
        lock (_checkGate)
            _lastCheck = (reason, time.GetUtcNow() + (reason == "ok" ? CheckKeptFor : FailedCheckKeptFor));
        return reason;
    }

    /// <summary>
    /// Whether GitHub already has this report: its id is written in every issue body and every
    /// "seen again" comment. The backend remembers ids only in memory, so after a restart an app
    /// re-sending a report whose first answer it never got would otherwise file it twice. When
    /// the search fails, the report is filed anyway: a rare duplicate is better than a lost report.
    /// </summary>
    private async Task<bool> AlreadyFiledAsync(string reportId, CancellationToken ct)
    {
        // is:issue: a GitHub App's token is refused a search that could also match pull requests.
        var query = $"repo:{options.Repo}+%22{Uri.EscapeDataString(reportId)}%22+in:body,comments+is:issue";
        try
        {
            using var response = await SendAsync(HttpMethod.Get, $"/search/issues?q={query}&per_page=1", null, ct);
            using var doc = await ReadJsonAsync(response, ct);
            if (doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("total_count", out var total) && total.TryGetInt32(out var count))
            {
                if (count > 0) _log.LogInformation("Report {ReportId} is already on GitHub; not filing it again", reportId);
                return count > 0;
            }
            _log.LogWarning("GitHub's search for report {ReportId} gave no count; filing it anyway", reportId);
            return false;
        }
        catch (FeedbackDeliveryException)
        {
            _log.LogWarning("Couldn't search GitHub for report {ReportId}; filing it anyway", reportId);
            return false;
        }
    }

    private async Task<int> CreateAsync(FeedbackIssue issue, CancellationToken ct)
    {
        var payload = JsonSerializer.Serialize(new { title = issue.Title, body = issue.Body, labels = issue.Labels });
        using var response = await SendAsync(HttpMethod.Post, $"/repos/{options.Repo}/issues", payload, ct);
        using var doc = await ReadJsonAsync(response, ct);
        return doc.RootElement.TryGetProperty("number", out var n) && n.TryGetInt32(out var number) ? number : 0;
    }

    private async Task<bool> IsStillOpenAsync(int number, CancellationToken ct)
    {
        try
        {
            using var response = await SendAsync(HttpMethod.Get, $"/repos/{options.Repo}/issues/{number}", null, ct);
            using var doc = await ReadJsonAsync(response, ct);
            var root = doc.RootElement;
            if (!root.TryGetProperty("state", out var state) || state.GetString() != "open") return false;
            return root.TryGetProperty("updated_at", out var updated)
                   && updated.TryGetDateTimeOffset(out var at)
                   && at >= time.GetUtcNow() - LookBack;
        }
        catch (GitHubNotFoundException)
        {
            return false;
        }
    }

    /// <summary>Adds the report to an open issue. False when that issue no longer exists.</summary>
    private async Task<bool> CommentAsync(int number, FeedbackIssue issue, int reports, CancellationToken ct)
    {
        var body = $"Seen again ({reports} reports in all)\n\n{issue.DetailsOnly()}";
        var payload = JsonSerializer.Serialize(new { body });
        try
        {
            using var response = await SendAsync(HttpMethod.Post, $"/repos/{options.Repo}/issues/{number}/comments", payload, ct);
            return true;
        }
        catch (GitHubNotFoundException)
        {
            return false;
        }
    }

    private async Task<(int Number, int Comments)?> FindOpenAsync(FeedbackIssue issue, string key, CancellationToken ct)
    {
        var since = (time.GetUtcNow() - LookBack).UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss'Z'");
        var label = Uri.EscapeDataString(issue.Labels[0]);
        // The marker is the last line of a body we wrote. Matching only there
        // means a report that quotes a marker in its text can't hijack grouping.
        var marker = FeedbackIssue.Marker(key);

        for (var page = 1; page <= MaxPages; page++)
        {
            var url = $"/repos/{options.Repo}/issues?state=open&labels={label}&since={since}&per_page={PageSize}&page={page}";
            using var response = await SendAsync(HttpMethod.Get, url, null, ct);
            using var doc = await ReadJsonAsync(response, ct);
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
            {
                _log.LogWarning("GitHub's page {Page} of open reports wasn't a list; filing a new one", page);
                return null;
            }

            var seen = 0;
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                seen++;
                if (item.ValueKind != JsonValueKind.Object || item.TryGetProperty("pull_request", out _)) continue;
                var body = item.TryGetProperty("body", out var b) && b.ValueKind == JsonValueKind.String ? b.GetString() : null;
                if (body is null || !body.TrimEnd().EndsWith(marker, StringComparison.Ordinal)) continue;
                if (!item.TryGetProperty("number", out var n) || !n.TryGetInt32(out var number)) continue;
                var comments = item.TryGetProperty("comments", out var c) && c.TryGetInt32(out var count) ? count : 0;
                return (number, comments);
            }
            if (seen < PageSize) return null; // the last page
        }

        _log.LogWarning("Looked through 1,000 open reports and didn't find an earlier one; filing a new one");
        return null;
    }

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, string? json, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, ApiRoot + path);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
        request.Headers.UserAgent.ParseAdd("DanStore-Feedback/1.0");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", options.Token);
        if (json is not null) request.Content = new StringContent(json, Encoding.UTF8, "application/json");

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(RequestTimeout);

        var shown = Shown(path);
        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(request, HttpCompletionOption.ResponseContentRead, timeout.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            _log.LogWarning("GitHub didn't answer {Method} {Path} within {Seconds} seconds", method.Method, shown, RequestTimeout.TotalSeconds);
            throw new FeedbackDeliveryException(FeedbackDeliveryException.Down);
        }
        catch (HttpRequestException e)
        {
            _log.LogWarning("Couldn't reach GitHub for {Method} {Path}: {Error}", method.Method, shown, e.Message);
            throw new FeedbackDeliveryException(FeedbackDeliveryException.Down, e);
        }

        if (response.IsSuccessStatusCode) return response;
        var status = response.StatusCode;
        var said = await GitHubMessageAsync(response, ct);
        response.Dispose();

        // 404 or 410 on one issue (or its comments) means that issue is gone: GitHub answers
        // 410 Gone for a deleted issue. On anything else they mean the token can't see the
        // repository.
        var gone = status is HttpStatusCode.NotFound or HttpStatusCode.Gone && IssuePath().IsMatch(path);

        // Why GitHub said no, for whoever reads the logs: never the token or any header.
        _log.Log(gone ? LogLevel.Information : LogLevel.Warning,
            "GitHub answered {Status} to {Method} {Path}: {GitHubMessage}",
            (int)status, method.Method, shown, said ?? "(no message)");

        if (gone) throw new GitHubNotFoundException();

        throw new FeedbackDeliveryException(status switch
        {
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound
                or HttpStatusCode.Gone or HttpStatusCode.UnprocessableEntity => FeedbackDeliveryException.Refused,
            _ => FeedbackDeliveryException.Down,
        });
    }

    private async Task<JsonDocument> ReadJsonAsync(HttpResponseMessage response, CancellationToken ct)
    {
        try
        {
            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            return await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        }
        catch (JsonException e)
        {
            _log.LogWarning("GitHub's answer to {Path} wasn't readable JSON: {Error}",
                Shown(response.RequestMessage?.RequestUri?.AbsolutePath ?? ""), e.Message);
            throw new FeedbackDeliveryException(FeedbackDeliveryException.Down, e);
        }
    }

    /// <summary>GitHub's own explanation ("Bad credentials", "Validation Failed"), on one line and cut to 200 characters.</summary>
    private static async Task<string?> GitHubMessageAsync(HttpResponseMessage response, CancellationToken ct)
    {
        try
        {
            var text = await response.Content.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(text);
            if (doc.RootElement.ValueKind != JsonValueKind.Object
                || !doc.RootElement.TryGetProperty("message", out var m) || m.ValueKind != JsonValueKind.String)
                return null;
            var message = string.Join(' ', (m.GetString() ?? "").Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)).Trim();
            return FeedbackValidator.FirstCharacters(message, MaxLoggedMessage);
        }
        catch (Exception e) when (e is JsonException or HttpRequestException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>The method's target as logged: the path after the repository, without the query.</summary>
    private string Shown(string path)
    {
        var at = path.IndexOf('?');
        var shown = at < 0 ? path : path[..at];
        var repo = $"/repos/{options.Repo}";
        if (shown.StartsWith(repo, StringComparison.Ordinal)) shown = shown[repo.Length..];
        return shown.Length == 0 ? "/" : shown;
    }

    private bool TryGetKnown(string key, out (int Number, int Reports) value)
    {
        lock (_gate) return _known.TryGetValue(key, out value);
    }

    private void Remember(string key, int number, int reports)
    {
        lock (_gate)
        {
            if (_known.Count >= RememberedGroups && !_known.ContainsKey(key)) _known.Clear();
            _known[key] = (number, reports);
        }
    }

    private void Forget(string key)
    {
        lock (_gate) _known.Remove(key);
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"/issues/\d+(/comments)?$")]
    private static partial System.Text.RegularExpressions.Regex IssuePath();

    private sealed class GitHubNotFoundException : Exception;
}
