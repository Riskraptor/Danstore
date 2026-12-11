using System.Net;
using System.Text;
using System.Text.Json;
using DanStore.Core.Serialization;

namespace DanStore.Core.Feedback;

/// <summary>How the DanStore site answered a report.</summary>
public abstract record FeedbackSendResult
{
    private FeedbackSendResult() { }

    /// <summary>Filed. <paramref name="Grouped"/>: added to the same report from others.</summary>
    public sealed record Sent(bool Grouped) : FeedbackSendResult;

    /// <summary>Turned down, with the site's own words to show as they are.</summary>
    public sealed record Invalid(string Message) : FeedbackSendResult;

    /// <summary>Too many reports from here just now: try again after <paramref name="RetryAfter"/>.</summary>
    public sealed record TooMany(TimeSpan RetryAfter, string Message) : FeedbackSendResult;

    /// <summary>
    /// Couldn't be filed now, through no fault of the report: no connection
    /// (<see cref="Offline"/>), no answer in time (<see cref="Timeout"/>), or
    /// trouble at the site's end (its own word, such as "github-down", or "http-500";
    /// also "http-404" and the like, since the address is DanStore's own and those
    /// mean the site is being updated or set up).
    /// </summary>
    public sealed record Later(string Reason) : FeedbackSendResult
    {
        public const string Offline = "offline";
        public const string Timeout = "timeout";

        /// <summary>
        /// No answer came back. Offline, the try never reached the site; timed
        /// out, the site may have filed it all the same. Either way it goes again
        /// at the next chance with the same report id, which the site files once.
        /// </summary>
        public bool Unanswered => Reason is Offline or Timeout;
    }

    /// <summary>
    /// The site will never take this report, however often it's tried (413 or 422: it is
    /// about the report itself), so it isn't kept. <paramref name="Reason"/>: "http-413", say.
    /// </summary>
    public sealed record Rejected(string Reason) : FeedbackSendResult;

    /// <summary>
    /// From <see cref="FeedbackOutbox.SubmitAsync"/> only: it couldn't go now (as
    /// <see cref="Later"/>, for <paramref name="Reason"/>), and it couldn't be kept on this
    /// PC to go later either. Nothing of it is kept, so the form must stay open.
    /// </summary>
    public sealed record NotSaved(string Reason) : FeedbackSendResult;
}

/// <summary>The site's answer, as it writes it.</summary>
internal sealed class FeedbackAnswer
{
    public bool? Ok { get; set; }
    public bool? Grouped { get; set; }
    public string? Error { get; set; }
    public string? Message { get; set; }
    public int? RetryAfterSeconds { get; set; }
}

/// <summary>
/// Sends a report to the DanStore site, and only there: the site files it
/// for the DanStore team. DanStore itself holds no other address or key.
/// </summary>
public sealed class FeedbackClient(HttpClient http)
{
    public static string Endpoint => AppInfo.Website + "/api/feedback";

    public static string UserAgent => $"DanStore/{AppInfo.VersionText} (Windows)";

    /// <summary>
    /// How long to wait for the site's answer before trying later. Longer than the one try
    /// of up to 55 s the site's proxy gives a report, so a report still being filed isn't
    /// sent again alongside it.
    /// </summary>
    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(70);

    /// <summary>
    /// How long a send really waits: <see cref="Timeout"/>, or the HttpClient's own limit when
    /// that is shorter (it stops every request at that, whatever token is passed).
    /// </summary>
    public TimeSpan Wait => http.Timeout == System.Threading.Timeout.InfiniteTimeSpan || http.Timeout > Timeout ? Timeout : http.Timeout;

    public async Task<FeedbackSendResult> SendAsync(FeedbackReport report, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(Timeout);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, Endpoint)
            {
                Content = new StringContent(report.ToJson(), Encoding.UTF8, "application/json"),
            };
            // In place of the Store connection's own name (headers set here win over its defaults).
            request.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
            using var response = await http.SendAsync(request, timeout.Token).ConfigureAwait(false);
            var answer = await ReadAnswerAsync(response, timeout.Token).ConfigureAwait(false);
            return Read(response, answer);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new FeedbackSendResult.Later(FeedbackSendResult.Later.Timeout);
        }
        catch (HttpRequestException ex)
        {
            Log.Info($"Couldn't reach the DanStore site to send a report: {Log.Causes(ex)}");
            return new FeedbackSendResult.Later(FeedbackSendResult.Later.Offline);
        }
    }

    private static FeedbackSendResult Read(HttpResponseMessage response, FeedbackAnswer? answer)
    {
        var status = (int)response.StatusCode;
        if (response.IsSuccessStatusCode) return new FeedbackSendResult.Sent(answer?.Grouped == true);
        switch (response.StatusCode)
        {
            case HttpStatusCode.BadRequest:
                return new FeedbackSendResult.Invalid(Words(answer?.Message) ?? "Please check what you wrote and try again.");
            case HttpStatusCode.TooManyRequests:
                var wait = RetryAfter(response) ?? (answer?.RetryAfterSeconds is int seconds and > 0 ? TimeSpan.FromSeconds(seconds) : TimeSpan.FromHours(1));
                return new FeedbackSendResult.TooMany(wait, Words(answer?.Message) ?? "You've sent a lot of reports. Please try again later.");
            case HttpStatusCode.RequestEntityTooLarge or HttpStatusCode.UnprocessableEntity:
                // About this report itself: trying it again would only be turned away again.
                Log.Warn($"The DanStore site won't take a report from here: HTTP {status}");
                return new FeedbackSendResult.Rejected($"http-{status}");
            case HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed
                or HttpStatusCode.Gone:
                // The address is DanStore's own, so this is the site mid-update or wrongly set up
                // (say, the backend still on a version without /api/feedback): kept and tried again.
                Log.Warn($"The DanStore site turned a report away for now: HTTP {status}");
                return new FeedbackSendResult.Later($"http-{status}");
            default:
                // not-set-up, github-refused, github-down, any other trouble at the site's end.
                var reason = status >= 500 && Words(answer?.Error) is { } error ? error : $"http-{status}";
                Log.Warn($"The DanStore site didn't take a report: {reason}");
                return new FeedbackSendResult.Later(reason);
        }
    }

    private static TimeSpan? RetryAfter(HttpResponseMessage response)
    {
        if (response.Headers.RetryAfter is not { } header) return null;
        if (header.Delta is { } delta) return delta;
        if (header.Date is { } date) return date - DateTimeOffset.UtcNow is { Ticks: > 0 } left ? left : TimeSpan.Zero;
        return null;
    }

    private static async Task<FeedbackAnswer?> ReadAnswerAsync(HttpResponseMessage response, CancellationToken ct)
    {
        try
        {
            var text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            return string.IsNullOrWhiteSpace(text) ? null : JsonSerializer.Deserialize(text, CoreJson.Default.FeedbackAnswer);
        }
        catch (JsonException)
        {
            // A page from something in between (a proxy, a gateway): no words of the site's.
            return null;
        }
    }

    private static string? Words(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}
