using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using DanStore.Core;
using DanStore.Core.Feedback;
using DanStore.Core.Serialization;
using DanStore.Core.Settings;
using DanStore.Core.Store;

namespace DanStore.Tests;

/// <summary>
/// Reports and suggestions from the app: what is sent to the DanStore site
/// (and only there), how each answer is read, the outbox that keeps a report
/// the site couldn't take and sends it later, and the log that goes with a
/// report without the person's name in it. A pretend site and a pretend
/// clock; no real network.
/// </summary>
public sealed class FeedbackTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("danstore-feedback-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); }
        catch (IOException) { }
    }

    /// <summary>The DanStore site, pretend: answers as told, and keeps what was posted.</summary>
    private sealed class FakeSite : HttpMessageHandler
    {
        private readonly object _gate = new();
        private readonly List<(HttpRequestMessage Request, string Body)> _posts = [];

        /// <summary>The answer to the next post; throwing is a connection that failed.</summary>
        public Func<HttpResponseMessage> Answer { get; set; } = () => Json(HttpStatusCode.OK, """{"ok":true,"grouped":false}""");

        public TimeSpan Delay { get; set; }

        /// <summary>While set, each post waits for it before it's answered.</summary>
        public Task? Hold { get; set; }

        public List<(HttpRequestMessage Request, string Body)> Posts
        {
            get { lock (_gate) return [.. _posts]; }
        }

        /// <summary>The report id of every post, in order.</summary>
        public List<string> PostedIds => Posts.Select(p => JsonDocument.Parse(p.Body).RootElement.GetProperty("reportId").GetString()!).ToList();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
            lock (_gate) _posts.Add((request, body));
            if (Delay > TimeSpan.Zero) await Task.Delay(Delay, ct);
            if (Hold is { } hold) await hold.WaitAsync(ct);
            return Answer();
        }
    }

    /// <summary>A clock that moves only when told. Setting <see cref="Now"/> sets off no timer; <see cref="Advance"/> does.</summary>
    private sealed class ManualTime : TimeProvider
    {
        private readonly List<ManualTimer> _timers = [];

        public DateTimeOffset Now { get; set; } = new(2026, 12, 10, 9, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;

        /// <summary>How many timers are running.</summary>
        public int Timers
        {
            get { lock (_timers) return _timers.Count; }
        }

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new ManualTimer(this, callback, state, Now + dueTime, period);
            lock (_timers) _timers.Add(timer);
            return timer;
        }

        /// <summary>
        /// Moves the clock on, and sets off each timer whose time has come. A real timer keeps
        /// its own count, not the wall clock: with <paramref name="timersAhead"/> it goes off
        /// while the wall clock still reads that much before its time.
        /// </summary>
        public void Advance(TimeSpan by, TimeSpan timersAhead = default)
        {
            Now += by;
            List<ManualTimer> due;
            lock (_timers) due = _timers.Where(t => t.Next <= Now + timersAhead).ToList();
            foreach (var timer in due) timer.Fire();
        }

        private sealed class ManualTimer(ManualTime clock, TimerCallback callback, object? state, DateTimeOffset next, TimeSpan period) : ITimer
        {
            public DateTimeOffset Next { get; private set; } = next;

            public void Fire()
            {
                Next = period > TimeSpan.Zero ? Next + period : DateTimeOffset.MaxValue;
                callback(state);
            }

            public bool Change(TimeSpan dueTime, TimeSpan period) => throw new NotSupportedException();

            public void Dispose()
            {
                lock (clock._timers) clock._timers.Remove(this);
            }

            public ValueTask DisposeAsync()
            {
                Dispose();
                return ValueTask.CompletedTask;
            }
        }
    }

    private static async Task Until(Func<bool> condition, int seconds = 10)
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException("Condition not met in time.");
            await Task.Delay(10);
        }
    }

    private static HttpResponseMessage Json(HttpStatusCode status, string body) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static HttpResponseMessage GithubDown() =>
        Json(HttpStatusCode.ServiceUnavailable, """{"error":"github-down","message":"We couldn't send your message just now. Please try again in a little while."}""");

    private static FeedbackReport Problem(string message = "The Downloads page froze after a failed install.") =>
        FeedbackReport.Create(FeedbackKind.Problem, message);

    private (FakeSite Site, ManualTime Time, FeedbackOutbox Outbox) Outbox(Func<HttpResponseMessage>? answer = null)
    {
        var site = new FakeSite();
        if (answer is not null) site.Answer = answer;
        var time = new ManualTime();
        return (site, time, new FeedbackOutbox(Path.Combine(_dir, "feedback-outbox.json"), new FeedbackClient(new HttpClient(site)), time));
    }

    // ── What is sent ────────────────────────────────────────────────────

    [Fact]
    public void Report_json_matches_the_backend_contract()
    {
        var report = FeedbackReport.Create(FeedbackKind.AppReport, "  It says it installed, but it isn't in the Start menu.  ",
            reason: FeedbackReason.WontInstall, productId: "9NBLGGH5R558", appName: "Microsoft To Do", contact: "someone@example.com",
            errorCode: "Error code 0x80073CFD", errorText: "Windows couldn't install it.", log: "2026-12-10 09:00:00.000 INFO Started");

        using var json = JsonDocument.Parse(report.ToJson());
        var root = json.RootElement;
        // The names the site reads (StoreAPI/Feedback/FeedbackRequest), in camelCase. Never "website": that's the bot trap.
        Assert.Equal(
            ["reportId", "kind", "reason", "productId", "appName", "message", "contact", "source", "appVersion", "windowsVersion", "errorCode", "errorText", "log"],
            root.EnumerateObject().Select(p => p.Name));
        Assert.True(Guid.TryParse(root.GetProperty("reportId").GetString(), out _));
        Assert.Equal("app-report", root.GetProperty("kind").GetString());
        Assert.Equal("wont-install", root.GetProperty("reason").GetString());
        Assert.Equal("9NBLGGH5R558", root.GetProperty("productId").GetString());
        Assert.Equal("Microsoft To Do", root.GetProperty("appName").GetString());
        Assert.Equal("It says it installed, but it isn't in the Start menu.", root.GetProperty("message").GetString());
        Assert.Equal("app", root.GetProperty("source").GetString());
        Assert.Equal(AppInfo.VersionText, root.GetProperty("appVersion").GetString());
        Assert.InRange(root.GetProperty("windowsVersion").GetString()!.Length, 1, 80);
        Assert.Equal("Error code 0x80073CFD", root.GetProperty("errorCode").GetString());

        // What isn't there isn't sent; each report has its own id.
        var idea = FeedbackReport.Create(FeedbackKind.Idea, "A dark tile for the Home page would be lovely.");
        using var plain = JsonDocument.Parse(idea.ToJson());
        Assert.Equal(["reportId", "kind", "message", "source", "appVersion", "windowsVersion"], plain.RootElement.EnumerateObject().Select(p => p.Name));
        Assert.NotEqual(report.ReportId, idea.ReportId);

        // Every kind and reason in the site's words.
        Assert.Equal(["app-report", "problem", "app-suggestion", "idea"],
            Enum.GetValues<FeedbackKind>().Select(k => FeedbackReport.Create(k, "0123456789").Kind));
        Assert.Equal(["wont-install", "wrong-info", "harmful", "other"],
            Enum.GetValues<FeedbackReason>().Select(r => FeedbackReport.Create(FeedbackKind.AppReport, "0123456789", reason: r).Reason));
    }

    [Fact]
    public void A_long_log_keeps_its_end_and_the_error_fits_the_sites_limits()
    {
        var log = "first line\n" + new string('x', 70_000) + "\nthe line that explains it";
        var report = FeedbackReport.Create(FeedbackKind.Problem, "It stopped halfway through.", errorCode: new string('C', 60), errorText: new string('e', 1200), log: log);
        Assert.Equal(65_536, report.Log!.Length);
        Assert.EndsWith("the line that explains it", report.Log);
        Assert.Equal(40, report.ErrorCode!.Length);
        Assert.Equal(1000, report.ErrorText!.Length);

        // The form shows the error the same way, so what it shows is what goes.
        Assert.Equal(report.ErrorCode, FeedbackReport.ErrorCodeAsSent(new string('C', 60)));
        Assert.Equal(report.ErrorText, FeedbackReport.ErrorTextAsSent(new string('e', 1200)));
        Assert.Null(FeedbackReport.ErrorTextAsSent("   "));
    }

    [Fact]
    public void An_error_cut_where_a_space_falls_is_sent_exactly_as_the_form_shows_it()
    {
        // The 1,000th character (and the 40th of the code) is a space, so the cut ends on one.
        var text = new string('e', 999) + " and the rest of the explanation";
        var code = new string('C', 39) + " 0x80073CFD";

        // The form shows these...
        var shownText = FeedbackReport.ErrorTextAsSent(text)!;
        var shownCode = FeedbackReport.ErrorCodeAsSent(code)!;
        // ...and builds the report from them.
        var report = FeedbackReport.Create(FeedbackKind.Problem, "It stopped halfway through.", errorCode: shownCode, errorText: shownText);

        Assert.Equal(shownText, report.ErrorText);
        Assert.Equal(shownCode, report.ErrorCode);
        Assert.Equal(999, shownText.Length);
        Assert.Equal(39, shownCode.Length);
        // Showing it again changes nothing either.
        Assert.Equal(shownText, FeedbackReport.ErrorTextAsSent(shownText));
        Assert.Equal(shownCode, FeedbackReport.ErrorCodeAsSent(shownCode));
    }

    [Theory]
    [InlineData('"')]      // two bytes each in the body: \"
    [InlineData('\u001b')] // six: \u001b (the colour codes some programs write)
    public void A_report_fits_the_sites_size_limit_without_the_oldest_lines_of_its_log(char c)
    {
        var line = new string(c, 63);
        var log = string.Join("\n", Enumerable.Repeat(line, 1040)) + "\n2026-12-10 09:00:00.000 ERROR the newest line";
        // Every part as long as it may be, in characters that take the most room.
        var report = FeedbackReport.Create(FeedbackKind.Problem, new string('\u0001', 4000), productId: "9NBLGGH5R558",
            appName: new string('"', 200), contact: new string('"', 200), errorCode: new string('\u0001', 40), errorText: new string('\u0001', 1000), log: log);
        Assert.Equal(FeedbackReport.MaxLog, report.Log!.Length);

        var body = report.ToJson();

        // Well under the site's 256 KB, and compact: nothing between the fields.
        Assert.InRange(Encoding.UTF8.GetByteCount(body), 1, 200 * 1024);
        Assert.DoesNotContain('\n', body);
        var root = JsonDocument.Parse(body).RootElement;
        Assert.Equal(report.Message, root.GetProperty("message").GetString());
        Assert.Equal(report.ErrorText, root.GetProperty("errorText").GetString());
        var sent = root.GetProperty("log").GetString()!;
        Assert.EndsWith("\n2026-12-10 09:00:00.000 ERROR the newest line", sent);
        Assert.EndsWith(sent, report.Log);
        if (c == '"')
        {
            // A quote goes as \", not ": the whole log fits.
            Assert.Equal(report.Log, sent);
        }
        else
        {
            // Too big: the oldest lines are left out, from the start of a line.
            Assert.True(sent.Length < report.Log.Length);
            Assert.StartsWith(line + "\n", sent);
        }
    }

    [Fact]
    public async Task It_posts_to_the_DanStore_site_with_its_own_user_agent()
    {
        var site = new FakeSite { Answer = () => Json(HttpStatusCode.OK, """{"ok":true,"grouped":true}""") };
        var http = new HttpClient(site);
        // The Store connection's own name is replaced, not added to.
        http.DefaultRequestHeaders.UserAgent.ParseAdd("DanStore/9.9.9.9");
        var result = await new FeedbackClient(http).SendAsync(Problem(), CancellationToken.None);

        Assert.Equal(new FeedbackSendResult.Sent(Grouped: true), result);
        var (request, body) = Assert.Single(site.Posts);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal(AppInfo.Website + "/api/feedback", request.RequestUri!.ToString());
        Assert.Equal($"DanStore/{AppInfo.VersionText} (Windows)", request.Headers.UserAgent.ToString());
        Assert.Equal("application/json", request.Content!.Headers.ContentType!.MediaType);
        Assert.Equal("problem", JsonDocument.Parse(body).RootElement.GetProperty("kind").GetString());
    }

    // ── How each answer is read ─────────────────────────────────────────

    [Fact]
    public async Task It_waits_for_an_answer_longer_than_the_site_tries_to_file_one()
    {
        // The site's proxy gives a report one try of up to 55 s. Giving up before that ends would send it
        // again while the first may still be filed, and after a restart the site might not know the second.
        // Over the client the app sends reports with (the Store connection's, without its own limit):
        using var http = new StoreHttp(new FakeSite());
        var client = new FeedbackClient(http.UntimedClient);
        Assert.Equal(TimeSpan.FromSeconds(70), client.Timeout);
        Assert.Equal(TimeSpan.FromSeconds(70), client.Wait);
        Assert.True(client.Wait > TimeSpan.FromSeconds(55));
        // The Store's own client stops every request at 45 s, whatever token the caller passes.
        Assert.Equal(TimeSpan.FromSeconds(45), new FeedbackClient(http.Client).Wait);

        // And in practice, with the limits scaled down: a site slower than the Store client's own
        // limit, but within the report's, is waited for...
        using var slow = new StoreHttp(new FakeSite { Delay = TimeSpan.FromSeconds(1.5) }) { RequestTimeout = TimeSpan.FromSeconds(0.5) };
        Assert.IsType<FeedbackSendResult.Sent>(await new FeedbackClient(slow.UntimedClient) { Timeout = TimeSpan.FromSeconds(10) }.SendAsync(Problem(), CancellationToken.None));
        // ...while over the Store client a wait is cut short at that limit, long before the report's own.
        // The site here never answers: one that answers later can win the race against the limit's timer
        // on a busy machine (a Windows CI run once got Sent from the 1.5 s site above).
        using var silent = new StoreHttp(new FakeSite { Delay = TimeSpan.FromMinutes(5) }) { RequestTimeout = TimeSpan.FromSeconds(0.5) };
        var clock = System.Diagnostics.Stopwatch.StartNew();
        Assert.Equal(new FeedbackSendResult.Later("timeout"),
            await new FeedbackClient(silent.Client) { Timeout = TimeSpan.FromSeconds(30) }.SendAsync(Problem(), CancellationToken.None));
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(15), $"Cut short after {clock.Elapsed}, not at the Store client's 0.5 s limit");
    }

    [Fact]
    public async Task Offline_maps_to_later()
    {
        var site = new FakeSite { Answer = () => throw new HttpRequestException("No network (test)") };
        Assert.Equal(new FeedbackSendResult.Later("offline"), await new FeedbackClient(new HttpClient(site)).SendAsync(Problem(), CancellationToken.None));

        // An answer that never comes is the same.
        var slow = new FakeSite { Delay = TimeSpan.FromSeconds(5) };
        var client = new FeedbackClient(new HttpClient(slow)) { Timeout = TimeSpan.FromMilliseconds(100) };
        Assert.Equal(new FeedbackSendResult.Later("timeout"), await client.SendAsync(Problem(), CancellationToken.None));

        // Leaving (the person closed the window) is not "later": it stops.
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.SendAsync(Problem(), cancelled.Token));
    }

    /// <summary>The backend's one sentence for every 503 (not set up, GitHub refused, GitHub down).</summary>
    private const string CouldntSendJustNow = "We couldn't send your message just now. Please try again in a little while.";

    [Theory]
    [InlineData(503, """{"error":"not-set-up","message":"We couldn't send your message just now. Please try again in a little while."}""", "not-set-up")]
    [InlineData(503, """{"error":"github-refused","message":"We couldn't send your message just now. Please try again in a little while."}""", "github-refused")]
    [InlineData(503, """{"error":"github-down","message":"We couldn't send your message just now. Please try again in a little while."}""", "github-down")]
    [InlineData(500, "", "http-500")]
    [InlineData(502, "<html>Bad gateway</html>", "http-502")]
    public async Task Server_trouble_maps_to_later(int status, string body, string reason)
    {
        // Whatever the 503 says, the report is kept and tried again; the person is told so, not the site's words.
        if (status == 503) Assert.Contains(CouldntSendJustNow, body);
        var site = new FakeSite { Answer = () => Json((HttpStatusCode)status, body) };
        Assert.Equal(new FeedbackSendResult.Later(reason), await new FeedbackClient(new HttpClient(site)).SendAsync(Problem(), CancellationToken.None));
    }

    [Theory]
    [InlineData("Please tell us the name of the app.")]
    [InlineData("That email address is too long. Please use 200 characters or fewer.")]
    public async Task A_report_the_site_turns_down_gets_its_words(string words)
    {
        var site = new FakeSite { Answer = () => Json(HttpStatusCode.BadRequest, $$"""{"error":"invalid","message":"{{words}}"}""") };
        Assert.Equal(new FeedbackSendResult.Invalid(words),
            await new FeedbackClient(new HttpClient(site)).SendAsync(Problem(), CancellationToken.None));
    }

    /// <summary>What can be done about each answer, as a word: <c>sent</c>, <c>invalid</c> (fix it), <c>too-many</c> (wait),
    /// <c>later</c> (kept and tried again) or <c>rejected</c> (it never will go from here).</summary>
    private static string WhatToDo(FeedbackSendResult result) => result switch
    {
        FeedbackSendResult.Sent => "sent",
        FeedbackSendResult.Invalid => "invalid",
        FeedbackSendResult.TooMany => "too-many",
        FeedbackSendResult.Later => "later",
        FeedbackSendResult.Rejected => "rejected",
        _ => result.GetType().Name,
    };

    [Theory]
    [InlineData(200, "sent")]
    [InlineData(400, "invalid")]
    [InlineData(429, "too-many")]
    // About this report itself: it would be turned away however often it went.
    [InlineData(413, "rejected")]
    [InlineData(422, "rejected")]
    // The address is DanStore's own, so these mean the site is being updated or set up: in a while it will take it.
    [InlineData(401, "later")]
    [InlineData(403, "later")]
    [InlineData(404, "later")]
    [InlineData(405, "later")]
    [InlineData(410, "later")]
    // Might well work in a while.
    [InlineData(408, "later")]
    [InlineData(500, "later")]
    [InlineData(502, "later")]
    [InlineData(503, "later")]
    [InlineData(504, "later")]
    public async Task Each_answer_maps_to_what_can_be_done_about_it(int status, string expected)
    {
        var site = new FakeSite { Answer = () => Json((HttpStatusCode)status, status == 200 ? """{"ok":true}""" : "") };
        var result = await new FeedbackClient(new HttpClient(site)).SendAsync(Problem(), CancellationToken.None);
        Assert.Equal(expected, WhatToDo(result));
        if (result is FeedbackSendResult.Rejected rejected) Assert.Equal($"http-{status}", rejected.Reason);
        if (result is FeedbackSendResult.Later later) Assert.Equal($"http-{status}", later.Reason);
    }

    [Fact]
    public async Task _429_maps_to_too_many_with_retry_after()
    {
        var site = new FakeSite
        {
            Answer = () =>
            {
                var answer = Json(HttpStatusCode.TooManyRequests,
                    """{"error":"too-many","retryAfterSeconds":120,"message":"You've sent a lot of reports. Please try again in about 2 minutes."}""");
                answer.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(120));
                return answer;
            },
        };
        var result = await new FeedbackClient(new HttpClient(site)).SendAsync(Problem(), CancellationToken.None);
        Assert.Equal(new FeedbackSendResult.TooMany(TimeSpan.FromSeconds(120), "You've sent a lot of reports. Please try again in about 2 minutes."), result);

        // Only the header: still read.
        site.Answer = () =>
        {
            var answer = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
            answer.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(90));
            return answer;
        };
        var bare = Assert.IsType<FeedbackSendResult.TooMany>(await new FeedbackClient(new HttpClient(site)).SendAsync(Problem(), CancellationToken.None));
        Assert.Equal(TimeSpan.FromSeconds(90), bare.RetryAfter);
        Assert.False(string.IsNullOrWhiteSpace(bare.Message));

        // Too many isn't kept to send later: the person is told and can try again.
        var (_, _, outbox) = Outbox(site.Answer);
        Assert.IsType<FeedbackSendResult.TooMany>(await outbox.SubmitAsync(Problem()));
        Assert.Equal(0, outbox.Pending);
    }

    // ── The outbox ──────────────────────────────────────────────────────

    [Fact]
    public async Task Later_results_are_kept_and_sent_on_flush()
    {
        var (site, time, outbox) = Outbox(GithubDown);
        var report = Problem();
        Assert.Equal(new FeedbackSendResult.Later("github-down"), await outbox.SubmitAsync(report));
        Assert.Equal(1, outbox.Pending);
        Assert.True(File.Exists(Path.Combine(_dir, "feedback-outbox.json")));
        Assert.False(File.Exists(Path.Combine(_dir, "feedback-outbox.json.tmp")));

        // Kept on disk: DanStore closed and opened again, and the site is back.
        site.Answer = () => Json(HttpStatusCode.OK, """{"ok":true,"grouped":false}""");
        time.Now += TimeSpan.FromHours(1);
        var again = new FeedbackOutbox(Path.Combine(_dir, "feedback-outbox.json"), new FeedbackClient(new HttpClient(site)), time);
        Assert.Equal(1, again.Pending);
        Assert.Equal(1, await again.FlushAsync());
        Assert.Equal(0, again.Pending);
        Assert.Equal([report.ReportId, report.ReportId], site.PostedIds);
        // The message went as written.
        Assert.Equal(report.Message, JsonDocument.Parse(site.Posts[^1].Body).RootElement.GetProperty("message").GetString());

        // And it stays sent.
        Assert.Equal(0, new FeedbackOutbox(Path.Combine(_dir, "feedback-outbox.json"), new FeedbackClient(new HttpClient(site)), time).Pending);
        Assert.Equal(0, await again.FlushAsync());
        Assert.Equal(2, site.Posts.Count);
    }

    [Fact]
    public async Task Flush_waits_an_hour_between_tries()
    {
        var (site, time, outbox) = Outbox(GithubDown);
        await outbox.SubmitAsync(Problem());
        Assert.Single(site.Posts);

        // The site just said no: not again straight away, nor within the hour.
        Assert.Equal(0, await outbox.FlushAsync());
        time.Now += TimeSpan.FromMinutes(59);
        Assert.Equal(0, await outbox.FlushAsync());
        Assert.Single(site.Posts);

        time.Now += TimeSpan.FromMinutes(1);
        Assert.Equal(0, await outbox.FlushAsync());
        Assert.Equal(2, site.Posts.Count);
        Assert.Equal(1, outbox.Pending);

        // That try counts too.
        time.Now += TimeSpan.FromMinutes(30);
        Assert.Equal(0, await outbox.FlushAsync());
        Assert.Equal(2, site.Posts.Count);

        site.Answer = () => Json(HttpStatusCode.OK, """{"ok":true,"grouped":false}""");
        time.Now += TimeSpan.FromMinutes(30);
        Assert.Equal(1, await outbox.FlushAsync());
        Assert.Equal(3, site.Posts.Count);
        Assert.Equal(0, outbox.Pending);
    }

    [Fact]
    public async Task No_answer_at_all_is_tried_again_as_soon_as_the_internet_is_back()
    {
        // Not reaching the site isn't a try the site saw: the next flush (the internet is back) sends it.
        var (site, time, outbox) = Outbox(() => throw new HttpRequestException("No network (test)"));
        Assert.Equal(new FeedbackSendResult.Later("offline"), await outbox.SubmitAsync(Problem()));
        Assert.Equal(1, outbox.Pending);

        site.Answer = () => Json(HttpStatusCode.OK, """{"ok":true,"grouped":false}""");
        time.Now += TimeSpan.FromMinutes(2);
        Assert.Equal(1, await outbox.FlushAsync());
        Assert.Equal(0, outbox.Pending);
    }

    [Fact]
    public async Task Items_older_than_14_days_are_dropped()
    {
        var (site, time, outbox) = Outbox(GithubDown);
        await outbox.SubmitAsync(Problem());

        // Still tried up to the end of the 14 days.
        time.Now += TimeSpan.FromDays(14) - TimeSpan.FromMinutes(1);
        Assert.Equal(0, await outbox.FlushAsync());
        Assert.Equal(2, site.Posts.Count);
        Assert.Equal(1, outbox.Pending);

        // Then let go, even though the site is back: it's too old to help.
        site.Answer = () => Json(HttpStatusCode.OK, """{"ok":true,"grouped":false}""");
        time.Now += TimeSpan.FromHours(1);
        Assert.Equal(0, await outbox.FlushAsync());
        Assert.Equal(2, site.Posts.Count);
        Assert.Equal(0, outbox.Pending);
        Assert.Equal(0, new FeedbackOutbox(Path.Combine(_dir, "feedback-outbox.json"), new FeedbackClient(new HttpClient(site)), time).Pending);
    }

    [Fact]
    public async Task Same_report_id_is_resent_not_duplicated()
    {
        var (site, time, outbox) = Outbox(GithubDown);
        var report = Problem();
        await outbox.SubmitAsync(report);
        // Sent again (a second press of Send) while it waits: still one report waiting.
        await outbox.SubmitAsync(report);
        Assert.Equal(1, outbox.Pending);

        // Two flushes at once (start-up and the internet coming back) send it once.
        site.Answer = () => Json(HttpStatusCode.OK, """{"ok":true,"grouped":false}""");
        site.Delay = TimeSpan.FromMilliseconds(200);
        time.Now += TimeSpan.FromHours(1);
        var flushes = await Task.WhenAll(outbox.FlushAsync(), outbox.FlushAsync());
        Assert.Equal(1, flushes.Sum());
        Assert.Equal(0, outbox.Pending);

        // Every post carried the same id, so the site files it once.
        Assert.Equal(3, site.Posts.Count);
        Assert.All(site.PostedIds, id => Assert.Equal(report.ReportId, id));
    }

    [Fact]
    public async Task A_flush_asked_for_while_one_runs_goes_round_once_more_after_it()
    {
        var tries = 0;
        var (site, _, outbox) = Outbox(() => ++tries < 3
            ? throw new HttpRequestException("No network (test)")
            : Json(HttpStatusCode.OK, """{"ok":true,"grouped":false}"""));
        var report = Problem();
        Assert.Equal(new FeedbackSendResult.Later("offline"), await outbox.SubmitAsync(report));

        // Start-up's flush is still waiting for its answer when the internet comes back.
        var answer = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        site.Hold = answer.Task;
        var first = outbox.FlushAsync();
        await Until(() => site.Posts.Count == 2);
        // Not alongside it, and not dropped: it waits for that one to go round again.
        var second = outbox.FlushAsync();
        await Task.Delay(50);
        Assert.False(second.IsCompleted);
        Assert.Equal(2, site.Posts.Count);

        // Its try didn't get through; asked again meanwhile, it goes once more, and that one does.
        site.Hold = null;
        answer.SetResult();
        Assert.Equal(1, await first);
        Assert.Equal(0, await second);
        Assert.Equal(3, site.Posts.Count);
        Assert.All(site.PostedIds, id => Assert.Equal(report.ReportId, id));
        Assert.Equal(0, outbox.Pending);
    }

    [Fact]
    public async Task A_try_the_site_is_slow_to_answer_still_comes_round_again_on_the_next_hour()
    {
        var (site, time, outbox) = Outbox(GithubDown);
        await outbox.SubmitAsync(Problem());

        // 10:00, the hourly try: the site takes two minutes to say no.
        var slow = new TaskCompletionSource();
        site.Hold = slow.Task;
        time.Advance(TimeSpan.FromHours(1));
        await Until(() => site.Posts.Count == 2);
        time.Now += TimeSpan.FromMinutes(2);
        slow.SetResult();
        Assert.Equal(0, await outbox.FlushAsync());
        site.Hold = null;
        Assert.Equal(1, outbox.Pending);

        // 11:00: an hour after that try began, so it goes now, not at noon.
        time.Advance(TimeSpan.FromMinutes(58));
        await Until(() => site.Posts.Count == 3);
    }

    [Fact]
    public async Task An_hourly_try_that_goes_off_a_moment_before_the_hour_still_sends_it()
    {
        var (site, time, outbox) = Outbox(GithubDown);
        await outbox.SubmitAsync(Problem());

        // 10:00, the hourly try: the wall clock reads 20 ms past the hour when it looks.
        time.Now += TimeSpan.FromMilliseconds(20);
        time.Advance(TimeSpan.FromHours(1));
        await Until(() => site.Posts.Count == 2);
        Assert.Equal(0, await outbox.FlushAsync());
        Assert.Equal(1, outbox.Pending);

        // 11:00 by the timer's own count, which the wall clock reads as 10:59:59.950: it still goes, not at noon.
        time.Advance(TimeSpan.FromHours(1) - TimeSpan.FromMilliseconds(70), timersAhead: TimeSpan.FromMilliseconds(50));
        Assert.Equal(new DateTimeOffset(2026, 12, 10, 10, 59, 59, 950, TimeSpan.Zero), time.Now);
        await Until(() => site.Posts.Count == 3);
    }

    [Fact]
    public async Task While_reports_wait_they_are_tried_every_hour_and_the_clock_stops_when_none_are_left()
    {
        // The site files a report sent again within a day once: tries an hour apart keep well inside that.
        var (site, time, outbox) = Outbox(GithubDown);
        Assert.Equal(0, time.Timers);
        await outbox.SubmitAsync(Problem());
        Assert.Equal(1, outbox.Pending);
        Assert.Equal(1, time.Timers);

        // No reconnect, no restart: not within the hour, then on the hour.
        time.Advance(TimeSpan.FromMinutes(59));
        Assert.Single(site.Posts);
        time.Advance(TimeSpan.FromMinutes(1));
        await Until(() => site.Posts.Count == 2);
        // (A flush now waits for the clock's; nothing else is due.)
        Assert.Equal(0, await outbox.FlushAsync());

        // Still down: kept, and tried the next hour.
        Assert.Equal(2, site.Posts.Count);
        Assert.Equal(1, outbox.Pending);
        Assert.Equal(1, time.Timers);
        site.Answer = () => Json(HttpStatusCode.OK, """{"ok":true,"grouped":false}""");
        time.Advance(TimeSpan.FromHours(1));
        await Until(() => site.Posts.Count == 3);
        Assert.Equal(0, await outbox.FlushAsync());

        // Sent: nothing waits, so the clock stops.
        Assert.Equal(0, outbox.Pending);
        Assert.Equal(0, time.Timers);
        time.Advance(TimeSpan.FromHours(5));
        Assert.Equal(3, site.Posts.Count);
    }

    private static HttpResponseMessage TooManyFor(TimeSpan wait)
    {
        var answer = Json(HttpStatusCode.TooManyRequests,
            $$"""{"error":"too-many","retryAfterSeconds":{{(int)wait.TotalSeconds}},"message":"You've sent a lot of reports. Please try again later."}""");
        answer.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(wait);
        return answer;
    }

    /// <summary>
    /// A saved report tried again at 10:00, which the site takes two minutes to answer with
    /// "too many, wait <paramref name="wait"/>". Returns when that answer came (10:02).
    /// </summary>
    private static async Task<DateTimeOffset> TooManyAfterASlowAnswer(FakeSite site, ManualTime time, FeedbackOutbox outbox, TimeSpan wait)
    {
        await outbox.SubmitAsync(Problem());
        var slow = new TaskCompletionSource();
        site.Hold = slow.Task;
        site.Answer = () => TooManyFor(wait);
        time.Advance(TimeSpan.FromHours(1));
        await Until(() => site.Posts.Count == 2);
        time.Now += TimeSpan.FromMinutes(2);
        var answered = time.Now;
        slow.SetResult();
        Assert.Equal(0, await outbox.FlushAsync());
        site.Hold = null;
        site.Answer = () => Json(HttpStatusCode.OK, """{"ok":true,"grouped":false}""");
        Assert.Equal(1, outbox.Pending);
        return answered;
    }

    [Fact]
    public async Task A_too_many_wait_counts_from_the_sites_answer_and_is_never_cut_short()
    {
        var (site, time, outbox) = Outbox(GithubDown);
        var answered = await TooManyAfterASlowAnswer(site, time, outbox, TimeSpan.FromHours(2));

        // Two hours after that try began, the site's two hours (from its answer) aren't up yet.
        time.Now = answered - TimeSpan.FromMinutes(2) + TimeSpan.FromHours(2);
        Assert.Equal(0, await outbox.FlushAsync());
        Assert.Equal(2, site.Posts.Count);

        // Nor 20 seconds before they are, though a report is otherwise due that close to its time.
        time.Now = answered + TimeSpan.FromHours(2) - TimeSpan.FromSeconds(20);
        Assert.True(TimeSpan.FromSeconds(20) < FeedbackOutbox.DueLeeway);
        Assert.Equal(0, await outbox.FlushAsync());
        Assert.Equal(2, site.Posts.Count);

        // Once they are, it goes.
        time.Now = answered + TimeSpan.FromHours(2);
        Assert.Equal(1, await outbox.FlushAsync());
        Assert.Equal(3, site.Posts.Count);
        Assert.Equal(0, outbox.Pending);
    }

    [Fact]
    public async Task A_short_too_many_wait_still_goes_on_the_next_hour()
    {
        // Two minutes' wait, long over by 11:00: the hourly try then sends it, as it would any answered report.
        var (site, time, outbox) = Outbox(GithubDown);
        await TooManyAfterASlowAnswer(site, time, outbox, TimeSpan.FromMinutes(2));
        time.Advance(TimeSpan.FromMinutes(58));
        await Until(() => site.Posts.Count == 3);
        await Until(() => outbox.Pending == 0);
    }

    [Fact]
    public async Task A_report_the_site_turns_down_later_is_let_go()
    {
        var (site, time, outbox) = Outbox(GithubDown);
        await outbox.SubmitAsync(Problem());
        site.Answer = () => Json(HttpStatusCode.BadRequest, """{"error":"invalid","message":"Please write at least 10 characters."}""");
        time.Now += TimeSpan.FromHours(1);
        Assert.Equal(0, await outbox.FlushAsync());
        Assert.Equal(0, outbox.Pending);
    }

    [Fact]
    public async Task A_report_the_site_will_never_take_from_here_is_let_go()
    {
        var (site, time, outbox) = Outbox(GithubDown);
        var dropped = 0;
        outbox.Dropped += () => dropped++;
        await outbox.SubmitAsync(Problem());
        site.Answer = () => Json(HttpStatusCode.UnprocessableEntity, "");
        time.Now += TimeSpan.FromHours(1);
        Assert.Equal(0, await outbox.FlushAsync());
        Assert.Equal(0, outbox.Pending);
        Assert.Equal(1, dropped);

        // Sent from the form: not kept, the form says so.
        site.Answer = () => Json(HttpStatusCode.RequestEntityTooLarge, "");
        Assert.Equal(new FeedbackSendResult.Rejected("http-413"), await outbox.SubmitAsync(Problem()));
        Assert.Equal(0, outbox.Pending);
    }

    [Fact]
    public async Task A_report_the_site_cant_find_while_it_is_being_updated_is_kept_and_sent_when_it_can()
    {
        // The site still on its last version answers 404 at /api/feedback: kept on this PC, not let go.
        var (site, time, outbox) = Outbox(() => Json(HttpStatusCode.NotFound, ""));
        var dropped = 0;
        outbox.Dropped += () => dropped++;
        var report = Problem();
        Assert.Equal(new FeedbackSendResult.Later("http-404"), await outbox.SubmitAsync(report));
        Assert.Equal(1, outbox.Pending);
        Assert.Contains(report.ReportId, File.ReadAllText(Path.Combine(_dir, "feedback-outbox.json")));

        // An hour on, still 404: still kept, and nothing said about letting it go.
        time.Advance(TimeSpan.FromHours(1));
        await Until(() => site.Posts.Count == 2);
        Assert.Equal(0, await outbox.FlushAsync());
        Assert.Equal(1, outbox.Pending);
        Assert.Equal(0, dropped);

        // Updated by the next hour: it goes then, with the same report id.
        site.Answer = () => Json(HttpStatusCode.OK, """{"ok":true,"grouped":false}""");
        time.Advance(TimeSpan.FromHours(1));
        await Until(() => site.Posts.Count == 3);
        await Until(() => outbox.Pending == 0);
        Assert.All(site.PostedIds, id => Assert.Equal(report.ReportId, id));
        Assert.Equal(0, dropped);
    }

    [Fact]
    public async Task Letting_go_of_saved_reports_is_told_once_a_flush_however_many_went()
    {
        var (site, time, outbox) = Outbox(GithubDown);
        var dropped = 0;
        outbox.Dropped += () => dropped++;
        await outbox.SubmitAsync(Problem("The first report, which waits a fortnight."));
        await outbox.SubmitAsync(Problem("The second report, which waits a fortnight."));
        Assert.Equal(2, outbox.Pending);

        // Tries that only keep them waiting let nothing go.
        time.Now += TimeSpan.FromHours(1);
        Assert.Equal(0, await outbox.FlushAsync());
        Assert.Equal(0, dropped);

        // 14 days on, both are too old: one word of it, not two.
        time.Now += TimeSpan.FromDays(14);
        Assert.Equal(0, await outbox.FlushAsync());
        Assert.Equal(0, outbox.Pending);
        Assert.Equal(1, dropped);
        Assert.Equal(0, await outbox.FlushAsync());
        Assert.Equal(1, dropped);

        // One turned down and one the site will never take, in the same flush: once again.
        site.Answer = GithubDown;
        await outbox.SubmitAsync(Problem("A third report, which the site will turn down."));
        await outbox.SubmitAsync(Problem("A fourth report, which the site will never take."));
        var answers = new Queue<HttpResponseMessage>([
            Json(HttpStatusCode.BadRequest, """{"error":"invalid","message":"Please tell us the name of the app."}"""),
            Json(HttpStatusCode.UnprocessableEntity, ""),
        ]);
        site.Answer = answers.Dequeue;
        time.Now += TimeSpan.FromHours(1);
        Assert.Equal(0, await outbox.FlushAsync());
        Assert.Equal(0, outbox.Pending);
        Assert.Equal(2, dropped);
    }

    [Fact]
    public async Task A_report_that_can_be_neither_sent_nor_saved_is_not_said_to_be_saved()
    {
        // Something stands where the outbox is written (a folder in place of its .tmp file).
        Directory.CreateDirectory(Path.Combine(_dir, "feedback-outbox.json.tmp"));
        var (_, time, outbox) = Outbox(GithubDown);

        Assert.Equal(new FeedbackSendResult.NotSaved("github-down"), await outbox.SubmitAsync(Problem()));
        Assert.Equal(0, outbox.Pending);
        Assert.Equal(0, time.Timers);
        Assert.False(File.Exists(Path.Combine(_dir, "feedback-outbox.json")));

        // Sent, it needs no saving.
        var (site, _, sending) = Outbox();
        Assert.Equal(new FeedbackSendResult.Sent(false), await sending.SubmitAsync(Problem()));
        Assert.Single(site.Posts);
    }

    [Fact]
    public void Saving_says_whether_it_worked()
    {
        var path = Path.Combine(_dir, "settings.json");
        Assert.True(JsonFile.TrySave(path, new FeedbackOutboxFile(), CoreJson.Default.FeedbackOutboxFile));
        Assert.True(File.Exists(path));
        Directory.CreateDirectory(path + "x.tmp");
        Assert.False(JsonFile.TrySave(path + "x", new FeedbackOutboxFile(), CoreJson.Default.FeedbackOutboxFile));
    }

    [Fact]
    public async Task A_broken_outbox_file_is_moved_aside_not_written_over()
    {
        var file = Path.Combine(_dir, "feedback-outbox.json");
        File.WriteAllText(file, "{ not json");
        var (site, time, outbox) = Outbox(GithubDown);
        Assert.Equal(0, outbox.Pending);
        Assert.Equal(0, await outbox.FlushAsync());

        // Kept as it was, beside it, with the time it was found.
        var aside = Path.Combine(_dir, "feedback-outbox.json.bad-20261210-090000");
        Assert.Equal(aside, Assert.Single(Directory.GetFiles(_dir, "feedback-outbox.json.bad*")));
        Assert.Equal("{ not json", File.ReadAllText(aside));

        // New reports still wait and go.
        var report = Problem();
        Assert.Equal(new FeedbackSendResult.Later("github-down"), await outbox.SubmitAsync(report));
        Assert.Equal(1, outbox.Pending);
        Assert.Equal("{ not json", File.ReadAllText(aside));
        site.Answer = () => Json(HttpStatusCode.OK, """{"ok":true,"grouped":false}""");
        time.Now += TimeSpan.FromHours(1);
        Assert.Equal(1, await outbox.FlushAsync());
        Assert.Equal([report.ReportId, report.ReportId], site.PostedIds);
    }

    [Fact]
    public void At_most_three_broken_outbox_files_are_kept()
    {
        var file = Path.Combine(_dir, "feedback-outbox.json");
        var (site, time, _) = Outbox();
        for (var i = 0; i < 5; i++)
        {
            File.WriteAllText(file, $"broken {i}");
            time.Now += TimeSpan.FromMinutes(1);
            Assert.Equal(0, new FeedbackOutbox(file, new FeedbackClient(new HttpClient(site)), time).Pending);
        }

        // The newest three.
        Assert.Equal(["broken 2", "broken 3", "broken 4"],
            Directory.GetFiles(_dir, "feedback-outbox.json.bad*").Order(StringComparer.Ordinal).Select(File.ReadAllText));
    }

    [Fact]
    public async Task An_outbox_file_that_cant_be_read_just_now_is_never_written_over()
    {
        if (!OperatingSystem.IsWindows()) return; // Only Windows keeps others out of an open file.
        var file = Path.Combine(_dir, "feedback-outbox.json");
        // A report an earlier run kept.
        var (site, time, earlierRun) = Outbox(GithubDown);
        var kept = Problem("The Library page shows an app twice.");
        Assert.Equal(new FeedbackSendResult.Later("github-down"), await earlierRun.SubmitAsync(kept));
        earlierRun.Dispose();
        var onDisk = File.ReadAllText(file);

        // This run starts while another program (a backup, say) has the file open.
        var outbox = new FeedbackOutbox(file, new FeedbackClient(new HttpClient(site)), time);
        using (new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            // Can't be read, nor moved aside: so nothing is saved over it.
            Assert.Equal(new FeedbackSendResult.NotSaved("github-down"), await outbox.SubmitAsync(Problem()));
            Assert.Equal(0, outbox.Pending);
        }
        Assert.Equal(onDisk, File.ReadAllText(file));
        Assert.Empty(Directory.GetFiles(_dir, "feedback-outbox.json.bad*"));

        // Free again by the next save: it's read after all, not moved aside, and its report is kept with the new one.
        var report = Problem();
        Assert.Equal(new FeedbackSendResult.Later("github-down"), await outbox.SubmitAsync(report));
        Assert.Equal(2, outbox.Pending);
        Assert.Empty(Directory.GetFiles(_dir, "feedback-outbox.json.bad*"));

        // And both go.
        site.Answer = () => Json(HttpStatusCode.OK, """{"ok":true,"grouped":false}""");
        time.Now += TimeSpan.FromHours(1);
        Assert.Equal(2, await outbox.FlushAsync());
        Assert.Equal(0, outbox.Pending);
        Assert.Equal(2, site.PostedIds.Count(id => id == kept.ReportId));
        Assert.Equal(2, site.PostedIds.Count(id => id == report.ReportId));
    }

    [Fact]
    public void A_broken_outbox_file_is_named_the_same_in_any_language()
    {
        var file = Path.Combine(_dir, "feedback-outbox.json");
        File.WriteAllText(file, "{ not json");
        // Thai, with its own calendar, where 2026 is 2569.
        var thai = (CultureInfo)new CultureInfo("th-TH").Clone();
        thai.DateTimeFormat.Calendar = new ThaiBuddhistCalendar();
        var before = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = thai;
        try
        {
            var (_, _, outbox) = Outbox();
            Assert.Equal(0, outbox.Pending);
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
        Assert.Equal(Path.Combine(_dir, "feedback-outbox.json.bad-20261210-090000"), Assert.Single(Directory.GetFiles(_dir, "feedback-outbox.json.bad*")));
    }

    /// <summary>The tests that read the log, which one file serves for every test: one at a time, with the others that do.</summary>
    [Collection(DownloadsQueueTests.LogCollection)]
    public sealed class WithTheLog : IDisposable
    {
        private readonly string _dir = Directory.CreateTempSubdirectory("danstore-feedback-log-").FullName;

        public void Dispose()
        {
            try { Directory.Delete(_dir, recursive: true); }
            catch (IOException) { }
        }

        private static int Lines(string log, string words)
        {
            using var stream = new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd().Split('\n').Count(line => line.Contains("ERROR", StringComparison.Ordinal) && line.Contains(words, StringComparison.Ordinal));
        }

        [Fact]
        public async Task A_save_that_fails_during_a_flush_is_tried_again_and_logged_once()
        {
            var log = Path.Combine(_dir, "danstore.log");
            Log.Initialize(log);
            var file = Path.Combine(_dir, "feedback-outbox.json");
            var site = new FakeSite { Answer = GithubDown };
            var time = new ManualTime();
            var outbox = new FeedbackOutbox(file, new FeedbackClient(new HttpClient(site)), time);
            var first = Problem("One.");
            var second = Problem("Two.");
            await outbox.SubmitAsync(first);
            await outbox.SubmitAsync(second);
            Assert.Equal(2, outbox.Pending);

            // Both go, but the file can't be saved just then (a folder stands where its new copy is written).
            site.Answer = () => Json(HttpStatusCode.OK, """{"ok":true,"grouped":false}""");
            Directory.CreateDirectory(file + ".tmp");
            time.Now += TimeSpan.FromHours(1);
            Assert.Equal(2, await outbox.FlushAsync());
            Assert.Equal(0, outbox.Pending);
            // Said once, though both saves failed.
            Assert.Equal(1, Lines(log, "update the saved reports"));
            Assert.Contains(first.ReportId, File.ReadAllText(file));

            // Saving works again: the hourly try saves it, though nothing is left to send, and says nothing more.
            Directory.Delete(file + ".tmp");
            Assert.Equal(1, time.Timers);
            time.Advance(FeedbackOutbox.RetryEvery);
            await Until(() => !File.ReadAllText(file).Contains(first.ReportId, StringComparison.Ordinal));
            Assert.Equal(1, Lines(log, "update the saved reports"));
            await Until(() => time.Timers == 0);

            // DanStore restarted: nothing goes twice.
            var restarted = new FeedbackOutbox(file, new FeedbackClient(new HttpClient(site)), time);
            Assert.Equal(0, restarted.Pending);
            Assert.Equal(0, await restarted.FlushAsync());
            Assert.Equal(2, site.PostedIds.Count(id => id == first.ReportId));
        }
    }

    // ── The log that goes with a report ─────────────────────────────────

    [Fact]
    public void The_log_hides_the_users_profile_folder_and_name()
    {
        const string profile = @"C:\Users\Coxward";
        var log = string.Join("\n",
            @"INFO Saved C:\Users\Coxward\AppData\Local\DanStore\jobs.json",
            @"INFO Downloading to c:\users\COXWARD\Downloads\app.msix",
            @"INFO Also C:/Users/Coxward/Desktop/list.json",
            @"WARN Couldn't read \\server\share\Coxward\file.txt",
            @"WARN Couldn't read D:\Coxward\Apps",
            @"INFO Coxwardly is a word, and so is C:\Users\Coxward2\x (another person's folder)",
            @"INFO Saved to C:\Users\Coxward.");

        var scrubbed = FeedbackLog.Scrub(log, profile, "Coxward");

        Assert.Equal(string.Join("\n",
            @"INFO Saved %USERPROFILE%\AppData\Local\DanStore\jobs.json",
            @"INFO Downloading to %USERPROFILE%\Downloads\app.msix",
            @"INFO Also %USERPROFILE%/Desktop/list.json",
            @"WARN Couldn't read \\server\share\%USERNAME%\file.txt",
            @"WARN Couldn't read D:\%USERNAME%\Apps",
            @"INFO Coxwardly is a word, and so is C:\Users\Coxward2\x (another person's folder)",
            @"INFO Saved to %USERPROFILE%."), scrubbed);
    }

    [Fact]
    public void The_log_to_send_is_the_end_of_danstore_log_from_a_whole_line_without_this_pcs_profile()
    {
        var path = Path.Combine(_dir, "danstore.log");
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var lines = Enumerable.Range(0, 3000).Select(i => $"2026-12-10 09:00:00.000 INFO Line {i} wrote {profile}{Path.DirectorySeparatorChar}AppData");
        File.WriteAllText(path, string.Join(Environment.NewLine, lines) + Environment.NewLine);

        var log = FeedbackLog.ForSending(path);

        Assert.NotNull(log);
        Assert.InRange(log.Length, 1, 65_536);
        Assert.StartsWith("2026-12-10 09:00:00.000 INFO Line ", log);
        Assert.Contains("Line 2999 wrote %USERPROFILE%", log);
        Assert.DoesNotContain("Line 0 ", log);
        Assert.DoesNotContain(profile, log, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("\r", log);

        // The error that goes with a report is told the same way.
        Assert.Equal(@"The app file isn't there anymore: %USERPROFILE%\Downloads\app.msix",
            FeedbackLog.HideUser($@"The app file isn't there anymore: {profile}\Downloads\app.msix"));
        Assert.Null(FeedbackLog.HideUser(null));

        // Still being written to by DanStore: read all the same. No log at all: nothing.
        using (new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite))
            Assert.Equal(log, FeedbackLog.ForSending(path));
        Assert.Equal("", FeedbackLog.ForSending(Path.Combine(_dir, "missing.log")));
    }

    [Fact]
    public void A_short_profile_that_grows_when_hidden_still_leaves_the_log_starting_on_a_whole_line()
    {
        // A short profile (C:\Users\Dan, 12 characters) grows to %USERPROFILE% (13), and Dan in
        // other folders grows to %USERNAME%: a log that fit before hiding them no longer does.
        const string profile = @"C:\Users\Dan";
        var lines = new List<string>();
        var length = 0;
        for (var i = 0; ; i++)
        {
            var line = $@"2026-12-10 09:00:00.000 INFO Line {i} wrote {profile}\Downloads\app.msix and D:\Dan\Apps\list.json";
            if (length + line.Length + 1 > FeedbackReport.MaxLog) break;
            lines.Add(line);
            length += line.Length + 1;
        }
        var log = string.Join("\n", lines) + "\n";
        Assert.True(log.Length <= FeedbackReport.MaxLog);

        var scrubbed = FeedbackLog.Scrub(log, profile, "Dan");

        Assert.InRange(scrubbed.Length, 1, FeedbackReport.MaxLog);
        Assert.StartsWith("2026-12-10 09:00:00.000 INFO Line ", scrubbed);
        Assert.EndsWith($@"INFO Line {lines.Count - 1} wrote %USERPROFILE%\Downloads\app.msix and D:\%USERNAME%\Apps\list.json" + "\n", scrubbed);
        Assert.DoesNotContain("Dan", scrubbed);
        Assert.DoesNotContain("Line 0 ", scrubbed);
    }

    [Fact]
    public void A_log_cut_that_lands_on_a_line_start_keeps_that_line()
    {
        // Exactly MaxLog characters of whole lines after the first: the cut starts on a line, so it stays.
        var first = "2026-12-10 09:00:00.000 INFO First\n";
        var line = new string('x', 99) + "\n";
        var rest = string.Concat(Enumerable.Repeat(line, FeedbackReport.MaxLog / line.Length));
        rest = new string('y', FeedbackReport.MaxLog - rest.Length - 1) + "\n" + rest;

        var scrubbed = FeedbackLog.Scrub(first + rest, null, null);

        Assert.Equal(rest, scrubbed);
    }

    [Fact]
    public void A_log_that_is_there_but_cant_be_read_is_told_apart_from_no_log()
    {
        // None at all, nor its folder: nothing to send, which is fine.
        Assert.Equal("", FeedbackLog.ForSending(Path.Combine(_dir, "missing.log")));
        Assert.Equal("", FeedbackLog.ForSending(Path.Combine(_dir, "no-folder", "danstore.log")));

        // Something there that can't be read (here a folder by its name): no log, and the form says why.
        var folder = Path.Combine(_dir, "danstore.log");
        Directory.CreateDirectory(folder);
        Assert.Null(FeedbackLog.ForSending(folder));
        Assert.Equal("DanStore's log couldn't be read just now.", FeedbackLog.CouldNotRead);

        // Held by another program that lets no one read it (only Windows keeps others out).
        if (!OperatingSystem.IsWindows()) return;
        var held = Path.Combine(_dir, "held.log");
        File.WriteAllText(held, "2026-12-10 09:00:00.000 INFO Started\n");
        using (new FileStream(held, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Assert.Null(FeedbackLog.ForSending(held));
        Assert.Equal("2026-12-10 09:00:00.000 INFO Started\n", FeedbackLog.ForSending(held));
    }
}
