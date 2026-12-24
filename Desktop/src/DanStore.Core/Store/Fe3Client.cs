using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Xml;

namespace DanStore.Core.Store;

/// <summary>
/// Windows Update's FE3 delivery service: the same SOAP endpoint the
/// Microsoft Store uses to turn a product into package files and signed CDN
/// links. Free apps need no Microsoft account; the public device ticket below
/// is the one Windows sends before anyone signs in.
/// <para>
/// The service has bad spells: for a while it answers some valid requests
/// with HTTP 400 or a 5xx fault, or doesn't answer at all. So a call that
/// fails that way drops the session cookie and is tried again with a fresh
/// one, a couple of times, within a fixed time budget. Every failure is
/// logged with the call's name, the status, the fault or the start of the
/// reply, and the request IDs. The cookie itself is kept between calls and
/// between runs; see <see cref="Fe3Session"/>.
/// </para>
/// </summary>
public sealed class Fe3Client
{
    private const string Endpoint = "https://fe3cr.delivery.mp.microsoft.com/ClientWebService/client.asmx";
    private const string SecuredEndpoint = Endpoint + "/secured";

    // The three calls, named as Windows Update names them.
    internal const string GetCookieCall = "GetCookie";
    internal const string SyncUpdatesCall = "SyncUpdates";
    internal const string FileUrlCall = "GetExtendedUpdateInfo2";

    /// <summary>The IDs worth logging from a reply, for matching a failure with Microsoft's side.</summary>
    private static readonly string[] IdHeaders = ["MS-CV", "MS-CorrelationId", "MS-RequestId", "X-MSEdge-Ref", "X-Azure-Ref"];

    private const string DeviceTicket = "<Device>dAA9AEUAdwBBAHcAQQBzAE4AMwBCAEEAQQBVADEAYgB5AHMAZQBtAGIAZQBEAFYAQwArADMAZgBtADcAbwBXAHkASAA3AGIAbgBnAEcAWQBtAEEAQQBMAGoAbQBqAFYAVQB2AFEAYwA0AEsAVwBFAC8AYwBDAEwANQBYAGUANABnAHYAWABkAGkAegBHAGwAZABjADEAZAAvAFcAeQAvAHgASgBQAG4AVwBRAGUAYwBtAHYAbwBjAGkAZwA5AGoAZABwAE4AawBIAG0AYQBzAHAAVABKAEwARAArAFAAYwBBAFgAbQAvAFQAcAA3AEgAagBzAEYANAA0AEgAdABsAC8AMQBtAHUAcgAwAFMAdQBtAG8AMABZAGEAdgBqAFIANwArADQAcABoAC8AcwA4ADEANgBFAFkANQBNAFIAbQBnAFIAQwA2ADMAQwBSAEoAQQBVAHYAZgBzADQAaQB2AHgAYwB5AEwAbAA2AHoAOABlAHgAMABrAFgAOQBPAHcAYQB0ADEAdQBwAFMAOAAxAEgANgA4AEEASABzAEoAegBnAFQAQQBMAG8AbgBBADIAWQBBAEEAQQBpAGcANQBJADMAUQAvAFYASABLAHcANABBAEIAcQA5AFMAcQBhADEAQgA4AGsAVQAxAGEAbwBLAEEAdQA0AHYAbABWAG4AdwBWADMAUQB6AHMATgBtAEQAaQBqAGgANQBkAEcAcgBpADgAQQBlAEUARQBWAEcAbQBXAGgASQBCAE0AUAAyAEQAVwA0ADMAZABWAGkARABUAHoAVQB0AHQARQBMAEgAaABSAGYAcgBhAGIAWgBsAHQAQQBUAEUATABmAHMARQBGAFUAYQBRAFMASgB4ADUAeQBRADgAagBaAEUAZQAyAHgANABCADMAMQB2AEIAMgBqAC8AUgBLAGEAWQAvAHEAeQB0AHoANwBUAHYAdAB3AHQAagBzADYAUQBYAEIAZQA4AHMAZwBJAG8AOQBiADUAQQBCADcAOAAxAHMANgAvAGQAUwBFAHgATgBEAEQAYQBRAHoAQQBYAFAAWABCAFkAdQBYAFEARQBzAE8AegA4AHQAcgBpAGUATQBiAEIAZQBUAFkAOQBiAG8AQgBOAE8AaQBVADcATgBSAEYAOQAzAG8AVgArAFYAQQBiAGgAcAAwAHAAUgBQAFMAZQBmAEcARwBPAHEAdwBTAGcANwA3AHMAaAA5AEoASABNAHAARABNAFMAbgBrAHEAcgAyAGYARgBpAEMAUABrAHcAVgBvAHgANgBuAG4AeABGAEQAbwBXAC8AYQAxAHQAYQBaAHcAegB5AGwATABMADEAMgB3AHUAYgBtADUAdQBtAHAAcQB5AFcAYwBLAFIAagB5AGgAMgBKAFQARgBKAFcANQBnAFgARQBJADUAcAA4ADAARwB1ADIAbgB4AEwAUgBOAHcAaQB3AHIANwBXAE0AUgBBAFYASwBGAFcATQBlAFIAegBsADkAVQBxAGcALwBwAFgALwB2AGUATAB3AFMAawAyAFMAUwBIAGYAYQBLADYAagBhAG8AWQB1AG4AUgBHAHIAOABtAGIARQBvAEgAbABGADYASgBDAGEAYQBUAEIAWABCAGMAdgB1AGUAQwBKAG8AOQA4AGgAUgBBAHIARwB3ADQAKwBQAEgAZQBUAGIATgBTAEUAWABYAHoAdgBaADYAdQBXADUARQBBAGYAZABaAG0AUwA4ADgAVgBKAGMAWgBhAEYASwA3AHgAeABnADAAdwBvAG4ANwBoADAAeABDADYAWgBCADAAYwBZAGoATAByAC8ARwBlAE8AegA5AEcANABRAFUASAA5AEUAawB5ADAAZAB5AEYALwByAGUAVQAxAEkAeQBpAGEAcABwAGgATwBQADgAUwAyAHQANABCAHIAUABaAFgAVAB2AEMAMABQADcAegBPACsAZgBHAGsAeABWAG0AKwBVAGYAWgBiAFEANQA1AHMAdwBFAD0AJgBwAD0A</Device>";

    private readonly StoreHttp _http;
    private readonly Fe3Session _session;
    private readonly SemaphoreSlim _cookieLock = new(1, 1);

    /// <param name="http">The shared client.</param>
    /// <param name="sessionFile">Where the session cookie is kept between runs; null keeps it in memory only.</param>
    public Fe3Client(StoreHttp http, string? sessionFile = null)
        : this(http, sessionFile, static () => DateTime.UtcNow)
    {
    }

    /// <param name="utcNow">The clock a saved cookie's age is measured with; replaceable for tests.</param>
    internal Fe3Client(StoreHttp http, string? sessionFile, Func<DateTime> utcNow)
    {
        _http = http;
        _session = new Fe3Session(sessionFile, utcNow);
    }

    /// <summary>
    /// How long one request may take before it's abandoned and tried again.
    /// A healthy reply takes a second or two, but on the service's slow days
    /// the file list has taken 22 to 27 seconds and still come back right,
    /// so a try waits nearly as long as the shared client allows (45 s). A
    /// connection that has quietly stopped is dealt with sooner, by
    /// <see cref="HedgeAfter"/>.
    /// </summary>
    internal TimeSpan AttemptTimeout { get; init; } = TimeSpan.FromSeconds(40);

    /// <summary>
    /// How long a request goes without an answer before a copy of it is sent
    /// over a new connection, the first answer winning. A slow service then
    /// costs nothing extra, and a connection (or a server behind it) that
    /// stopped answering doesn't hold the whole try.
    /// </summary>
    internal TimeSpan HedgeAfter { get; init; } = TimeSpan.FromSeconds(8);

    /// <summary>
    /// How long one call may take in all, every try and pause included, so
    /// the retries here can't add up to a long wait. The shared client's own
    /// retries are off for these calls, so they don't multiply with these.
    /// </summary>
    internal TimeSpan CallBudget { get; init; } = TimeSpan.FromSeconds(90);

    /// <summary>
    /// The pause before each retry, give or take a quarter so clients that
    /// failed together don't all come back at once. There is one retry per
    /// entry.
    /// </summary>
    internal IReadOnlyList<TimeSpan> RetryDelays { get; init; } = [TimeSpan.FromMilliseconds(500), TimeSpan.FromMilliseconds(1500)];

    /// <summary>
    /// The pauses when the service answers, but without a download link. That
    /// lasts longer than a lost request: asked three times in four seconds,
    /// it had none for an update it handed out two and a half minutes later.
    /// </summary>
    internal IReadOnlyList<TimeSpan> LinkDelays { get; init; } =
        [TimeSpan.FromMilliseconds(500), TimeSpan.FromMilliseconds(1500), TimeSpan.FromSeconds(6), TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(30)];

    /// <summary>Where failures are written: the app's log, unless a test is listening.</summary>
    internal Action<string> Warn { get; init; } = Log.Warn;

    /// <summary>Every file Windows Update offers for a product's category: the app's versions and its frameworks.</summary>
    public Task<IReadOnlyList<Fe3File>> GetFilesAsync(string wuCategoryId, CancellationToken ct) =>
        CallAsync(SyncUpdatesCall, async token =>
        {
            var cookie = await GetCookieAsync(token).ConfigureAwait(false);
            var body = string.Format(CultureInfo.InvariantCulture, Template("WUIDRequest.xml"), cookie, SecurityElement(wuCategoryId), DeviceTicket);
            var reply = await PostAsync(SyncUpdatesCall, Endpoint, body, token).ConfigureAwait(false);
            var files = Read(SyncUpdatesCall, reply, xml => Fe3UpdateParser.Parse(WebUtility.HtmlDecode(xml)));
            // The answer hands out the session's next cookie.
            if (Read(SyncUpdatesCall, reply, ReadNewCookie) is { } next) _session.Remember(next);
            return files;
        },
        // Now and then the service answers a valid request with no app at
        // all; another ask with a fresh session gets the real list.
        files => files.Any(f => !f.IsFramework) ? null : "the reply listed no app files",
        ct);

    /// <summary>The signed CDN link of one file; it stays valid for a few hours.</summary>
    public Task<Uri> GetDownloadUrlAsync(Fe3File file, CancellationToken ct) =>
        // This call carries no session cookie, so trying again is just this
        // call again; the failure still drops the cookie for the next SyncUpdates.
        CallAsync(FileUrlCall, async token =>
        {
            var body = string.Format(CultureInfo.InvariantCulture, Template("FE3FileUrl.xml"), SecurityElement(file.UpdateId), SecurityElement(file.RevisionNumber), DeviceTicket);
            var reply = await PostAsync(FileUrlCall, SecuredEndpoint, body, token).ConfigureAwait(false);
            var locations = Read(FileUrlCall, reply, ParseFileLocations);
            return SelectPackageUrl(locations, file.Digest)
                   ?? throw Fe3CallException.BadReply(FileUrlCall, $"no download link for {file.PackageFullName}", reply.Body, reply.Ids);
        }, null, ct);

    /// <summary>
    /// Opens the session (or keeps the current one) ahead of the file list, so
    /// the two needn't run one after the other. One try, no longer than any
    /// other: if it fails, the file list opens the session itself, with retries.
    /// </summary>
    public async Task WarmUpAsync(CancellationToken ct)
    {
        using var attempt = CancellationTokenSource.CreateLinkedTokenSource(ct);
        attempt.CancelAfter(AttemptTimeout);
        await GetCookieAsync(attempt.Token).ConfigureAwait(false);
    }

    internal static IReadOnlyList<(Uri Url, string? Digest)> ParseFileLocations(string xml)
    {
        var doc = Fe3UpdateParser.LoadXml(xml);
        var list = new List<(Uri, string?)>();
        foreach (XmlNode node in doc.GetElementsByTagName("FileLocation"))
        {
            string? url = null, digest = null;
            foreach (XmlNode child in node.ChildNodes)
            {
                if (child.LocalName == "Url") url = child.InnerText.Trim();
                else if (child.LocalName == "FileDigest") digest = child.InnerText.Trim();
            }
            if (url is not null && Uri.TryCreate(url, UriKind.Absolute, out var uri)) list.Add((uri, digest));
        }
        return list;
    }

    /// <summary>
    /// The service answers with the package and its blockmap. Each carries
    /// the digest of its file, which picks the package; the blockmap's URL is
    /// the bare 99-character path, the package's carries signed parameters.
    /// </summary>
    internal static Uri? SelectPackageUrl(IReadOnlyList<(Uri Url, string? Digest)> locations, string? digest)
    {
        if (!string.IsNullOrEmpty(digest))
        {
            foreach (var (url, d) in locations)
            {
                if (string.Equals(d, digest, StringComparison.Ordinal)) return url;
            }
        }
        foreach (var (url, _) in locations)
        {
            if (url.OriginalString.Length != 99) return url;
        }
        return null;
    }

    /// <summary>
    /// Runs one call: up to <see cref="RetryDelays"/>.Count + 1 tries (more for
    /// a missing link, see <see cref="LinkDelays"/>) within
    /// <see cref="CallBudget"/>. Any failure drops the session cookie, so the
    /// next try starts a new session. When the caller cancels, nothing is
    /// retried and the cancellation comes straight back.
    /// </summary>
    /// <param name="call">The call's name, for the log.</param>
    /// <param name="attempt">One try: the request (and a session first, if it needs one) and reading the reply.</param>
    /// <param name="retryIf">For a reply that worked but is worth asking again for: why, or null when it's fine.</param>
    private async Task<T> CallAsync<T>(string call, Func<CancellationToken, Task<T>> attempt, Func<T, string?>? retryIf, CancellationToken ct)
    {
        var started = Stopwatch.GetTimestamp();
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        budget.CancelAfter(CallBudget);
        for (var n = 1; ; n++)
        {
            Fe3CallException failure;
            try
            {
                var result = await attempt(budget.Token).ConfigureAwait(false);
                if (retryIf?.Invoke(result) is not { } reason) return result;
                DropSession();
                var most = RetryDelays.Count + 1;
                if (NextPause(n, started, RetryDelays) is not { } wait)
                {
                    Warn($"Windows Update {call}: {reason}, still on try {n} of {most}. Going on with that.");
                    return result;
                }
                Warn($"Windows Update {call}: {reason} on try {n} of {most}. Trying again with a fresh session in {Seconds(wait)}.");
                await Task.Delay(wait, ct).ConfigureAwait(false);
                continue;
            }
            catch (Exception ex) when (ex is not OperationCanceledException && ct.IsCancellationRequested)
            {
                // The caller gave up meanwhile; that, not the failure, is the outcome.
                throw new OperationCanceledException(ex.Message, ex, ct);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested && AsFailure(call, ex) is { } f)
            {
                failure = f;
            }

            // Whatever went wrong, the session may be part of it.
            DropSession();
            var delays = failure is { Problem: Fe3Problem.BadReply, Call: FileUrlCall } ? LinkDelays : RetryDelays;
            var tries = delays.Count + 1;
            var pause = failure.IsRetryable ? NextPause(n, started, delays) : null;
            var during = failure.Call == call ? "" : $" (starting a session for {call})";
            var again = call == FileUrlCall ? "Trying again" : "Trying again with a fresh session";
            Warn($"Windows Update {failure.Call} failed on try {n} of {tries}{during}: {failure.Summary}. "
                 + (pause is { } p ? $"{again} in {Seconds(p)}." : "Giving up."));
            if (pause is not { } delay) throw new StoreServiceException(failure.UserMessage(retried: n > 1), failure.Status, failure);
            await Task.Delay(delay, ct).ConfigureAwait(false);
        }
    }

    /// <summary>A failure worth reporting and maybe retrying, as one of ours; null for a bug, which should surface as it is.</summary>
    private static Fe3CallException? AsFailure(string call, Exception ex) => ex switch
    {
        Fe3CallException f => f,
        // The call's budget ran out mid-request (the caller didn't cancel).
        OperationCanceledException => Fe3CallException.TimedOut(call, "out of time for this call", "", ex),
        HttpRequestException h => Fe3CallException.Unreachable(call, h, ""),
        _ => null,
    };

    /// <summary>The pause before the next try, or null when there are no tries left or not enough time for one.</summary>
    private TimeSpan? NextPause(int triesDone, long started, IReadOnlyList<TimeSpan> delays)
    {
        if (triesDone > delays.Count) return null;
        var pause = delays[triesDone - 1] * (0.75 + Random.Shared.NextDouble() * 0.5);
        // A try squeezed into the last moment of the budget would only time out.
        var shortest = AttemptTimeout < TimeSpan.FromSeconds(2) ? AttemptTimeout : TimeSpan.FromSeconds(2);
        return CallBudget - Stopwatch.GetElapsedTime(started) - pause >= shortest ? pause : null;
    }

    private static string Seconds(TimeSpan t) => t.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture) + " s";

    private void DropSession() => _session.Forget();

    private async Task<string> GetCookieAsync(CancellationToken ct)
    {
        if (_session.Cookie is { } cookie) return cookie;
        await _cookieLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_session.Cookie is { } again) return again;
            var reply = await PostAsync(GetCookieCall, Endpoint, Template("GetCookie.xml"), ct).ConfigureAwait(false);
            var fresh = Read(GetCookieCall, reply, ReadCookie);
            _session.Remember(fresh);
            return fresh;
        }
        finally
        {
            _cookieLock.Release();
        }
    }

    /// <summary>The cookie in a GetCookie reply.</summary>
    internal static string ReadCookie(string xml)
    {
        var doc = Fe3UpdateParser.LoadXml(xml);
        var data = doc.GetElementsByTagName("EncryptedData");
        if (data.Count == 0 || string.IsNullOrWhiteSpace(data[0]!.InnerText))
            throw new FormatException("the reply had no session cookie");
        return data[0]!.InnerText.Trim();
    }

    /// <summary>The next cookie a SyncUpdates answer hands out (NewCookie/EncryptedData), or null when it has none.</summary>
    internal static string? ReadNewCookie(string xml)
    {
        using var reader = XmlReader.Create(new StringReader(xml), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
        while (reader.Read())
        {
            if (reader.NodeType != XmlNodeType.Element || reader.LocalName != "NewCookie" || reader.IsEmptyElement) continue;
            var depth = reader.Depth;
            while (reader.Read() && reader.Depth > depth)
            {
                if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "EncryptedData")
                {
                    var cookie = reader.ReadElementContentAsString().Trim();
                    return cookie.Length > 0 ? cookie : null;
                }
            }
            return null;
        }
        return null;
    }

    /// <summary>A reply that came back "OK", with the IDs to log should it turn out unusable.</summary>
    private readonly record struct Fe3Reply(string Body, string Ids);

    /// <summary>
    /// One try of a request (the retries are <see cref="CallAsync"/>'s),
    /// abandoned after <see cref="AttemptTimeout"/>. When it has no answer
    /// after <see cref="HedgeAfter"/>, the same request also goes out over a
    /// new HTTP/1.1 connection; the first good answer wins and the other is
    /// called off. Every way it can fail comes out as an
    /// <see cref="Fe3CallException"/> naming the call, except the caller
    /// cancelling.
    /// </summary>
    private async Task<Fe3Reply> PostAsync(string call, string url, string body, CancellationToken ct)
    {
        using var attempt = CancellationTokenSource.CreateLinkedTokenSource(ct);
        attempt.CancelAfter(AttemptTimeout);
        var sent = new List<HttpRequestMessage>();
        var running = new List<Task<Fe3Reply>> { SendOnceAsync(call, url, body, null, sent, attempt.Token) };
        try
        {
            if (HedgeAfter < AttemptTimeout
                && await Task.WhenAny(running[0], Task.Delay(HedgeAfter, attempt.Token)).ConfigureAwait(false) != running[0]
                && !attempt.IsCancellationRequested)
            {
                Log.Info($"Windows Update {call}: no answer after {Seconds(HedgeAfter)}; asking again over a new connection alongside.");
                running.Add(SendOnceAsync(call, url, body, HttpVersion.Version11, sent, attempt.Token));
            }
            while (true)
            {
                var done = await Task.WhenAny(running).ConfigureAwait(false);
                running.Remove(done);
                try
                {
                    return await done.ConfigureAwait(false);
                }
                catch (Fe3CallException f) when (f.IsRetryable && running.Count > 0)
                {
                    // The other copy may still get through.
                    Log.Info($"Windows Update {call}: one copy failed ({f.Summary}); waiting for the other.");
                }
            }
        }
        catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
        {
            throw Fe3CallException.TimedOut(call, $"no answer within {Seconds(AttemptTimeout)}", RequestIds(sent.FirstOrDefault(), null), ex);
        }
        finally
        {
            // Whichever copy is still running lost the race.
            if (running.Count > 0)
            {
                attempt.Cancel();
                foreach (var loser in running)
                    _ = loser.ContinueWith(static t => _ = t.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            }
        }
    }

    private async Task<Fe3Reply> SendOnceAsync(string call, string url, string body, Version? version, List<HttpRequestMessage> sent, CancellationToken ct)
    {
        HttpRequestMessage? request = null;
        try
        {
            using var response = await _http.SendAsync(() =>
            {
                request = new HttpRequestMessage(HttpMethod.Post, url) { Content = new StringContent(body, Encoding.UTF8, "application/soap+xml") };
                lock (sent) sent.Add(request);
                return request;
            }, ct, attempts: 1, version).ConfigureAwait(false);
            var text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            var ids = RequestIds(request, response);
            if (!response.IsSuccessStatusCode)
                throw Fe3CallException.Refused(call, (int)response.StatusCode, response.ReasonPhrase, text, ids);
            return new Fe3Reply(text, ids);
        }
        catch (HttpRequestException ex)
        {
            throw Fe3CallException.Unreachable(call, ex, RequestIds(request, null));
        }
    }

    /// <summary>"sent MS-CV abc.12, MS-CorrelationId …": the correlation vector DanStore sent and the IDs the reply carried.</summary>
    private static string RequestIds(HttpRequestMessage? sent, HttpResponseMessage? response)
    {
        var parts = new List<string>();
        if (sent is not null && sent.Headers.TryGetValues("MS-CV", out var cv)) parts.Add("sent MS-CV " + string.Join(",", cv));
        if (response is not null)
        {
            foreach (var name in IdHeaders)
            {
                if (response.Headers.TryGetValues(name, out var values)) parts.Add(name + " " + string.Join(",", values));
            }
        }
        return string.Join(", ", parts);
    }

    /// <summary>Reads a reply, turning one that can't be read into a failure of the call that fetched it.</summary>
    private static T Read<T>(string call, Fe3Reply reply, Func<string, T> parse)
    {
        try
        {
            return parse(reply.Body);
        }
        catch (Exception ex) when (ex is XmlException or FormatException)
        {
            throw Fe3CallException.BadReply(call, $"unreadable reply ({ex.Message})", reply.Body, reply.Ids, ex);
        }
    }

    private static string SecurityElement(string value) => System.Security.SecurityElement.Escape(value) ?? "";

    private static readonly Dictionary<string, string> Templates = new(StringComparer.Ordinal);

    private static string Template(string name)
    {
        lock (Templates)
        {
            if (Templates.TryGetValue(name, out var cached)) return cached;
            using var stream = typeof(Fe3Client).Assembly.GetManifestResourceStream("DanStore.Core.Xml." + name)
                               ?? throw new InvalidOperationException($"Missing embedded template {name}.");
            using var reader = new StreamReader(stream);
            return Templates[name] = reader.ReadToEnd();
        }
    }
}

/// <summary>One downloadable file from a SyncUpdates answer.</summary>
public sealed record Fe3File
{
    public required string UpdateId { get; init; }
    public required string RevisionNumber { get; init; }
    /// <summary>Package full name ("Microsoft.VCLibs.140.00_14.0.33519.0_x64__8wekyb3d8bbwe").</summary>
    public required string PackageFullName { get; init; }
    /// <summary>Lower-case extension without the dot ("appx", "msixbundle"...).</summary>
    public string? Extension { get; init; }
    public long Size { get; init; }
    /// <summary>Base64 digest published by Windows Update.</summary>
    public string? Digest { get; init; }
    /// <summary>"SHA1" or "SHA256".</summary>
    public string? DigestAlgorithm { get; init; }
    public DateTime? ModifiedUtc { get; init; }
    public string? IdentityName { get; init; }
    public bool IsFramework { get; init; }
    public bool IsBundle { get; init; }
    public IReadOnlyList<string> BundledArchitectures { get; init; } = [];
    public Version? MinWindowsVersion { get; init; }
    /// <summary>Drivers, Windows version and device families the package needs (from its ApplicabilityBlob).</summary>
    public PackageRequirements Requirements { get; init; } = PackageRequirements.None;

    public bool IsEncrypted => Extension is "eappx" or "emsix" or "eappxbundle" or "emsixbundle";

    public string Architecture => PackageNames.TryParseFullName(PackageFullName, out _, out _, out var arch, out _) ? arch : "neutral";

    public Version Version => PackageNames.TryParseFullName(PackageFullName, out _, out var v, out _, out _) ? v : new Version(0, 0);

    public string FileName => PackageFullName + "." + (Extension ?? (IsBundle ? "msixbundle" : "msix"));
}

/// <summary>
/// Parses the HTML-decoded SyncUpdates response. Each file is described in
/// two places joined on the numeric update ID: NewUpdates/UpdateInfo carries
/// the identity needed to ask for the URL and the AppxMetadata, and
/// ExtendedUpdateInfo carries the File element (name, size, digest) and
/// whether it is a framework.
/// </summary>
public static class Fe3UpdateParser
{
    public static XmlDocument LoadXml(string xml)
    {
        var doc = new XmlDocument { XmlResolver = null };
        using var reader = XmlReader.Create(new StringReader(xml), new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
        });
        doc.Load(reader);
        return doc;
    }

    public static IReadOnlyList<Fe3File> Parse(string decodedXml)
    {
        var doc = LoadXml(decodedXml);
        var extended = new Dictionary<string, (XmlElement File, XmlElement? Properties)>(StringComparer.Ordinal);
        foreach (var update in Descendants(doc.DocumentElement, "ExtendedUpdateInfo").SelectMany(e => Descendants(e, "Update")))
        {
            var id = ChildText(update, "ID");
            if (id is null) continue;
            var file = Descendants(update, "File").FirstOrDefault(f => f.HasAttribute("InstallerSpecificIdentifier") && f.HasAttribute("FileName"));
            if (file is null) continue;
            extended[id] = (file, Descendants(update, "ExtendedProperties").FirstOrDefault());
        }

        var results = new List<Fe3File>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var info in Descendants(doc.DocumentElement, "NewUpdates").SelectMany(e => Descendants(e, "UpdateInfo")))
        {
            // Only updates with a SecuredFragment have a downloadable file.
            if (!Descendants(info, "SecuredFragment").Any()) continue;
            var id = ChildText(info, "ID");
            if (id is null || !extended.TryGetValue(id, out var ext)) continue;
            var identity = Descendants(info, "UpdateIdentity").FirstOrDefault();
            var updateId = identity?.GetAttribute("UpdateID");
            if (string.IsNullOrEmpty(updateId)) continue;

            var appx = Descendants(info, "AppxMetadata").FirstOrDefault();
            var fullName = NullIfEmpty(ext.File.GetAttribute("InstallerSpecificIdentifier")) ?? NullIfEmpty(appx?.GetAttribute("PackageMoniker"));
            if (fullName is null) continue;
            var digest = NullIfEmpty(ext.File.GetAttribute("Digest"));
            // Some frameworks are listed under more than one update; same file.
            if (!seen.Add(fullName + "|" + digest)) continue;

            var blob = appx is null ? null : Descendants(appx, "ApplicabilityBlob").FirstOrDefault()?.InnerText;
            ReadBlob(blob, out var bundled, out var minVersion, out var requirements);
            var extension = ExtensionOf(ext.File.GetAttribute("FileName"));

            results.Add(new Fe3File
            {
                UpdateId = updateId,
                RevisionNumber = NullIfEmpty(identity!.GetAttribute("RevisionNumber")) ?? "1",
                PackageFullName = fullName,
                Extension = extension,
                Size = long.TryParse(ext.File.GetAttribute("Size"), NumberStyles.None, CultureInfo.InvariantCulture, out var size) ? size : 0,
                Digest = digest,
                DigestAlgorithm = NullIfEmpty(ext.File.GetAttribute("DigestAlgorithm")),
                ModifiedUtc = DateTime.TryParse(ext.File.GetAttribute("Modified"), CultureInfo.InvariantCulture,
                    DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var modified) ? modified : null,
                IdentityName = NullIfEmpty(ext.Properties?.GetAttribute("PackageIdentityName"))
                               ?? (PackageNames.TryParseFullName(fullName, out var name, out _, out _, out _) ? name : null),
                IsFramework = string.Equals(ext.Properties?.GetAttribute("IsAppxFramework"), "true", StringComparison.OrdinalIgnoreCase),
                IsBundle = string.Equals(appx?.GetAttribute("IsAppxBundle"), "true", StringComparison.OrdinalIgnoreCase)
                           || (extension?.EndsWith("bundle", StringComparison.Ordinal) ?? false),
                BundledArchitectures = bundled,
                MinWindowsVersion = minVersion,
                Requirements = requirements,
            });
        }
        return results;
    }

    private static void ReadBlob(string? json, out IReadOnlyList<string> bundledArchitectures, out Version? minWindowsVersion, out PackageRequirements requirements)
    {
        // Same JSON as the catalog's PlatformDependencyXmlBlob; a malformed
        // blob only costs these optional details.
        var blob = ApplicabilityBlob.Parse(json);
        bundledArchitectures = blob.BundledPackages
            .Select(p => PackageNames.TryParseFullName(p, out _, out _, out var arch, out _) ? arch : "neutral")
            .Where(a => a != "neutral")
            .Distinct()
            .ToList();
        minWindowsVersion = blob.Requirements.MinWindowsVersion;
        requirements = blob.Requirements;
    }

    private static string? ExtensionOf(string? fileName)
    {
        if (string.IsNullOrEmpty(fileName)) return null;
        var dot = fileName.LastIndexOf('.');
        return dot < 0 || dot == fileName.Length - 1 ? null : fileName[(dot + 1)..].ToLowerInvariant();
    }

    private static string? NullIfEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;

    private static string? ChildText(XmlElement parent, string localName)
    {
        foreach (XmlNode child in parent.ChildNodes)
        {
            if (child is XmlElement e && e.LocalName == localName) return NullIfEmpty(e.InnerText.Trim());
        }
        return null;
    }

    private static IEnumerable<XmlElement> Descendants(XmlElement? root, string localName)
    {
        if (root is null) yield break;
        foreach (XmlNode node in root.GetElementsByTagName("*"))
        {
            if (node is XmlElement e && e.LocalName == localName) yield return e;
        }
    }
}
