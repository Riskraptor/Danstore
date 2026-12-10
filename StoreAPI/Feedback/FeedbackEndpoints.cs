using System.Text.Json;

namespace StoreAPI.Feedback;

/// <summary>
/// POST /api/feedback files a report as a private GitHub issue; GET
/// /api/feedback/status says whether that is set up and working. Both sit
/// behind the shared-secret middleware: the website proxy adds the secret
/// and the app reaches the endpoint through the proxy.
/// </summary>
public static class FeedbackEndpoints
{
    private const int MaxBodyBytes = 256 * 1024;

    public static WebApplication MapFeedback(this WebApplication app, Func<HttpContext, string> clientKey)
    {
        app.MapPost("/api/feedback", async (HttpContext ctx, FeedbackOptions options, FeedbackLimiter limiter,
            IIssueTracker tracker, ILoggerFactory loggers) =>
        {
            var log = loggers.CreateLogger("DanStore.Feedback");

            FeedbackRequest? raw;
            try
            {
                if (ctx.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } size)
                    size.MaxRequestBodySize = MaxBodyBytes;
                raw = await ctx.Request.ReadFromJsonAsync<FeedbackRequest>(ctx.RequestAborted);
            }
            catch (Exception e) when (e is JsonException or BadHttpRequestException or InvalidOperationException)
            {
                return Invalid("That didn't come through properly. Please try again.");
            }
            if (raw is null) return Invalid("That didn't come through properly. Please try again.");

            // The honeypot: a person never sees this field. A filled one is a
            // bot, which gets a cheerful answer and nothing is filed.
            if (!string.IsNullOrWhiteSpace(raw.Website))
                return Results.Json(new { ok = true, grouped = false });

            var (value, error) = FeedbackValidator.Validate(raw);
            if (value is null) return Invalid(error ?? "Please check what you wrote and try again.");

            if (!options.IsConfigured)
            {
                log.LogWarning("Report not delivered: not-set-up (DANSTORE_FEEDBACK_REPO / DANSTORE_FEEDBACK_TOKEN not set)");
                return NotDelivered("not-set-up");
            }

            // A repeat of a report we already handled (a double-click, or an
            // app re-sending after a timeout that did succeed) is answered
            // "ok" without filing it again, and without using up the quota.
            var reportId = value.ReportId!;
            if (limiter.SeenRecently(reportId)) return Results.Json(new { ok = true, grouped = false });

            var client = clientKey(ctx);
            if (!limiter.TryAcquire(client, out var retryAfter))
            {
                limiter.Forget(reportId);
                var seconds = (int)Math.Ceiling(retryAfter.TotalSeconds);
                ctx.Response.Headers["Retry-After"] = seconds.ToString();
                return Results.Json(new
                {
                    error = "too-many",
                    retryAfterSeconds = seconds,
                    message = $"You've sent a lot of reports. Please try again in {Wait(retryAfter)}.",
                }, statusCode: StatusCodes.Status429TooManyRequests);
            }

            var filed = false;
            try
            {
                var result = await tracker.FileAsync(FeedbackIssue.Compose(value), ctx.RequestAborted);
                filed = true;
                return Results.Json(new { ok = true, grouped = result.Grouped });
            }
            catch (FeedbackDeliveryException e)
            {
                log.LogWarning("Report not delivered: {Reason}", e.Reason);
                return NotDelivered(e.Reason);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                log.LogError(e, "Report not delivered: unexpected error");
                return NotDelivered(FeedbackDeliveryException.Down);
            }
            finally
            {
                // Not filed means the sender may try again with the same id.
                // The allowance goes back too: an outage is not the sender's fault.
                if (!filed)
                {
                    limiter.Forget(reportId);
                    limiter.Release(client);
                }
            }
        });

        app.MapGet("/api/feedback/status", async (HttpContext ctx, FeedbackOptions options, IIssueTracker tracker) =>
        {
            var reason = options.IsConfigured ? await tracker.CheckAsync(ctx.RequestAborted) : "not-set-up";
            return Results.Json(new { ready = reason == "ok", reason });
        });

        return app;
    }

    private static IResult Invalid(string message) =>
        Results.Json(new { error = "invalid", message }, statusCode: StatusCodes.Status400BadRequest);

    private static IResult NotDelivered(string reason) => Results.Json(new
    {
        error = reason,
        message = reason switch
        {
            "not-set-up" => "Reports can't be sent from here yet. Please try again later.",
            FeedbackDeliveryException.Refused => "Reports can't be received right now. Please try again later.",
            _ => "We couldn't send your report just now. Please try again in a little while.",
        },
    }, statusCode: StatusCodes.Status503ServiceUnavailable);

    private static string Wait(TimeSpan span) =>
        span.TotalMinutes < 1 ? "a minute"
        : span.TotalHours < 1 ? $"about {(int)Math.Ceiling(span.TotalMinutes)} minutes"
        : span.TotalHours < 2 ? "about an hour"
        : $"about {(int)Math.Ceiling(span.TotalHours)} hours";
}
