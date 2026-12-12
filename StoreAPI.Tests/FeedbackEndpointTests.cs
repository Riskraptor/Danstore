using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using StoreAPI.Feedback;
using Xunit;

namespace StoreAPI.Tests;

public sealed class FakeTracker : IIssueTracker
{
    public List<FeedbackIssue> Filed { get; } = [];
    public string? FailWith { get; set; }
    public string Status { get; set; } = "ok";

    public Task<FileResult> FileAsync(FeedbackIssue issue, CancellationToken ct)
    {
        if (FailWith is not null) throw new FeedbackDeliveryException(FailWith);
        Filed.Add(issue);
        return Task.FromResult(new FileResult(false));
    }

    public Task<string> CheckAsync(CancellationToken ct) => Task.FromResult(Status);
}

[Collection("Api")]
public class FeedbackEndpointTests
{
    private readonly ApiFixture _fx;
    public FeedbackEndpointTests(ApiFixture fx) => _fx = fx;

    private static readonly FeedbackOptions Configured = new("owner/repo", "test-token-not-real");

    private HttpClient Client(IIssueTracker tracker, FeedbackOptions? options = null, FeedbackLimiter? limiter = null, LogCapture? log = null)
    {
        var factory = _fx.Factory.WithWebHostBuilder(b => b.ConfigureServices(s =>
        {
            s.AddSingleton(tracker);
            s.AddSingleton(options ?? Configured);
            if (limiter is not null) s.AddSingleton(limiter);
            if (log is not null) s.AddSingleton<ILoggerProvider>(log);
        }));
        var client = factory.CreateClient(new() { AllowAutoRedirect = false });
        client.DefaultRequestHeaders.Add("X-DanStore-Secret", "test-shared-secret");
        client.DefaultRequestHeaders.Add("X-DanStore-Client-Ip", "203.0.113.7");
        return client;
    }

    private static object Report(string? id = null, string? website = null) => new
    {
        reportId = id ?? Guid.NewGuid().ToString(),
        kind = "app-report",
        reason = "wont-install",
        productId = "9NKSQGP7F2NH",
        appName = "WhatsApp",
        message = "It stops at 40 percent every time.",
        source = "app",
        errorCode = "0x80073CFD",
        website,
    };

    private static async Task<JsonElement> Json(HttpResponseMessage res) =>
        JsonDocument.Parse(await res.Content.ReadAsStringAsync()).RootElement;

    [Fact]
    public async Task Files_a_report_and_answers_ok()
    {
        var tracker = new FakeTracker();
        var res = await Client(tracker).PostAsJsonAsync("/api/feedback", Report());

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var body = await Json(res);
        Assert.True(body.GetProperty("ok").GetBoolean());
        Assert.False(body.GetProperty("grouped").GetBoolean());
        var issue = Assert.Single(tracker.Filed);
        Assert.Equal("Report: WhatsApp (9NKSQGP7F2NH) won't install, 0x80073CFD", issue.Title);
    }

    [Fact]
    public async Task Repeat_report_id_is_not_filed_twice()
    {
        var tracker = new FakeTracker();
        var client = Client(tracker);
        var id = Guid.NewGuid().ToString();

        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/feedback", Report(id))).StatusCode);
        var again = await client.PostAsJsonAsync("/api/feedback", Report(id));

        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.True((await Json(again)).GetProperty("ok").GetBoolean());
        Assert.Single(tracker.Filed);
    }

    // The app re-sends a report whose first answer it never got, and the backend restarted
    // in between: its memory of report ids is empty, but GitHub already has the report.
    [Fact]
    public async Task A_report_GitHub_already_has_is_answered_ok_and_not_filed_again_after_a_restart()
    {
        var id = Guid.NewGuid().ToString();
        var github = new GitHubIssueTrackerTests.Handler((r, _) =>
            GitHubIssueTrackerTests.IsSearch(r) ? GitHubIssueTrackerTests.Found(1)
            : GitHubIssueTrackerTests.Json(r.Method == HttpMethod.Get ? HttpStatusCode.OK : HttpStatusCode.Created,
                r.Method == HttpMethod.Get ? "[]" : "{\"number\":7}"));
        var tracker = new GitHubIssueTracker(new HttpClient(github), Configured, new FakeTimeProvider());

        var res = await Client(tracker).PostAsJsonAsync("/api/feedback", Report(id));

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.True((await Json(res)).GetProperty("ok").GetBoolean());
        Assert.Contains(github.Calls, c => c.Url.StartsWith("/search/issues?", StringComparison.Ordinal) && c.Url.Contains(id));
        Assert.DoesNotContain(github.Calls, c => c.Method == HttpMethod.Post);
    }

    [Fact]
    public async Task Failed_report_can_be_sent_again_with_the_same_id()
    {
        var tracker = new FakeTracker { FailWith = "github-down" };
        var client = Client(tracker);
        var id = Guid.NewGuid().ToString();

        var first = await client.PostAsJsonAsync("/api/feedback", Report(id));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, first.StatusCode);
        Assert.Equal("github-down", (await Json(first)).GetProperty("error").GetString());

        tracker.FailWith = null;
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/feedback", Report(id))).StatusCode);
        Assert.Single(tracker.Filed);
    }

    [Fact]
    public async Task Honeypot_pretends_success_and_files_nothing()
    {
        var tracker = new FakeTracker();
        var res = await Client(tracker).PostAsJsonAsync("/api/feedback", Report(website: "http://spam.test"));

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var body = await Json(res);
        Assert.True(body.GetProperty("ok").GetBoolean());
        Assert.False(body.GetProperty("grouped").GetBoolean());
        Assert.Empty(tracker.Filed);
    }

    [Fact]
    public async Task Not_configured_answers_503_not_set_up()
    {
        var tracker = new FakeTracker();
        var res = await Client(tracker, new FeedbackOptions(null, null)).PostAsJsonAsync("/api/feedback", Report());

        Assert.Equal(HttpStatusCode.ServiceUnavailable, res.StatusCode);
        var body = await Json(res);
        Assert.Equal("not-set-up", body.GetProperty("error").GetString());
        Assert.Equal(CouldNotSend, body.GetProperty("message").GetString());
        Assert.Empty(tracker.Filed);
    }

    // The code is for the app and the site; the words are the same plain ones whatever went wrong.
    private const string CouldNotSend = "We couldn't send your message just now. Please try again in a little while.";

    [Fact]
    public async Task Missing_settings_are_logged_once_at_start_up_and_again_when_a_report_is_turned_away()
    {
        var log = new LogCapture();
        var client = Client(new FakeTracker(), new FeedbackOptions(null, null), log: log);

        const string switchedOff = "Reports are switched off: DANSTORE_FEEDBACK_REPO / DANSTORE_FEEDBACK_TOKEN not set";
        Assert.Single(log.Entries, e => e.Level == LogLevel.Warning && e.Message == switchedOff);

        var res = await client.PostAsJsonAsync("/api/feedback", Report());
        Assert.Equal(HttpStatusCode.ServiceUnavailable, res.StatusCode);
        Assert.Contains(log.Entries, e => e.Level == LogLevel.Warning && e.Message.Contains("not-set-up"));
    }

    [Theory]
    [InlineData("github-refused")]
    [InlineData("github-down")]
    public async Task Tracker_failure_maps_to_503_with_its_code_and_plain_words(string reason)
    {
        var res = await Client(new FakeTracker { FailWith = reason }).PostAsJsonAsync("/api/feedback", Report());

        Assert.Equal(HttpStatusCode.ServiceUnavailable, res.StatusCode);
        var body = await Json(res);
        Assert.Equal(reason, body.GetProperty("error").GetString());
        Assert.Equal(CouldNotSend, body.GetProperty("message").GetString());
    }

    [Fact]
    public async Task A_long_error_text_is_cut_to_1000_characters_and_the_report_still_filed()
    {
        var tracker = new FakeTracker();
        var res = await Client(tracker).PostAsJsonAsync("/api/feedback", new
        {
            reportId = Guid.NewGuid().ToString(), kind = "problem", message = "The install stopped with an error.",
            source = "app", errorText = new string('e', 1000) + new string('f', 2000),
        });

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var issue = Assert.Single(tracker.Filed);
        var row = issue.Body.Split('\n').Single(l => l.StartsWith("| Error text |", StringComparison.Ordinal));
        Assert.Equal("| Error text | " + new string('e', 1000) + " |", row);
    }

    [Fact]
    public async Task Invalid_report_answers_400_in_plain_words()
    {
        var res = await Client(new FakeTracker()).PostAsJsonAsync("/api/feedback", new
        {
            reportId = Guid.NewGuid().ToString(), kind = "idea", message = "short", source = "web",
        });

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        var body = await Json(res);
        Assert.Equal("invalid", body.GetProperty("error").GetString());
        Assert.Equal("Please write at least 10 characters.", body.GetProperty("message").GetString());
    }

    [Fact]
    public async Task A_50000_character_message_is_refused_in_plain_words()
    {
        var tracker = new FakeTracker();
        var res = await Client(tracker).PostAsJsonAsync("/api/feedback", new
        {
            reportId = Guid.NewGuid().ToString(), kind = "idea", message = new string('x', 50_000), source = "web",
        });

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        var body = await Json(res);
        Assert.Equal("invalid", body.GetProperty("error").GetString());
        Assert.Equal("Please keep your message under 4,000 characters.", body.GetProperty("message").GetString());
        Assert.Empty(tracker.Filed);
    }

    [Fact]
    public async Task Failed_deliveries_never_use_up_the_allowance()
    {
        var tracker = new FakeTracker { FailWith = "github-down" };
        var client = Client(tracker, limiter: new FeedbackLimiter(new FakeTimeProvider()));

        for (var i = 0; i < 6; i++)
        {
            var res = await client.PostAsJsonAsync("/api/feedback", Report());
            Assert.Equal(HttpStatusCode.ServiceUnavailable, res.StatusCode);
            Assert.Equal("github-down", (await Json(res)).GetProperty("error").GetString());
        }

        tracker.FailWith = null;
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/feedback", Report())).StatusCode);
    }

    [Fact]
    public async Task Sixth_report_from_one_client_gets_429_with_retry_after()
    {
        var tracker = new FakeTracker();
        var client = Client(tracker, limiter: new FeedbackLimiter(new FakeTimeProvider()));

        for (var i = 0; i < 5; i++)
            Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/feedback", Report())).StatusCode);

        var sixth = await client.PostAsJsonAsync("/api/feedback", Report());
        Assert.Equal(HttpStatusCode.TooManyRequests, sixth.StatusCode);
        var body = await Json(sixth);
        Assert.Equal("too-many", body.GetProperty("error").GetString());
        Assert.Equal(3600, body.GetProperty("retryAfterSeconds").GetInt32());
        Assert.True(sixth.Headers.Contains("Retry-After"));
        Assert.Equal(5, tracker.Filed.Count);
    }

    [Fact]
    public async Task Status_reports_not_set_up_without_token()
    {
        var res = await Client(new FakeTracker(), new FeedbackOptions("owner/repo", null)).GetAsync("/api/feedback/status");

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var body = await Json(res);
        Assert.False(body.GetProperty("ready").GetBoolean());
        Assert.Equal("not-set-up", body.GetProperty("reason").GetString());
    }

    [Fact]
    public async Task The_11th_status_check_in_a_minute_from_one_client_gets_429()
    {
        var client = Client(new FakeTracker());
        for (var i = 0; i < 10; i++)
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/feedback/status")).StatusCode);

        var eleventh = await client.GetAsync("/api/feedback/status");
        Assert.Equal(HttpStatusCode.TooManyRequests, eleventh.StatusCode);
        Assert.True(eleventh.Headers.Contains("Retry-After"));

        // The limit is per client: someone else still gets an answer.
        client.DefaultRequestHeaders.Remove("X-DanStore-Client-Ip");
        client.DefaultRequestHeaders.Add("X-DanStore-Client-Ip", "198.51.100.4");
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/feedback/status")).StatusCode);
    }

    [Fact]
    public async Task Status_is_ready_when_the_tracker_says_ok_and_needs_the_secret()
    {
        var client = Client(new FakeTracker());
        var body = await Json(await client.GetAsync("/api/feedback/status"));
        Assert.True(body.GetProperty("ready").GetBoolean());
        Assert.Equal("ok", body.GetProperty("reason").GetString());

        var bare = _fx.Factory.CreateClient();
        Assert.Equal(HttpStatusCode.Forbidden, (await bare.GetAsync("/api/feedback/status")).StatusCode);
    }
}
