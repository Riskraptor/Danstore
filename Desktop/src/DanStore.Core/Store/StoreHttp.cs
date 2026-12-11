using System.Net;
using System.Net.Http.Headers;

namespace DanStore.Core.Store;

/// <summary>
/// The one HTTP client the app uses for Microsoft's services: pooled HTTP/2
/// connections opened by racing connects, compression, a correlation vector
/// like the Store's own, and a couple of quick retries for dropped
/// connections and busy servers.
/// </summary>
public sealed class StoreHttp : IDisposable
{
    /// <summary>The Store's API hosts, for <see cref="PrewarmAsync(Uri[])"/>.</summary>
    public static readonly Uri[] StoreHosts =
    [
        new("https://storeedgefd.dsx.mp.microsoft.com/"),
        new("https://displaycatalog.mp.microsoft.com/"),
        new("https://fe3cr.delivery.mp.microsoft.com/"),
    ];

    private readonly HttpClient _client;
    private readonly HttpClient _untimed;
    private readonly string _cvBase = Convert.ToBase64String(Guid.NewGuid().ToByteArray())[..16];
    private long _cvCounter;

    public StoreHttp(HttpMessageHandler? handler = null, string? userAgent = null)
    {
        var shared = handler ?? CreateHandler();
        _client = Configure(new HttpClient(shared, disposeHandler: true) { Timeout = TimeSpan.FromSeconds(45) }, userAgent);
        // The same connections, with no limit of its own: disposing it leaves the handler to _client.
        _untimed = Configure(new HttpClient(shared, disposeHandler: false) { Timeout = System.Threading.Timeout.InfiniteTimeSpan }, userAgent);
    }

    private static HttpClient Configure(HttpClient client, string? userAgent)
    {
        client.DefaultRequestVersion = HttpVersion.Version20;
        client.DefaultVersionPolicy = HttpVersionPolicy.RequestVersionOrLower;
        client.DefaultRequestHeaders.UserAgent.ParseAdd(userAgent ?? $"DanStore/{AppInfo.Version}");
        client.DefaultRequestHeaders.AcceptEncoding.Add(new StringWithQualityHeaderValue("gzip"));
        client.DefaultRequestHeaders.AcceptEncoding.Add(new StringWithQualityHeaderValue("br"));
        return client;
    }

    /// <summary>
    /// How long opening a connection may take, every raced attempt and the
    /// TLS handshake included. Racing gets most connects through in a second
    /// or two even when SYNs are lost; this is the limit for a network that
    /// is really down.
    /// </summary>
    public static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(30);

    /// <summary>
    /// The handler behind every DanStore client, downloads included. Connects
    /// are raced (see <see cref="ConnectionRace"/>), and connections are kept
    /// for a while: opening one can take seconds on a lossy network, and the
    /// Store's hosts are asked again and again while someone browses.
    /// </summary>
    public static SocketsHttpHandler CreateHandler()
    {
        var handler = new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            PooledConnectionLifetime = TimeSpan.FromMinutes(15),
            PooledConnectionIdleTimeout = TimeSpan.FromMinutes(10),
            ConnectTimeout = StoreHttp.ConnectTimeout,
            ConnectCallback = ConnectionRace.ConnectAsync,
            MaxConnectionsPerServer = 16,
            // Parallel requests to one host over HTTP/2 may still open more
            // than one connection instead of queueing on a full one.
            EnableMultipleHttp2Connections = true,
        };
        // The system's check first; when it can't anchor a chain (no Microsoft
        // roots off Windows, a stale root store on tweaked Windows), the
        // bundled roots get a say. See RootTrust.
        handler.SslOptions.RemoteCertificateValidationCallback = RootTrust.Validate;
        return handler;
    }

    public HttpClient Client => _client;

    /// <summary>
    /// <see cref="Client"/>'s connections without its 45 s limit (an HttpClient's limit stops
    /// every request, whatever token is passed), for a caller that sets its own: the feedback
    /// form waits 70 s for the site.
    /// </summary>
    public HttpClient UntimedClient => _untimed;

    /// <summary><see cref="Client"/>'s limit for one request (45 s), for tests to scale down.</summary>
    internal TimeSpan RequestTimeout
    {
        get => _client.Timeout;
        set => _client.Timeout = value;
    }

    private ConnectionWarmer? _warmer;

    /// <summary>
    /// Opens connections to these hosts ahead of time, so the first real
    /// request doesn't wait for a connect and a handshake. Each gets one
    /// small HEAD request; whatever it answers, the connection stays in the
    /// pool. A host opened in the last couple of minutes isn't asked again.
    /// Never throws: a failure here only means no head start.
    /// </summary>
    public Task PrewarmAsync(params Uri[] hosts) => PrewarmAsync(hosts, CancellationToken.None);

    /// <inheritdoc cref="PrewarmAsync(Uri[])"/>
    public Task PrewarmAsync(IEnumerable<Uri> hosts, CancellationToken ct)
    {
        var warmer = LazyInitializer.EnsureInitialized(ref _warmer, () => new ConnectionWarmer(async (origin, token) =>
        {
            using var response = await SendAsync(() => new HttpRequestMessage(HttpMethod.Head, origin), token, attempts: 1).ConfigureAwait(false);
        }));
        return warmer.WarmAsync(hosts, ct);
    }

    /// <param name="attempts">
    /// How many tries a dropped connection or a busy server gets. A caller
    /// with its own retries passes 1, so the two don't multiply.
    /// </param>
    /// <param name="version">
    /// The HTTP version to use instead of HTTP/2 (or lower). HTTP/1.1 goes
    /// over a connection of its own, never one shared with HTTP/2 requests.
    /// </param>
    public async Task<HttpResponseMessage> SendAsync(Func<HttpRequestMessage> createRequest, CancellationToken ct, int attempts = 3, Version? version = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(attempts, 1);
        for (var attempt = 1; ; attempt++)
        {
            using var request = createRequest();
            // HttpClient's default version only covers requests it builds
            // itself, so each one is set here. The Store's hosts speak HTTP/2,
            // which serves parallel calls on one connection; a host that
            // doesn't gets HTTP/1.1.
            request.Version = version ?? _client.DefaultRequestVersion;
            request.VersionPolicy = version is null ? _client.DefaultVersionPolicy : HttpVersionPolicy.RequestVersionOrLower;
            request.Headers.TryAddWithoutValidation("MS-CV", $"{_cvBase}.{Interlocked.Increment(ref _cvCounter)}");
            HttpResponseMessage? response = null;
            try
            {
                response = await _client.SendAsync(request, HttpCompletionOption.ResponseContentRead, ct).ConfigureAwait(false);
                if (attempt < attempts && IsTransient(response.StatusCode))
                {
                    response.Dispose();
                    await Task.Delay(Backoff(attempt), ct).ConfigureAwait(false);
                    continue;
                }
                return response;
            }
            catch (HttpRequestException) when (attempt < attempts && !ct.IsCancellationRequested)
            {
                response?.Dispose();
            }
            catch (TaskCanceledException) when (attempt < attempts && !ct.IsCancellationRequested)
            {
                // HttpClient's own timeout, not the caller cancelling.
                response?.Dispose();
            }
            await Task.Delay(Backoff(attempt), ct).ConfigureAwait(false);
        }
    }

    public async Task<string?> GetStringAsync(string url, CancellationToken ct, string accept = "application/json")
    {
        using var response = await SendAsync(() =>
        {
            var r = new HttpRequestMessage(HttpMethod.Get, url);
            r.Headers.Accept.ParseAdd(accept);
            return r;
        }, ct).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        if (!response.IsSuccessStatusCode) throw Refused(url, response.StatusCode);
        return await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
    }

    /// <summary>The exact bytes at <paramref name="url"/> (for checking a signature), or null when it isn't there.</summary>
    public async Task<byte[]?> GetBytesAsync(string url, CancellationToken ct)
    {
        using var response = await SendAsync(() => new HttpRequestMessage(HttpMethod.Get, url), ct).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        if (!response.IsSuccessStatusCode) throw Refused(url, response.StatusCode);
        return await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
    }

    /// <summary>
    /// A server's error answer: plain words for the person, and what the server
    /// said (its host and status) for the log, where it's written straight away.
    /// </summary>
    private static StoreServiceException Refused(string url, HttpStatusCode status)
    {
        var uri = new Uri(url);
        var detail = $"{uri.Host} answered HTTP {(int)status}.";
        Log.Warn($"{detail} ({uri.AbsolutePath})");
        var words = string.Equals(uri.Host, new Uri(AppInfo.Website).Host, StringComparison.OrdinalIgnoreCase)
            ? StoreServiceException.WebsiteNoAnswer
            : StoreServiceException.NoAnswer;
        return new StoreServiceException(words, (int)status) { Detail = detail };
    }

    private static bool IsTransient(HttpStatusCode code) =>
        code is HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests or HttpStatusCode.BadGateway
            or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout or HttpStatusCode.InternalServerError;

    private static TimeSpan Backoff(int attempt) => TimeSpan.FromMilliseconds(400 * attempt * attempt);

    public void Dispose()
    {
        _untimed.Dispose();
        _client.Dispose();
    }
}

/// <summary>A Microsoft service answered with an error, or something it sent could not be read.</summary>
public sealed class StoreServiceException(string message, int? statusCode = null, Exception? inner = null)
    : Exception(message, inner)
{
    /// <summary>A Store server answered with an error.</summary>
    public const string NoAnswer = "The Store didn't answer. Try again in a moment.";

    /// <summary>DanStore's own website (where its updates come from) answered with an error.</summary>
    public const string WebsiteNoAnswer = "DanStore's website didn't answer. Try again in a moment.";

    public int? StatusCode { get; } = statusCode;

    /// <summary>What the server said ("displaycatalog.mp.microsoft.com answered HTTP 503."), for the log; never shown.</summary>
    public string? Detail { get; init; }
}
