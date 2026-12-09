using System.Net;
using System.Net.Http.Headers;

namespace DanStore.Core.Store;

/// <summary>
/// The one HTTP client the app uses for Microsoft's services: pooled
/// connections, compression, a correlation vector like the Store's own, and a
/// couple of quick retries for dropped connections and busy servers.
/// </summary>
public sealed class StoreHttp : IDisposable
{
    private readonly HttpClient _client;
    private readonly string _cvBase = Convert.ToBase64String(Guid.NewGuid().ToByteArray())[..16];
    private long _cvCounter;

    public StoreHttp(HttpMessageHandler? handler = null, string? userAgent = null)
    {
        _client = new HttpClient(handler ?? CreateHandler(), disposeHandler: true)
        {
            Timeout = TimeSpan.FromSeconds(45),
        };
        _client.DefaultRequestHeaders.UserAgent.ParseAdd(userAgent ?? $"DanStore/{AppInfo.Version}");
        _client.DefaultRequestHeaders.AcceptEncoding.Add(new StringWithQualityHeaderValue("gzip"));
        _client.DefaultRequestHeaders.AcceptEncoding.Add(new StringWithQualityHeaderValue("br"));
    }

    public static SocketsHttpHandler CreateHandler()
    {
        var handler = new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            PooledConnectionLifetime = TimeSpan.FromMinutes(3),
            PooledConnectionIdleTimeout = TimeSpan.FromMinutes(1),
            ConnectTimeout = TimeSpan.FromSeconds(15),
            MaxConnectionsPerServer = 16,
            EnableMultipleHttp2Connections = true,
        };
        // The system's check first; when it can't anchor a chain (no Microsoft
        // roots off Windows, a stale root store on tweaked Windows), the
        // bundled roots get a say. See RootTrust.
        handler.SslOptions.RemoteCertificateValidationCallback = RootTrust.Validate;
        return handler;
    }

    public HttpClient Client => _client;

    public async Task<HttpResponseMessage> SendAsync(Func<HttpRequestMessage> createRequest, CancellationToken ct)
    {
        const int attempts = 3;
        for (var attempt = 1; ; attempt++)
        {
            using var request = createRequest();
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
