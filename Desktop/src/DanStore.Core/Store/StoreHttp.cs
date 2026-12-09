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
    private readonly string _cvBase = Convert.ToBase64String(Guid.NewGuid().ToByteArray())[..16];
    private long _cvCounter;

    public StoreHttp(HttpMessageHandler? handler = null, string? userAgent = null)
    {
        _client = new HttpClient(handler ?? CreateHandler(), disposeHandler: true)
        {
            Timeout = TimeSpan.FromSeconds(45),
            DefaultRequestVersion = HttpVersion.Version20,
            DefaultVersionPolicy = HttpVersionPolicy.RequestVersionOrLower,
        };
        _client.DefaultRequestHeaders.UserAgent.ParseAdd(userAgent ?? $"DanStore/{AppInfo.Version}");
        _client.DefaultRequestHeaders.AcceptEncoding.Add(new StringWithQualityHeaderValue("gzip"));
        _client.DefaultRequestHeaders.AcceptEncoding.Add(new StringWithQualityHeaderValue("br"));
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
    /// Opens connections to these hosts ahead of time, so the first real
    /// request doesn't wait for a connect and a handshake. Each gets one
    /// small HEAD request; whatever it answers, the connection stays in the
    /// pool. Never throws: a failure here only means no head start.
    /// </summary>
    public Task PrewarmAsync(params Uri[] hosts) => PrewarmAsync(hosts, CancellationToken.None);

    /// <inheritdoc cref="PrewarmAsync(Uri[])"/>
    public Task PrewarmAsync(IEnumerable<Uri> hosts, CancellationToken ct) =>
        Task.WhenAll(hosts.Where(h => h.IsAbsoluteUri).Select(h => new Uri(h.GetLeftPart(UriPartial.Authority) + "/")).Distinct().Select(async origin =>
        {
            try
            {
                using var response = await SendAsync(() => new HttpRequestMessage(HttpMethod.Head, origin), ct, attempts: 1).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Log.Info($"Couldn't open a connection to {origin.Host} ahead of time: {ex.Message}");
            }
        }));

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
        if (!response.IsSuccessStatusCode)
            throw new StoreServiceException($"{new Uri(url).Host} answered HTTP {(int)response.StatusCode}.", (int)response.StatusCode);
        return await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
    }

    /// <summary>The exact bytes at <paramref name="url"/> (for checking a signature), or null when it isn't there.</summary>
    public async Task<byte[]?> GetBytesAsync(string url, CancellationToken ct)
    {
        using var response = await SendAsync(() => new HttpRequestMessage(HttpMethod.Get, url), ct).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        if (!response.IsSuccessStatusCode)
            throw new StoreServiceException($"{new Uri(url).Host} answered HTTP {(int)response.StatusCode}.", (int)response.StatusCode);
        return await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
    }

    private static bool IsTransient(HttpStatusCode code) =>
        code is HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests or HttpStatusCode.BadGateway
            or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout or HttpStatusCode.InternalServerError;

    private static TimeSpan Backoff(int attempt) => TimeSpan.FromMilliseconds(400 * attempt * attempt);

    public void Dispose() => _client.Dispose();
}

/// <summary>A Microsoft service answered with an error, or something it sent could not be read.</summary>
public sealed class StoreServiceException(string message, int? statusCode = null, Exception? inner = null)
    : Exception(message, inner)
{
    public int? StatusCode { get; } = statusCode;
}
