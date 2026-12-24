using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Text;
using System.Xml;
using DanStore.Core.Store;

namespace DanStore.Tests;

/// <summary>
/// Windows Update's FE3 service on a bad day, played by a fake server: HTTP
/// 400s, faults, hung and dropped connections. Nothing here touches the network.
/// Its timeouts are a few hundred milliseconds, so it runs on its own (see <see cref="TimingCollection"/>).
/// </summary>
[Collection(TimingCollection.Name)]
public sealed class Fe3ReliabilityTests : IDisposable
{
    private const string AppFullName = "Contoso.App_1.0.0.0_x64__8wekyb3d8bbwe";
    private const string Plain400 = "Microsoft's update service didn't answer properly. DanStore tried again; please try once more in a minute.";

    private readonly ConcurrentQueue<string> _log = new();
    private readonly List<IDisposable> _disposables = [];
    private readonly string _dir = Directory.CreateTempSubdirectory("danstore-fe3-").FullName;

    private string SessionFile => Path.Combine(_dir, "fe3-session.json");

    public void Dispose()
    {
        foreach (var d in _disposables) d.Dispose();
        try { Directory.Delete(_dir, recursive: true); }
        catch (IOException) { }
    }

    // ---- The fake service ----

    private delegate Task<HttpResponseMessage> Responder(int n, string body, CancellationToken ct);

    /// <summary>
    /// Tells the three calls apart by their SOAP action. GetCookie hands out
    /// "cookie-1", "cookie-2"… and each SyncUpdates answer the next cookie,
    /// "sync-1", "sync-2"…, so a test can see which session each request
    /// used. Calls answer as told, or with a good reply.
    /// </summary>
    private sealed class FakeFe3 : HttpMessageHandler
    {
        private readonly ConcurrentDictionary<string, int> _counts = new();
        private readonly ConcurrentQueue<(string Call, string Body, Version Version)> _requests = new();

        public Responder? Cookie { get; init; }
        public Responder? Sync { get; init; }
        public Responder? FileUrl { get; init; }

        public int Count(string call) => _requests.Count(r => r.Call == call);

        /// <summary>The HTTP version each request of this call asked for, in order.</summary>
        public IReadOnlyList<Version> Versions(string call) => _requests.Where(r => r.Call == call).Select(r => r.Version).ToList();

        public IReadOnlyList<string> Bodies(string call) => _requests.Where(r => r.Call == call).Select(r => r.Body).ToList();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = await request.Content!.ReadAsStringAsync(ct);
            var call = body.Contains("ClientWebService/GetCookie<", StringComparison.Ordinal) ? Fe3Client.GetCookieCall
                : body.Contains("ClientWebService/SyncUpdates<", StringComparison.Ordinal) ? Fe3Client.SyncUpdatesCall
                : body.Contains("ClientWebService/GetExtendedUpdateInfo2<", StringComparison.Ordinal) ? Fe3Client.FileUrlCall
                : throw new InvalidOperationException("Not an FE3 request.");
            _requests.Enqueue((call, body, request.Version));
            var n = _counts.AddOrUpdate(call, 1, (_, c) => c + 1);
            var responder = call switch
            {
                Fe3Client.GetCookieCall => Cookie ?? ((i, _, _) => Task.FromResult(Reply(HttpStatusCode.OK, CookieReply($"cookie-{i}")))),
                Fe3Client.SyncUpdatesCall => Sync ?? ((i, _, _) => Task.FromResult(Reply(HttpStatusCode.OK, SyncReply(newCookie: $"sync-{i}")))),
                _ => FileUrl ?? Ok(FileUrlReply),
            };
            return await responder(n, body, ct);
        }
    }

    private static HttpResponseMessage Reply(HttpStatusCode status, string body)
    {
        var response = new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/soap+xml") };
        response.Headers.TryAddWithoutValidation("MS-CorrelationId", "5f6b20d3-1beb-4295-a569-8d6b6f59e71a");
        response.Headers.TryAddWithoutValidation("MS-RequestId", "5b0198ab-4198-45de-9e4d-fc40b8545200");
        response.Headers.TryAddWithoutValidation("MS-CV", "KCQQ9/wVyUuEUIQk.0");
        return response;
    }

    private static Responder Ok(string xml) => (_, _, _) => Task.FromResult(Reply(HttpStatusCode.OK, xml));

    private static Responder FirstThen(Func<HttpResponseMessage> first, string thenXml) =>
        (n, _, _) => Task.FromResult(n == 1 ? first() : Reply(HttpStatusCode.OK, thenXml));

    private static Responder Always(HttpStatusCode status, string body = "") => (_, _, _) => Task.FromResult(Reply(status, body));

    private static async Task<HttpResponseMessage> Hang(CancellationToken ct)
    {
        await Task.Delay(Timeout.Infinite, ct);
        throw new UnreachableException();
    }

    /// <summary>A GetCookie answer. Its Expiration is what the real service sends: always the same day in 2018.</summary>
    private static string CookieReply(string cookie) =>
        "<s:Envelope xmlns:s=\"http://www.w3.org/2003/05/soap-envelope\"><s:Body>" +
        "<GetCookieResponse xmlns=\"http://www.microsoft.com/SoftwareDistribution/Server/ClientWebService\"><GetCookieResult>" +
        $"<Expiration>2018-03-02T00:16:15.217Z</Expiration><EncryptedData>{cookie}</EncryptedData>" +
        "</GetCookieResult></GetCookieResponse></s:Body></s:Envelope>";

    /// <summary>A SyncUpdates answer with one file, already decoded the way the parser reads it, and the session's next cookie.</summary>
    private static string SyncReply(bool framework = false, string? newCookie = "sync-next") =>
        "<s:Envelope xmlns:s=\"http://www.w3.org/2003/05/soap-envelope\"><s:Body>" +
        "<SyncUpdatesResponse xmlns=\"http://www.microsoft.com/SoftwareDistribution/Server/ClientWebService\"><SyncUpdatesResult>" +
        "<NewUpdates><UpdateInfo><ID>1</ID><Xml>" +
        "<UpdateIdentity UpdateID=\"6a2c1a6e-0b3e-4c7c-9d4b-6d0f3f6f8a11\" RevisionNumber=\"1\" />" +
        "<Fragments><SecuredFragment /></Fragments>" +
        "</Xml></UpdateInfo></NewUpdates>" +
        "<ExtendedUpdateInfo><Updates><Update><ID>1</ID><Xml>" +
        $"<ExtendedProperties IsAppxFramework=\"{(framework ? "true" : "false")}\" PackageIdentityName=\"Contoso.App\" />" +
        $"<Files><File FileName=\"Contoso.App.msix\" InstallerSpecificIdentifier=\"{AppFullName}\" Size=\"100\" Digest=\"AAAA\" DigestAlgorithm=\"SHA256\" /></Files>" +
        "</Xml></Update></Updates></ExtendedUpdateInfo>" +
        (newCookie is null ? "" : $"<NewCookie><Expiration>2018-03-02T00:16:15.217Z</Expiration><EncryptedData>{newCookie}</EncryptedData></NewCookie>") +
        "</SyncUpdatesResult></SyncUpdatesResponse></s:Body></s:Envelope>";

    private const string FileUrl = "http://tlu.dl.delivery.mp.microsoft.com/filestreamingservice/files/6a2c1a6e-0b3e-4c7c-9d4b-6d0f3f6f8a11?P1=1765300000&P2=404&P3=2&P4=signature";

    private static readonly string FileUrlReply =
        "<s:Envelope xmlns:s=\"http://www.w3.org/2003/05/soap-envelope\"><s:Body>" +
        "<GetExtendedUpdateInfo2Response xmlns=\"http://www.microsoft.com/SoftwareDistribution/Server/ClientWebService\"><GetExtendedUpdateInfo2Result>" +
        $"<FileLocations><FileLocation><FileDigest>AAAA</FileDigest><Url>{FileUrl.Replace("&", "&amp;", StringComparison.Ordinal)}</Url></FileLocation></FileLocations>" +
        "</GetExtendedUpdateInfo2Result></GetExtendedUpdateInfo2Response></s:Body></s:Envelope>";

    /// <summary>What the real service sends for a bad cookie (HTTP 500), headers trimmed.</summary>
    private const string InvalidCookieFault =
        "<s:Envelope xmlns:s=\"http://www.w3.org/2003/05/soap-envelope\" xmlns:a=\"http://www.w3.org/2005/08/addressing\">" +
        "<s:Header><a:Action s:mustUnderstand=\"1\">SyncUpdates</a:Action></s:Header>" +
        "<s:Body><s:Fault><s:Code><s:Value>s:Client</s:Value></s:Code>" +
        "<s:Reason><s:Text xml:lang=\"en-US\">Fault occurred InvalidCookie</s:Text></s:Reason>" +
        "<s:Role>https://fe3.delivery.mp.microsoft.com/ClientWebService/client.asmx</s:Role>" +
        "<s:Detail><ErrorCode>InvalidCookie</ErrorCode><ID>73aac0b8-d285-459e-bca0-57d9e1e92715</ID></s:Detail>" +
        "</s:Fault></s:Body></s:Envelope>";

    private static readonly Fe3File AppFile = new()
    {
        UpdateId = "6a2c1a6e-0b3e-4c7c-9d4b-6d0f3f6f8a11",
        RevisionNumber = "1",
        PackageFullName = AppFullName,
        Extension = "msix",
        Digest = "AAAA",
    };

    /// <summary>A client on the fake server with quick pauses, logging into <see cref="_log"/>.</summary>
    /// <param name="hedgeAfter">When a request with no answer gets a copy over a new connection; by default never.</param>
    private Fe3Client Client(FakeFe3 server, TimeSpan? attemptTimeout = null, TimeSpan? budget = null,
        TimeSpan[]? delays = null, string? sessionFile = null, Func<DateTime>? clock = null, TimeSpan? hedgeAfter = null)
    {
        var http = new StoreHttp(server);
        _disposables.Add(http);
        return new Fe3Client(http, sessionFile, clock ?? (() => DateTime.UtcNow))
        {
            HedgeAfter = hedgeAfter ?? TimeSpan.FromHours(1),
            AttemptTimeout = attemptTimeout ?? TimeSpan.FromSeconds(10),
            CallBudget = budget ?? TimeSpan.FromSeconds(30),
            RetryDelays = delays ?? [TimeSpan.FromMilliseconds(10), TimeSpan.FromMilliseconds(20)],
            LinkDelays = [.. Enumerable.Repeat(TimeSpan.FromMilliseconds(10), 5)],
            Warn = _log.Enqueue,
        };
    }

    /// <summary>What the service sent for ChatGPT's update on 23 December 2026: a good answer with no links in it.</summary>
    private const string NoLinksReply =
        "<s:Envelope xmlns:s=\"http://www.w3.org/2003/05/soap-envelope\"><s:Body>" +
        "<GetExtendedUpdateInfo2Response xmlns=\"http://www.microsoft.com/SoftwareDistribution/Server/ClientWebService\"><GetExtendedUpdateInfo2Result />" +
        "</GetExtendedUpdateInfo2Response></s:Body></s:Envelope>";

    [Fact]
    public async Task A_link_that_isnt_there_yet_is_asked_for_a_little_longer()
    {
        var server = new FakeFe3 { FileUrl = (n, _, _) => Task.FromResult(Reply(HttpStatusCode.OK, n <= 5 ? NoLinksReply : FileUrlReply)) };
        var url = await Client(server).GetDownloadUrlAsync(AppFile, CancellationToken.None);
        Assert.Equal(FileUrl, url.OriginalString);
        Assert.Equal(6, server.Count(Fe3Client.FileUrlCall));
        Assert.Contains(_log, l => l.Contains("failed on try 5 of 6: no download link for " + AppFullName, StringComparison.Ordinal));
    }

    [Fact]
    public void Waiting_for_a_link_takes_most_of_a_minute_and_fits_the_calls_budget()
    {
        using var http = new StoreHttp(new FakeFe3());
        var fe3 = new Fe3Client(http);
        var waits = fe3.LinkDelays.Sum(d => d.TotalSeconds);
        Assert.InRange(waits, 45, 60);
        // The pauses are up to a quarter longer; every one of them still leaves time for its try.
        Assert.True(waits * 1.25 + 10 < fe3.CallBudget.TotalSeconds);
    }

    // ---- Retrying with a fresh session ----

    [Fact]
    public async Task A_400_is_retried_with_a_fresh_session()
    {
        var server = new FakeFe3 { Sync = FirstThen(() => Reply(HttpStatusCode.BadRequest, "<html><body><h2>Bad Request - Invalid Header</h2></body></html>"), SyncReply()) };
        var files = await Client(server).GetFilesAsync("cat", CancellationToken.None);

        Assert.Equal(AppFullName, Assert.Single(files).PackageFullName);
        Assert.Equal(2, server.Count(Fe3Client.GetCookieCall));
        var syncs = server.Bodies(Fe3Client.SyncUpdatesCall);
        Assert.Equal(2, syncs.Count);
        Assert.Contains("<EncryptedData>cookie-1</EncryptedData>", syncs[0]);
        Assert.Contains("<EncryptedData>cookie-2</EncryptedData>", syncs[1]);

        // The log says which call failed, how, and the IDs to look it up by.
        var line = Assert.Single(_log);
        Assert.Contains("SyncUpdates failed on try 1 of 3", line);
        Assert.Contains("HTTP 400", line);
        Assert.Contains("Bad Request - Invalid Header", line);
        Assert.Contains("sent MS-CV ", line);
        Assert.Contains("MS-CorrelationId 5f6b20d3-1beb-4295-a569-8d6b6f59e71a", line);
        Assert.Contains("MS-RequestId 5b0198ab-4198-45de-9e4d-fc40b8545200", line);
        Assert.Contains("Trying again with a fresh session", line);
    }

    [Fact]
    public async Task An_invalid_cookie_fault_gets_a_fresh_cookie()
    {
        var server = new FakeFe3 { Sync = FirstThen(() => Reply(HttpStatusCode.InternalServerError, InvalidCookieFault), SyncReply()) };
        var files = await Client(server).GetFilesAsync("cat", CancellationToken.None);

        Assert.Single(files);
        Assert.Equal(2, server.Count(Fe3Client.GetCookieCall));
        // Once each: the shared client didn't retry the 500 itself with the same bad cookie.
        Assert.Equal(2, server.Count(Fe3Client.SyncUpdatesCall));
        Assert.Contains("cookie-2", server.Bodies(Fe3Client.SyncUpdatesCall)[1]);
        var line = Assert.Single(_log);
        Assert.Contains("HTTP 500", line);
        Assert.Contains("fault InvalidCookie \"Fault occurred InvalidCookie\", fault ID 73aac0b8-d285-459e-bca0-57d9e1e92715", line);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.RequestTimeout)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.BadGateway)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.GatewayTimeout)]
    public async Task Passing_failures_are_retried_once_each(HttpStatusCode status)
    {
        var server = new FakeFe3 { Sync = FirstThen(() => Reply(status, ""), SyncReply()) };
        Assert.Single(await Client(server).GetFilesAsync("cat", CancellationToken.None));
        Assert.Equal(2, server.Count(Fe3Client.SyncUpdatesCall));
        Assert.Equal(2, server.Count(Fe3Client.GetCookieCall));
        Assert.Contains($"HTTP {(int)status}", Assert.Single(_log));
    }

    [Fact]
    public async Task A_persistent_400_fails_plainly_and_names_the_call()
    {
        var server = new FakeFe3 { Sync = Always(HttpStatusCode.BadRequest) };
        var ex = await Assert.ThrowsAsync<StoreServiceException>(() => Client(server).GetFilesAsync("cat", CancellationToken.None));

        Assert.Equal(Plain400, ex.Message);
        Assert.DoesNotContain("HTTP", ex.Message);
        Assert.DoesNotContain("400", ex.Message);
        Assert.Equal(400, ex.StatusCode);
        // Three tries, each with its own session, and no more.
        Assert.Equal(3, server.Count(Fe3Client.SyncUpdatesCall));
        Assert.Equal(3, server.Count(Fe3Client.GetCookieCall));
        Assert.Equal(3, _log.Count);
        var last = _log.Last();
        Assert.Contains("SyncUpdates failed on try 3 of 3", last);
        Assert.Contains("HTTP 400", last);
        Assert.Contains("empty reply", last);
        Assert.Contains("Giving up.", last);
    }

    [Fact]
    public async Task A_refusal_that_wont_change_is_not_retried()
    {
        var server = new FakeFe3 { Sync = Always(HttpStatusCode.Forbidden) };
        var ex = await Assert.ThrowsAsync<StoreServiceException>(() => Client(server).GetFilesAsync("cat", CancellationToken.None));
        Assert.Equal(403, ex.StatusCode);
        Assert.Equal("Microsoft's update service didn't answer properly. Please try again in a minute.", ex.Message);
        Assert.Equal(1, server.Count(Fe3Client.SyncUpdatesCall));
        Assert.Contains("Giving up.", Assert.Single(_log));
    }

    [Fact]
    public async Task A_dropped_connection_is_retried()
    {
        var server = new FakeFe3
        {
            Sync = (n, _, _) => n == 1
                ? throw new HttpRequestException("An error occurred while sending the request.", new IOException("Connection reset by peer"))
                : Task.FromResult(Reply(HttpStatusCode.OK, SyncReply())),
        };
        Assert.Single(await Client(server).GetFilesAsync("cat", CancellationToken.None));
        Assert.Equal(2, server.Count(Fe3Client.GetCookieCall));
        var line = Assert.Single(_log);
        Assert.Contains("couldn't connect", line);
        Assert.Contains("Connection reset by peer", line);
    }

    [Fact]
    public async Task A_connection_that_never_comes_says_to_check_the_internet()
    {
        var server = new FakeFe3 { Cookie = (_, _, _) => throw new HttpRequestException("No such host is known.") };
        var ex = await Assert.ThrowsAsync<StoreServiceException>(() => Client(server).GetFilesAsync("cat", CancellationToken.None));
        Assert.Equal("Couldn't connect to Microsoft's update service. Check your internet connection, then try again.", ex.Message);
        Assert.Null(ex.StatusCode);
        Assert.Equal(3, server.Count(Fe3Client.GetCookieCall));
        Assert.Equal(0, server.Count(Fe3Client.SyncUpdatesCall));
        Assert.Contains("GetCookie failed on try 3 of 3 (starting a session for SyncUpdates)", _log.Last());
    }

    [Fact]
    public async Task A_session_reply_without_a_cookie_is_asked_again()
    {
        var server = new FakeFe3
        {
            Cookie = (n, _, _) => Task.FromResult(Reply(HttpStatusCode.OK, n == 1 ? "<html><body>Service maintenance</body></html>" : CookieReply("cookie-2"))),
        };
        Assert.Single(await Client(server).GetFilesAsync("cat", CancellationToken.None));
        Assert.Contains("cookie-2", Assert.Single(server.Bodies(Fe3Client.SyncUpdatesCall)));
        var line = Assert.Single(_log);
        Assert.Contains("GetCookie failed on try 1 of 3 (starting a session for SyncUpdates)", line);
        Assert.Contains("no session cookie", line);
        Assert.Contains("Service maintenance", line);
    }

    [Fact]
    public async Task A_reply_with_no_app_is_asked_again_and_then_taken_as_it_is()
    {
        var once = new FakeFe3 { Sync = FirstThen(() => Reply(HttpStatusCode.OK, SyncReply(framework: true)), SyncReply()) };
        Assert.False(Assert.Single(await Client(once).GetFilesAsync("cat", CancellationToken.None)).IsFramework);
        Assert.Equal(2, once.Count(Fe3Client.GetCookieCall));

        var always = new FakeFe3 { Sync = Ok(SyncReply(framework: true)) };
        Assert.True(Assert.Single(await Client(always).GetFilesAsync("cat", CancellationToken.None)).IsFramework);
        Assert.Equal(3, always.Count(Fe3Client.SyncUpdatesCall));
    }

    [Fact]
    public async Task A_download_link_call_is_retried_without_a_session()
    {
        var server = new FakeFe3 { FileUrl = FirstThen(() => Reply(HttpStatusCode.BadRequest, ""), FileUrlReply) };
        var url = await Client(server).GetDownloadUrlAsync(AppFile, CancellationToken.None);
        Assert.Equal(FileUrl, url.OriginalString);
        Assert.Equal(2, server.Count(Fe3Client.FileUrlCall));
        // It carries no cookie, so none was asked for.
        Assert.Equal(0, server.Count(Fe3Client.GetCookieCall));
        Assert.Contains("GetExtendedUpdateInfo2 failed on try 1 of 3: HTTP 400", Assert.Single(_log));
    }

    // ---- The session cookie ----

    [Fact]
    public async Task Each_answer_hands_the_session_its_next_cookie()
    {
        var server = new FakeFe3();
        var fe3 = Client(server);
        await fe3.GetFilesAsync("cat", CancellationToken.None);
        await fe3.GetFilesAsync("cat", CancellationToken.None);
        await fe3.GetFilesAsync("cat", CancellationToken.None);

        // One GetCookie, then each SyncUpdates sends the cookie the one before handed out.
        Assert.Equal(1, server.Count(Fe3Client.GetCookieCall));
        var syncs = server.Bodies(Fe3Client.SyncUpdatesCall);
        Assert.Contains("<EncryptedData>cookie-1</EncryptedData>", syncs[0]);
        Assert.Contains("<EncryptedData>sync-1</EncryptedData>", syncs[1]);
        Assert.Contains("<EncryptedData>sync-2</EncryptedData>", syncs[2]);
    }

    [Fact]
    public async Task The_cookie_is_dropped_after_a_failure()
    {
        var server = new FakeFe3 { FileUrl = Always(HttpStatusCode.ServiceUnavailable) };
        var fe3 = Client(server, sessionFile: SessionFile);
        await fe3.GetFilesAsync("cat", CancellationToken.None);
        Assert.True(File.Exists(SessionFile));

        await Assert.ThrowsAsync<StoreServiceException>(() => fe3.GetDownloadUrlAsync(AppFile, CancellationToken.None));
        Assert.Equal(3, server.Count(Fe3Client.FileUrlCall));
        // Forgotten everywhere, the saved copy too.
        Assert.False(File.Exists(SessionFile));

        // Any failure, even of a call that carries no cookie, starts the next call on a new session.
        await fe3.GetFilesAsync("cat", CancellationToken.None);
        Assert.Equal(2, server.Count(Fe3Client.GetCookieCall));
        Assert.Contains("<EncryptedData>cookie-2</EncryptedData>", server.Bodies(Fe3Client.SyncUpdatesCall)[^1]);
    }

    [Fact]
    public async Task A_restart_carries_on_with_the_saved_cookie()
    {
        var server = new FakeFe3();
        await Client(server, sessionFile: SessionFile).GetFilesAsync("cat", CancellationToken.None);
        Assert.Equal(1, server.Count(Fe3Client.GetCookieCall));

        // A new client, as after a restart: no GetCookie, and the last cookie handed out.
        await Client(server, sessionFile: SessionFile).GetFilesAsync("cat", CancellationToken.None);
        Assert.Equal(1, server.Count(Fe3Client.GetCookieCall));
        Assert.Contains("<EncryptedData>sync-1</EncryptedData>", server.Bodies(Fe3Client.SyncUpdatesCall)[1]);
    }

    [Fact]
    public async Task A_saved_cookie_is_used_for_eight_hours_at_most()
    {
        var now = new DateTime(2026, 12, 9, 12, 0, 0, DateTimeKind.Utc);
        var server = new FakeFe3();
        await Client(server, sessionFile: SessionFile, clock: () => now).GetFilesAsync("cat", CancellationToken.None);

        now += TimeSpan.FromHours(7.9);
        await Client(server, sessionFile: SessionFile, clock: () => now).GetFilesAsync("cat", CancellationToken.None);
        Assert.Equal(1, server.Count(Fe3Client.GetCookieCall));

        // Its age counts from when it was handed out, so a used session stays fresh…
        now += TimeSpan.FromHours(7.9);
        await Client(server, sessionFile: SessionFile, clock: () => now).GetFilesAsync("cat", CancellationToken.None);
        Assert.Equal(1, server.Count(Fe3Client.GetCookieCall));

        // …and an idle one goes stale.
        now += TimeSpan.FromHours(8.1);
        await Client(server, sessionFile: SessionFile, clock: () => now).GetFilesAsync("cat", CancellationToken.None);
        Assert.Equal(2, server.Count(Fe3Client.GetCookieCall));
        Assert.Equal(Fe3Session.MaxAge, TimeSpan.FromHours(8));
    }

    [Fact]
    public async Task A_damaged_or_odd_session_file_starts_a_new_session()
    {
        var now = new DateTime(2026, 12, 9, 12, 0, 0, DateTimeKind.Utc);
        File.WriteAllText(SessionFile, "{ not json");
        var server = new FakeFe3();
        await Client(server, sessionFile: SessionFile, clock: () => now).GetFilesAsync("cat", CancellationToken.None);
        Assert.Equal(1, server.Count(Fe3Client.GetCookieCall));

        // Saved "in the future": the clock went back, so its age can't be told.
        File.WriteAllText(SessionFile, $$"""{"cookie":"from-the-future","obtainedUtc":"{{now.AddHours(1):O}}"}""");
        await Client(server, sessionFile: SessionFile, clock: () => now).GetFilesAsync("cat", CancellationToken.None);
        Assert.Equal(2, server.Count(Fe3Client.GetCookieCall));
        Assert.DoesNotContain(server.Bodies(Fe3Client.SyncUpdatesCall), b => b.Contains("from-the-future"));
    }

    [Fact]
    public void Cookies_are_read_from_both_kinds_of_answer()
    {
        Assert.Equal("abc", Fe3Client.ReadCookie(CookieReply("abc")));
        Assert.Throws<FormatException>(() => Fe3Client.ReadCookie(CookieReply("")));
        Assert.Equal("next", Fe3Client.ReadNewCookie(SyncReply(newCookie: "next")));
        Assert.Null(Fe3Client.ReadNewCookie(SyncReply(newCookie: null)));
        Assert.Null(Fe3Client.ReadNewCookie(SyncReply(newCookie: " ")));
    }

    // ---- Hung connections and time limits ----

    [Fact]
    public async Task A_hung_reply_is_abandoned_and_tried_again()
    {
        var server = new FakeFe3 { Sync = async (n, _, ct) => n == 1 ? await Hang(ct) : Reply(HttpStatusCode.OK, SyncReply()) };
        var clock = Stopwatch.StartNew();
        var files = await Client(server, attemptTimeout: TimeSpan.FromMilliseconds(300)).GetFilesAsync("cat", CancellationToken.None);

        Assert.Single(files);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5), $"took {clock.Elapsed}");
        Assert.Equal(2, server.Count(Fe3Client.SyncUpdatesCall));
        Assert.Equal(2, server.Count(Fe3Client.GetCookieCall));
        var line = Assert.Single(_log);
        Assert.Contains("SyncUpdates failed on try 1 of 3", line);
        Assert.Contains("no answer within 0.3 s", line);
    }

    [Fact]
    public async Task A_hung_session_request_is_named_in_the_log()
    {
        var server = new FakeFe3 { Cookie = async (n, _, ct) => n == 1 ? await Hang(ct) : Reply(HttpStatusCode.OK, CookieReply("cookie-2")) };
        Assert.Single(await Client(server, attemptTimeout: TimeSpan.FromMilliseconds(300)).GetFilesAsync("cat", CancellationToken.None));
        Assert.Contains("GetCookie failed on try 1 of 3 (starting a session for SyncUpdates): no answer within 0.3 s", Assert.Single(_log));
    }

    [Fact]
    public async Task A_call_that_keeps_hanging_gives_up_within_its_budget()
    {
        var server = new FakeFe3 { Sync = (_, _, ct) => Hang(ct) };
        var budget = TimeSpan.FromSeconds(1);
        var clock = Stopwatch.StartNew();
        var ex = await Assert.ThrowsAsync<StoreServiceException>(() =>
            Client(server, attemptTimeout: TimeSpan.FromMilliseconds(400), budget: budget, delays: [TimeSpan.FromMilliseconds(50), TimeSpan.FromMilliseconds(50)])
                .GetFilesAsync("cat", CancellationToken.None));

        Assert.Null(ex.StatusCode);
        Assert.True(clock.Elapsed < budget + TimeSpan.FromSeconds(2), $"took {clock.Elapsed}");
        // Two 400 ms tries fit in the second; a third would have had too little time left to be worth it.
        // On a slow machine the first try can run long enough that no second one fits.
        var tries = server.Count(Fe3Client.SyncUpdatesCall);
        Assert.InRange(tries, 1, 2);
        // The message only says DanStore tried again when it did.
        Assert.Equal(tries > 1
            ? "Microsoft's update service took too long to answer. DanStore tried again; please try once more in a minute."
            : "Microsoft's update service took too long to answer. Please try again in a minute.", ex.Message);
        Assert.Contains("Giving up.", _log.Last());
    }

    [Fact]
    public void The_default_limits_wait_for_a_slow_answer_but_not_for_a_stuck_connection()
    {
        using var http = new StoreHttp(new FakeFe3());
        var fe3 = new Fe3Client(http);
        // On the service's slow days the file list took 22 to 27 s and still came back right:
        // a try waits for that, inside the shared client's own 45 s limit.
        Assert.True(fe3.AttemptTimeout >= TimeSpan.FromSeconds(30));
        Assert.True(fe3.AttemptTimeout < TimeSpan.FromSeconds(45));
        // A stuck connection gets a second copy of the request well before that.
        Assert.True(fe3.HedgeAfter <= TimeSpan.FromSeconds(10));
        Assert.True(fe3.HedgeAfter >= ConnectionRace.Stagger[^1] + TimeSpan.FromSeconds(3), "every raced connect has started and had a moment");
        // The budget bounds every try and pause together, and leaves room for a second try.
        Assert.True(fe3.AttemptTimeout * (fe3.RetryDelays.Count + 1) > fe3.CallBudget, "the budget, not the tries, is the limit");
        Assert.True(fe3.CallBudget >= fe3.AttemptTimeout * 2);
        Assert.Equal([TimeSpan.FromMilliseconds(500), TimeSpan.FromMilliseconds(1500)], fe3.RetryDelays);
    }

    // ---- A second copy over a new connection ----

    [Fact]
    public async Task A_request_with_no_answer_gets_a_copy_over_a_new_connection_and_the_first_answer_wins()
    {
        var server = new FakeFe3 { Sync = async (n, _, ct) => n == 1 ? await Hang(ct) : Reply(HttpStatusCode.OK, SyncReply()) };
        var clock = Stopwatch.StartNew();
        var files = await Client(server, attemptTimeout: TimeSpan.FromSeconds(20), hedgeAfter: TimeSpan.FromMilliseconds(200))
            .GetFilesAsync("cat", CancellationToken.None);

        Assert.Single(files);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5), $"took {clock.Elapsed}");
        // One try, no failure to report, one session.
        Assert.Empty(_log);
        Assert.Equal(1, server.Count(Fe3Client.GetCookieCall));
        // The copy asked for HTTP/1.1, which never shares the first request's connection.
        Assert.Equal([HttpVersion.Version20, HttpVersion.Version11], server.Versions(Fe3Client.SyncUpdatesCall));
    }

    [Fact]
    public async Task A_slow_first_answer_still_wins_and_its_copy_is_called_off()
    {
        var copyCalledOff = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var server = new FakeFe3
        {
            Sync = async (n, _, ct) =>
            {
                if (n == 1)
                {
                    await Task.Delay(600, ct);
                    return Reply(HttpStatusCode.OK, SyncReply(newCookie: "sync-1"));
                }
                // Not ct.Register: the copy's own wait is called off first (callbacks run
                // newest first) and can end it inline, removing a registration before it runs.
                try
                {
                    return await Hang(ct);
                }
                catch (OperationCanceledException)
                {
                    copyCalledOff.TrySetResult();
                    throw;
                }
            },
        };
        var files = await Client(server, attemptTimeout: TimeSpan.FromSeconds(20), hedgeAfter: TimeSpan.FromMilliseconds(150))
            .GetFilesAsync("cat", CancellationToken.None);

        Assert.Single(files);
        Assert.Equal(2, server.Count(Fe3Client.SyncUpdatesCall));
        await copyCalledOff.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Empty(_log);
    }

    [Fact]
    public async Task When_both_copies_fail_the_try_fails_once_and_the_next_one_gets_through()
    {
        var server = new FakeFe3
        {
            Sync = async (n, _, ct) =>
            {
                if (n == 3) return Reply(HttpStatusCode.OK, SyncReply());
                // The connection is dropped after a while, as the real service did on a slow day.
                await Task.Delay(n == 1 ? 400 : 300, ct);
                throw new HttpRequestException("An existing connection was forcibly closed by the remote host.");
            },
        };
        var files = await Client(server, attemptTimeout: TimeSpan.FromSeconds(20), hedgeAfter: TimeSpan.FromMilliseconds(150))
            .GetFilesAsync("cat", CancellationToken.None);

        Assert.Single(files);
        Assert.Equal(3, server.Count(Fe3Client.SyncUpdatesCall));
        var line = Assert.Single(_log);
        Assert.Contains("SyncUpdates failed on try 1 of 3", line);
        Assert.Contains("forcibly closed", line);
    }

    [Fact]
    public async Task A_refusal_from_the_first_copy_is_the_answer()
    {
        // An answer, even a refusal that won't change, isn't a stuck connection: no need to wait for the copy.
        var server = new FakeFe3
        {
            Sync = async (n, _, ct) =>
            {
                if (n == 1)
                {
                    await Task.Delay(400, ct);
                    return Reply(HttpStatusCode.Forbidden, "");
                }
                return await Hang(ct);
            },
        };
        var clock = Stopwatch.StartNew();
        await Assert.ThrowsAsync<StoreServiceException>(() =>
            Client(server, attemptTimeout: TimeSpan.FromSeconds(20), hedgeAfter: TimeSpan.FromMilliseconds(150)).GetFilesAsync("cat", CancellationToken.None));
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5), $"took {clock.Elapsed}");
    }

    // ---- Cancelling ----

    [Fact]
    public async Task Cancelling_a_hung_request_stops_at_once_without_retrying()
    {
        using var cts = new CancellationTokenSource();
        var server = new FakeFe3
        {
            Sync = (_, _, ct) =>
            {
                cts.CancelAfter(TimeSpan.FromMilliseconds(100));
                return Hang(ct);
            },
        };
        var clock = Stopwatch.StartNew();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Client(server, attemptTimeout: TimeSpan.FromSeconds(10)).GetFilesAsync("cat", cts.Token));
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5), $"took {clock.Elapsed}");
        Assert.Equal(1, server.Count(Fe3Client.SyncUpdatesCall));
        Assert.Empty(_log);
    }

    [Fact]
    public async Task Cancelling_during_the_pause_stops_retrying()
    {
        using var cts = new CancellationTokenSource();
        var server = new FakeFe3
        {
            Sync = (_, _, _) =>
            {
                cts.CancelAfter(TimeSpan.FromMilliseconds(100));
                return Task.FromResult(Reply(HttpStatusCode.BadRequest, ""));
            },
        };
        var clock = Stopwatch.StartNew();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Client(server, delays: [TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(10)]).GetFilesAsync("cat", cts.Token));
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5), $"took {clock.Elapsed}");
        Assert.Equal(1, server.Count(Fe3Client.SyncUpdatesCall));
        Assert.Equal(1, server.Count(Fe3Client.GetCookieCall));
    }

    // ---- What goes into the log ----

    [Fact]
    public void Faults_are_logged_by_their_code()
    {
        Assert.Equal("fault InvalidCookie \"Fault occurred InvalidCookie\", fault ID 73aac0b8-d285-459e-bca0-57d9e1e92715",
            Fe3CallException.DescribeReply(InvalidCookieFault));
        // Without an error code in the detail, the most specific SOAP code.
        const string security =
            "<s:Envelope xmlns:s=\"http://www.w3.org/2003/05/soap-envelope\"><s:Body><s:Fault>" +
            "<s:Code><s:Value>s:Sender</s:Value><s:Subcode><s:Value xmlns:a=\"urn:wss\">a:InvalidSecurity</s:Value></s:Subcode></s:Code>" +
            "<s:Reason><s:Text xml:lang=\"en-US\">An error occurred when verifying security for the message.</s:Text></s:Reason>" +
            "</s:Fault></s:Body></s:Envelope>";
        Assert.Equal("fault a:InvalidSecurity \"An error occurred when verifying security for the message.\"", Fe3CallException.DescribeReply(security));
    }

    [Fact]
    public void Other_replies_are_logged_by_their_first_400_characters()
    {
        Assert.Equal("empty reply", Fe3CallException.DescribeReply("  "));
        var page = "<html>\n  <body>" + new string('x', 1000) + "</body></html>";
        var described = Fe3CallException.DescribeReply(page);
        Assert.StartsWith("reply \"<html> <body>xxx", described);
        Assert.EndsWith("…\"", described);
        Assert.Equal(Fe3CallException.ExcerptLength + "reply \"…\"".Length, described.Length);
        // An envelope is shown from its body; its headers are the same every time.
        Assert.Equal("reply \"<Nothing>here</Nothing>\"",
            Fe3CallException.DescribeReply("<s:Envelope xmlns:s=\"http://www.w3.org/2003/05/soap-envelope\"><s:Header><a>b</a></s:Header><s:Body><Nothing>here</Nothing></s:Body></s:Envelope>"));
        Assert.Throws<XmlException>(() => Fe3UpdateParser.LoadXml("not xml"));
        Assert.Equal("reply \"not xml\"", Fe3CallException.DescribeReply("not xml"));
    }
}
