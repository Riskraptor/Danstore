using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using StoreAPI.Feedback;
using Xunit;

namespace StoreAPI.Tests;

public class GitHubIssueTrackerTests
{
    /// <summary>A fake GitHub: records each call and answers with <paramref name="respond"/>.</summary>
    internal sealed class Handler(Func<HttpRequestMessage, string?, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<(HttpMethod Method, string Url, string? Body)> Calls { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);
            Calls.Add((request.Method, request.RequestUri!.PathAndQuery, body));
            return respond(request, body);
        }
    }

    internal static HttpResponseMessage Json(HttpStatusCode code, string json) =>
        new(code) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    internal static bool IsSearch(HttpRequestMessage r) => r.RequestUri!.AbsolutePath == "/search/issues";

    /// <summary>GitHub's search answer: how many issues mention the text.</summary>
    internal static HttpResponseMessage Found(int count) =>
        Json(HttpStatusCode.OK, JsonSerializer.Serialize(new { total_count = count, incomplete_results = false, items = Enumerable.Range(1, count).Select(i => new { number = i }) }));

    private static string OpenIssue(string updatedAt, string state = "open") =>
        JsonSerializer.Serialize(new { number = 12, state, updated_at = updatedAt });

    // Files one suggestion (creating issue 12), then returns the handler for a second, matching one.
    // Issue 12 then answers with cachedIssueJson, or with issueStatus / commentStatus when given.
    private static async Task<(Handler H, GitHubIssueTracker T)> WithCachedIssue(
        string cachedIssueJson, HttpStatusCode issueStatus = HttpStatusCode.OK, HttpStatusCode commentStatus = HttpStatusCode.Created)
    {
        var filed = false;
        var h = new Handler((r, _) =>
        {
            var path = r.RequestUri!.AbsolutePath;
            if (r.Method == HttpMethod.Post && path.EndsWith("/issues")) { var first = !filed; filed = true; return Json(HttpStatusCode.Created, first ? "{\"number\":12}" : "{\"number\":13}"); }
            if (!filed) return Json(HttpStatusCode.OK, "[]");
            if (r.Method == HttpMethod.Post && path.EndsWith("/issues/12/comments")) return Json(commentStatus, "{}");
            if (r.Method == HttpMethod.Post) return Json(HttpStatusCode.Created, "{}");
            if (path.EndsWith("/issues/12")) return Json(issueStatus, issueStatus == HttpStatusCode.OK ? cachedIssueJson : "{\"message\":\"gone\"}");
            if (path.EndsWith("/issues/13")) return Json(HttpStatusCode.OK, cachedIssueJson);
            return Json(HttpStatusCode.OK, "[]");
        });
        var t = Tracker(h);
        Assert.False((await t.FileAsync(Suggestion(), default)).Grouped);
        h.Calls.Clear();
        return (h, t);
    }

    [Fact]
    public async Task A_cached_issue_that_was_closed_is_not_reused()
    {
        var (h, t) = await WithCachedIssue(OpenIssue("1999-12-31T00:00:00Z", "closed"));
        Assert.False((await t.FileAsync(Suggestion(), default)).Grouped);
        Assert.DoesNotContain(h.Calls, c => c.Url.EndsWith("/comments"));
        Assert.Contains(h.Calls, c => c.Method == HttpMethod.Post && c.Url == "/repos/owner/repo/issues");
    }

    // Someone deleted the grouped issue on GitHub: 404 or, for a deleted issue, 410 Gone.
    [Theory]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.Gone)]
    public async Task A_cached_issue_that_was_deleted_is_forgotten_and_a_new_one_filed(HttpStatusCode status)
    {
        var (h, t) = await WithCachedIssue(OpenIssue("1999-12-31T00:00:00Z"), issueStatus: status);
        Assert.False((await t.FileAsync(Suggestion(), default)).Grouped);
        Assert.DoesNotContain(h.Calls, c => c.Url.EndsWith("/comments"));
        Assert.Contains(h.Calls, c => c.Method == HttpMethod.Post && c.Url == "/repos/owner/repo/issues");
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.Gone)]
    public async Task An_issue_deleted_just_before_the_comment_is_forgotten_and_a_new_one_filed(HttpStatusCode status)
    {
        var (h, t) = await WithCachedIssue(OpenIssue("1999-12-31T00:00:00Z"), commentStatus: status);
        Assert.False((await t.FileAsync(Suggestion(), default)).Grouped);
        Assert.Contains(h.Calls, c => c.Method == HttpMethod.Post && c.Url == "/repos/owner/repo/issues/12/comments");
        Assert.Contains(h.Calls, c => c.Method == HttpMethod.Post && c.Url == "/repos/owner/repo/issues");

        // The new issue is the one remembered now.
        h.Calls.Clear();
        await t.FileAsync(Suggestion(), default);
        Assert.Contains(h.Calls, c => c.Url.StartsWith("/repos/owner/repo/issues/13"));
    }

    [Fact]
    public async Task A_cached_issue_not_touched_for_30_days_is_not_reused()
    {
        var (h, t) = await WithCachedIssue(OpenIssue("1999-10-01T00:00:00Z"));
        Assert.False((await t.FileAsync(Suggestion(), default)).Grouped);
        Assert.DoesNotContain(h.Calls, c => c.Url.EndsWith("/comments"));
        Assert.Contains(h.Calls, c => c.Method == HttpMethod.Post && c.Url == "/repos/owner/repo/issues");
    }

    private static GitHubIssueTracker Tracker(Handler h, FeedbackOptions? o = null, LogCapture? log = null, TimeProvider? time = null) =>
        new(new HttpClient(h), o ?? new FeedbackOptions("owner/repo", "not-a-real-token"), time ?? new FakeTimeProvider(),
            log?.CreateLogger("GitHubIssueTracker"));

    [Fact]
    public async Task A_refusal_is_logged_with_its_status_path_and_message_but_never_the_token()
    {
        var log = new LogCapture();
        var h = new Handler((_, _) => Json(HttpStatusCode.Unauthorized,
            "{\"message\":\"Bad credentials\",\"documentation_url\":\"https://docs.github.com/rest\"}"));

        var e = await Assert.ThrowsAsync<FeedbackDeliveryException>(() => Tracker(h, log: log).FileAsync(Suggestion(), default));

        Assert.Equal("github-refused", e.Reason); // what the client gets back is unchanged
        Assert.Contains(log.Entries, l => l.Level == LogLevel.Warning
            && l.Message.Contains("401") && l.Message.Contains("GET /issues") && l.Message.Contains("Bad credentials"));
        Assert.DoesNotContain("not-a-real-token", log.Text);
        Assert.DoesNotContain("Bearer", log.Text);
        Assert.DoesNotContain("labels=", log.Text); // the path, without its query
    }

    [Fact]
    public async Task GitHubs_message_is_cut_to_200_characters_in_the_log()
    {
        var log = new LogCapture();
        var said = new string('m', 199) + "Xtail" + new string('z', 300);
        var h = new Handler((_, _) => Json(HttpStatusCode.UnprocessableEntity, JsonSerializer.Serialize(new { message = said })));

        await Assert.ThrowsAsync<FeedbackDeliveryException>(() => Tracker(h, log: log).FileAsync(Suggestion(), default));

        Assert.Contains(log.Entries, l => l.Message.Contains("422") && l.Message.Contains(new string('m', 199) + "X"));
        Assert.DoesNotContain("Xt", log.Text);
    }

    [Fact]
    public async Task GitHubs_message_is_never_cut_inside_a_character()
    {
        var log = new LogCapture();
        // An emoji takes two UTF-16 units; this one straddles the 200-character cut.
        var said = new string('m', 199) + "😀" + new string('z', 300);
        var h = new Handler((_, _) => Json(HttpStatusCode.UnprocessableEntity, JsonSerializer.Serialize(new { message = said })));

        await Assert.ThrowsAsync<FeedbackDeliveryException>(() => Tracker(h, log: log).FileAsync(Suggestion(), default));

        var lines = log.Entries.Where(l => l.Message.Contains("422")).Select(l => l.Message).ToList();
        Assert.NotEmpty(lines);
        Assert.All(lines, line =>
        {
            Assert.Contains(new string('m', 199), line);
            Assert.False(line.Contains('\uD83D'), "half an emoji was logged");
            Assert.DoesNotContain("zz", line);
        });
    }

    private static FeedbackIssue Suggestion(string name = "Notion", string? reportId = null) => FeedbackIssue.Compose(new FeedbackRequest
    {
        ReportId = reportId ?? Guid.NewGuid().ToString(), Kind = "app-suggestion", AppName = name,
        Message = "Please add this one.", Source = "web",
    });

    // After a restart the backend has forgotten which report ids it filed, so it asks GitHub.
    [Fact]
    public async Task A_report_whose_id_GitHub_already_has_is_not_filed_again()
    {
        var id = Guid.NewGuid().ToString();
        var h = new Handler((r, _) => IsSearch(r) ? Found(1) : r.Method == HttpMethod.Get ? Json(HttpStatusCode.OK, "[]") : Json(HttpStatusCode.Created, "{\"number\":7}"));

        await Tracker(h).FileAsync(Suggestion(reportId: id), default);

        var search = Assert.Single(h.Calls, c => c.Url.StartsWith("/search/issues?", StringComparison.Ordinal));
        // Issues only: a GitHub App's token is refused a search that could also match pull requests.
        Assert.Contains("q=repo:owner/repo+%22" + id + "%22+in:body,comments+is:issue", search.Url);
        Assert.DoesNotContain(h.Calls, c => c.Method == HttpMethod.Post);
    }

    [Fact]
    public async Task A_report_GitHub_has_never_seen_is_filed()
    {
        var id = Guid.NewGuid().ToString();
        var h = new Handler((r, _) => IsSearch(r) ? Found(0) : r.Method == HttpMethod.Get ? Json(HttpStatusCode.OK, "[]") : Json(HttpStatusCode.Created, "{\"number\":7}"));

        Assert.False((await Tracker(h).FileAsync(Suggestion(reportId: id), default)).Grouped);

        Assert.Contains(h.Calls, c => c.Url.StartsWith("/search/issues?", StringComparison.Ordinal) && c.Url.Contains(id));
        var post = Assert.Single(h.Calls, c => c.Method == HttpMethod.Post);
        Assert.Equal("/repos/owner/repo/issues", post.Url);
        Assert.Contains(id, post.Body); // the id is in the body, so the next search can find it
    }

    [Fact]
    public async Task When_the_search_fails_the_report_is_filed_anyway_and_a_warning_logged()
    {
        var log = new LogCapture();
        var id = Guid.NewGuid().ToString();
        var h = new Handler((r, _) =>
            IsSearch(r) ? Json(HttpStatusCode.Forbidden, "{\"message\":\"API rate limit exceeded\"}")
            : r.Method == HttpMethod.Get ? Json(HttpStatusCode.OK, "[]")
            : Json(HttpStatusCode.Created, "{\"number\":7}"));

        Assert.False((await Tracker(h, log: log).FileAsync(Suggestion(reportId: id), default)).Grouped);

        Assert.Single(h.Calls, c => c.Method == HttpMethod.Post && c.Url == "/repos/owner/repo/issues");
        Assert.Contains(log.Entries, l => l.Level == LogLevel.Warning && l.Message.Contains(id) && l.Message.Contains("filing it anyway"));
    }

    [Fact]
    public async Task Creates_an_issue_when_nothing_matches()
    {
        var h = new Handler((r, _) => r.Method == HttpMethod.Get ? Json(HttpStatusCode.OK, "[]") : Json(HttpStatusCode.Created, "{\"number\":7}"));
        var result = await Tracker(h).FileAsync(Suggestion(), default);

        Assert.False(result.Grouped);
        Assert.Contains(h.Calls, c => c.Method == HttpMethod.Get && c.Url.Contains("labels=app-suggestion") && c.Url.Contains("per_page=100") && c.Url.Contains("since=1999-12-02T"));
        var post = Assert.Single(h.Calls, c => c.Method == HttpMethod.Post);
        Assert.Equal("/repos/owner/repo/issues", post.Url);
        Assert.Contains("Suggest an app: Notion", post.Body);
    }

    [Fact]
    public async Task Repeat_becomes_a_comment_and_counts_reports()
    {
        var first = Suggestion();
        var marker = FeedbackIssue.Marker(first.GroupKey!);
        var h = new Handler((r, _) =>
            r.Method != HttpMethod.Get ? Json(HttpStatusCode.Created, "{}")
            : r.RequestUri!.AbsolutePath.EndsWith("/issues/12") ? Json(HttpStatusCode.OK, OpenIssue("1999-12-20T00:00:00Z"))
            : Json(HttpStatusCode.OK, JsonSerializer.Serialize(new[] { new { number = 12, comments = 2, body = "text\n" + marker + "\n" } })));
        var tracker = Tracker(h);

        Assert.True((await tracker.FileAsync(Suggestion(" notion"), default)).Grouped);
        var comment = Assert.Single(h.Calls, c => c.Method == HttpMethod.Post);
        Assert.Equal("/repos/owner/repo/issues/12/comments", comment.Url);
        Assert.Contains("Seen again (4 reports in all)", comment.Body);

        // The second repeat is found in memory: no new look through the open issues, just a check that
        // the issue is still open. (Each new report id is still searched for once: see the search tests.)
        var listings = h.Calls.Count(c => c.Method == HttpMethod.Get && c.Url.StartsWith("/repos/owner/repo/issues?", StringComparison.Ordinal));
        Assert.True((await tracker.FileAsync(Suggestion("NOTION"), default)).Grouped);
        Assert.Equal(listings, h.Calls.Count(c => c.Method == HttpMethod.Get && c.Url.StartsWith("/repos/owner/repo/issues?", StringComparison.Ordinal)));
        Assert.Contains("Seen again (5 reports in all)", h.Calls[^1].Body);
    }

    // One page of open issues from someone else's reports.
    private static object[] OtherReports(int count, int first = 1000) =>
        Enumerable.Range(first, count)
            .Select(i => (object)new { number = i, comments = 0, body = "other\n" + FeedbackIssue.Marker("suggest:other" + i) + "\n" })
            .ToArray();

    private static bool IsListing(HttpRequestMessage r) =>
        r.Method == HttpMethod.Get && r.RequestUri!.PathAndQuery.StartsWith("/repos/owner/repo/issues?", StringComparison.Ordinal);

    [Fact]
    public async Task Grouping_finds_an_earlier_report_on_the_second_page()
    {
        var marker = FeedbackIssue.Marker(Suggestion().GroupKey!);
        var h = new Handler((r, _) =>
        {
            if (r.Method == HttpMethod.Post) return Json(HttpStatusCode.Created, "{\"number\":5}");
            if (!IsListing(r)) return Json(HttpStatusCode.OK, "{\"total_count\":0,\"items\":[]}");
            var query = r.RequestUri!.Query;
            return Json(HttpStatusCode.OK, JsonSerializer.Serialize(
                query.Contains("&page=1") ? OtherReports(100)
                : query.Contains("&page=2") ? [new { number = 77, comments = 1, body = "text\n" + marker + "\n" }]
                : Array.Empty<object>()));
        });

        Assert.True((await Tracker(h).FileAsync(Suggestion(), default)).Grouped);

        Assert.Equal(2, h.Calls.Count(c => c.Url.StartsWith("/repos/owner/repo/issues?", StringComparison.Ordinal)));
        Assert.Contains(h.Calls, c => c.Url.Contains("per_page=100") && c.Url.Contains("&page=2"));
        var post = Assert.Single(h.Calls, c => c.Method == HttpMethod.Post);
        Assert.Equal("/repos/owner/repo/issues/77/comments", post.Url);
    }

    [Fact]
    public async Task Grouping_looks_through_at_most_ten_pages_then_says_so_and_files_a_new_issue()
    {
        var log = new LogCapture();
        var h = new Handler((r, _) =>
            r.Method == HttpMethod.Post ? Json(HttpStatusCode.Created, "{\"number\":5}")
            : IsListing(r) ? Json(HttpStatusCode.OK, JsonSerializer.Serialize(OtherReports(100)))
            : Json(HttpStatusCode.OK, "{\"total_count\":0,\"items\":[]}"));

        Assert.False((await Tracker(h, log: log).FileAsync(Suggestion(), default)).Grouped);

        Assert.Equal(10, h.Calls.Count(c => c.Url.StartsWith("/repos/owner/repo/issues?", StringComparison.Ordinal)));
        Assert.Contains(h.Calls, c => c.Url.Contains("&page=10"));
        Assert.Contains(log.Entries, l => l.Level == LogLevel.Warning
            && l.Message == "Looked through 1,000 open reports and didn't find an earlier one; filing a new one");
        Assert.Single(h.Calls, c => c.Method == HttpMethod.Post && c.Url == "/repos/owner/repo/issues");
    }

    [Fact]
    public async Task A_page_of_open_reports_that_isnt_a_list_is_logged_and_a_new_issue_filed()
    {
        var log = new LogCapture();
        var h = new Handler((r, _) =>
            r.Method == HttpMethod.Post ? Json(HttpStatusCode.Created, "{\"number\":5}")
            : IsListing(r) ? Json(HttpStatusCode.OK, r.RequestUri!.Query.Contains("&page=1") ? JsonSerializer.Serialize(OtherReports(100)) : "{\"message\":\"odd\"}")
            : Json(HttpStatusCode.OK, "{\"total_count\":0,\"items\":[]}"));

        Assert.False((await Tracker(h, log: log).FileAsync(Suggestion(), default)).Grouped);

        Assert.Contains(log.Entries, l => l.Level == LogLevel.Warning
            && l.Message == "GitHub's page 2 of open reports wasn't a list; filing a new one");
        Assert.Single(h.Calls, c => c.Method == HttpMethod.Post && c.Url == "/repos/owner/repo/issues");
    }

    // A failed download reported twice from the app: same app, same reason, same error code.
    [Fact]
    public async Task Two_reports_of_one_app_with_the_same_reason_and_code_make_one_issue_and_one_seen_again_comment()
    {
        static FeedbackIssue WontInstall(string id) => FeedbackIssue.Compose(new FeedbackRequest
        {
            ReportId = id, Kind = "app-report", Reason = "wont-install", ProductId = "9NKSQGP7F2NH", AppName = "WhatsApp",
            ErrorCode = "0x80073CFD", ErrorText = "The package could not be installed.", Message = "It stops at 40 percent every time.",
            Source = "app", AppVersion = "1.2.0",
        });
        string first = Guid.NewGuid().ToString(), second = Guid.NewGuid().ToString();
        var h = new Handler((r, _) =>
        {
            var path = r.RequestUri!.AbsolutePath;
            if (IsSearch(r)) return Found(0);
            if (r.Method == HttpMethod.Post && path == "/repos/owner/repo/issues") return Json(HttpStatusCode.Created, "{\"number\":21}");
            if (r.Method == HttpMethod.Post) return Json(HttpStatusCode.Created, "{}");
            if (path == "/repos/owner/repo/issues/21")
                return Json(HttpStatusCode.OK, JsonSerializer.Serialize(new { number = 21, state = "open", updated_at = "1999-12-31T23:00:00Z" }));
            return Json(HttpStatusCode.OK, "[]");
        });
        var tracker = Tracker(h);

        Assert.False((await tracker.FileAsync(WontInstall(first), default)).Grouped);
        Assert.True((await tracker.FileAsync(WontInstall(second), default)).Grouped);

        var created = Assert.Single(h.Calls, c => c.Method == HttpMethod.Post && c.Url == "/repos/owner/repo/issues");
        Assert.Equal("Report: WhatsApp (9NKSQGP7F2NH) won't install, 0x80073CFD",
            JsonDocument.Parse(created.Body!).RootElement.GetProperty("title").GetString());
        var comment = Assert.Single(h.Calls, c => c.Method == HttpMethod.Post && c.Url == "/repos/owner/repo/issues/21/comments");
        var said = JsonDocument.Parse(comment.Body!).RootElement.GetProperty("body").GetString()!;
        Assert.StartsWith("Seen again (2 reports in all)", said);
        Assert.Contains("| Report id | " + second + " |", said); // so a search for the id finds the comment
        Assert.DoesNotContain("danstore-group", said);
    }

    [Fact]
    public async Task A_quoted_marker_in_the_middle_of_a_body_is_not_a_match()
    {
        var key = Suggestion().GroupKey!;
        var h = new Handler((r, _) => r.Method == HttpMethod.Get
            ? Json(HttpStatusCode.OK, JsonSerializer.Serialize(new[] { new { number = 3, comments = 0, body = FeedbackIssue.Marker(key) + "\nmore text after" } }))
            : Json(HttpStatusCode.Created, "{\"number\":9}"));
        Assert.False((await Tracker(h).FileAsync(Suggestion(), default)).Grouped);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, "github-refused")]
    [InlineData(HttpStatusCode.Forbidden, "github-refused")]
    [InlineData(HttpStatusCode.InternalServerError, "github-down")]
    [InlineData(HttpStatusCode.BadGateway, "github-down")]
    public async Task Maps_github_failures_to_a_reason(HttpStatusCode status, string reason)
    {
        var h = new Handler((_, _) => Json(status, "{}"));
        var e = await Assert.ThrowsAsync<FeedbackDeliveryException>(() => Tracker(h).FileAsync(Suggestion(), default));
        Assert.Equal(reason, e.Reason);
    }

    [Fact]
    public async Task A_network_failure_is_github_down()
    {
        var h = new Handler((_, _) => throw new HttpRequestException("offline"));
        var e = await Assert.ThrowsAsync<FeedbackDeliveryException>(() => Tracker(h).FileAsync(Suggestion(), default));
        Assert.Equal("github-down", e.Reason);
    }

    // Counts GitHub calls; each one waits until the test lets it answer.
    private sealed class GatedHandler(Task until, HttpStatusCode status) : HttpMessageHandler
    {
        private int _calls;
        public int Calls => Volatile.Read(ref _calls);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Interlocked.Increment(ref _calls);
            await until;
            return Json(status, status == HttpStatusCode.OK ? "[]" : "{\"message\":\"no\"}");
        }
    }

    [Fact]
    public async Task Fifty_status_checks_make_one_GitHub_call_and_its_answer_is_kept_for_five_minutes()
    {
        var clock = new FakeTimeProvider();
        var answer = new TaskCompletionSource();
        var h = new GatedHandler(answer.Task, HttpStatusCode.OK);
        var t = new GitHubIssueTracker(new HttpClient(h), new FeedbackOptions("owner/repo", "not-a-real-token"), clock);

        // All fifty arrive while the first call is still out: they share it.
        var checks = Enumerable.Range(0, 50).Select(_ => t.CheckAsync(default)).ToList();
        answer.SetResult();
        Assert.All(await Task.WhenAll(checks), r => Assert.Equal("ok", r));
        Assert.Equal(1, h.Calls);

        clock.Advance(TimeSpan.FromMinutes(4) + TimeSpan.FromSeconds(59));
        Assert.Equal("ok", await t.CheckAsync(default));
        Assert.Equal(1, h.Calls);

        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal("ok", await t.CheckAsync(default));
        Assert.Equal(2, h.Calls);
    }

    // The check asks GitHub after leaving its lock, so a caller arriving meanwhile is never held up by it.
    [Fact]
    public async Task The_status_check_asks_GitHub_outside_its_lock()
    {
        GitHubIssueTracker? tracker = null;
        Task<string>? shared = null;
        bool? secondCallerWaited = null;
        var h = new Handler((_, _) =>
        {
            // Reached on the first caller's own thread, without a pause on the way. The second
            // call itself returns at once, handing back the check in flight to wait on.
            var second = Task.Run(() => { shared = tracker!.CheckAsync(default); });
            secondCallerWaited ??= !second.Wait(TimeSpan.FromSeconds(5));
            return Json(HttpStatusCode.OK, "[]");
        });
        tracker = Tracker(h);

        Assert.Equal("ok", await tracker.CheckAsync(default));
        Assert.False(secondCallerWaited, "the second caller waited for the lock while GitHub was asked");
        Assert.Equal("ok", await shared!);
        Assert.Single(h.Calls); // it shared the first check
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, "github-refused")]
    [InlineData(HttpStatusCode.ServiceUnavailable, "github-down")]
    public async Task A_failed_status_check_is_kept_for_one_minute(HttpStatusCode status, string reason)
    {
        var clock = new FakeTimeProvider();
        var h = new GatedHandler(Task.CompletedTask, status);
        var t = new GitHubIssueTracker(new HttpClient(h), new FeedbackOptions("owner/repo", "not-a-real-token"), clock);

        Assert.Equal(reason, await t.CheckAsync(default));
        clock.Advance(TimeSpan.FromSeconds(59));
        Assert.Equal(reason, await t.CheckAsync(default));
        Assert.Equal(1, h.Calls);

        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(reason, await t.CheckAsync(default));
        Assert.Equal(2, h.Calls);
    }

    [Fact]
    public async Task Check_reports_each_state_and_sends_the_headers_without_leaking_the_token()
    {
        var h = new Handler((r, _) =>
        {
            Assert.Equal("2022-11-28", r.Headers.GetValues("X-GitHub-Api-Version").Single());
            Assert.Contains("application/vnd.github+json", r.Headers.Accept.ToString());
            return Json(HttpStatusCode.OK, "[]");
        });
        Assert.Equal("ok", await Tracker(h).CheckAsync(default));
        Assert.Equal("not-set-up", await Tracker(h, new FeedbackOptions("owner/repo", null)).CheckAsync(default));
        Assert.Equal("github-refused", await Tracker(new Handler((_, _) => Json(HttpStatusCode.Unauthorized, "{}"))).CheckAsync(default));
        Assert.DoesNotContain("not-a-real-token", new FeedbackOptions("o/r", "not-a-real-token").ToString());
    }
}
