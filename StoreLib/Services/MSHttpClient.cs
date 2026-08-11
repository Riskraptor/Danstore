using Polly;
using Polly.CircuitBreaker;
using Polly.Retry;
using Polly.Timeout;
using StoreLib.Utilities;
using System;
using System.Diagnostics;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace StoreLib.Services
{
    /// <summary>
    /// HttpClient wrapper that injects the MS Correlation Vector + a default User-Agent
    /// on every outgoing request.
    ///
    /// Every upstream call goes through a Polly v8 resilience pipeline:
    ///   - per-attempt timeout (25s) so a slow MS endpoint cannot wedge the batch
    ///   - exponential-backoff retry on transient failures (2 retries, fresh request clone per attempt)
    ///   - circuit breaker (5 failures in 30s -> open for 30s) so a sustained
    ///     MS Store outage fails fast instead of melting the CPU
    ///   - OpenTelemetry Activity so traces show the upstream call shape
    ///   - structured logging on retries / circuit-breaker trips
    ///
    /// The pipeline is shared (process-wide) so we don't rebuild it per call.
    /// </summary>
    public class MSHttpClient : HttpClient
    {
        private readonly CorrelationVector _cv = new CorrelationVector();

        // Process-wide shared instance for callers that do not have access to DI.
        // HttpClient is thread-safe; creating one per request causes socket exhaustion.
        private static readonly Lazy<MSHttpClient> _shared = new Lazy<MSHttpClient>(() => new MSHttpClient());
        public static MSHttpClient Shared => _shared.Value;

        // Optional logger. Defaulted to a no-op logger so this class has no
        // hard dependency on a host logger. StoreAPI plugs in a real one.
        private ILogger _logger = NullLogger.Instance;
        public ILogger Logger
        {
            get => _logger;
            set => _logger = value ?? NullLogger.Instance;
        }

        // OpenTelemetry source — the host (StoreAPI) adds an Otlp/Console
        // exporter. Activities are emitted regardless; if no listener is
        // attached the calls are effectively free.
        public static readonly ActivitySource ActivitySource = new("StoreLib.MSHttpClient", "1.2.1");

        private static readonly ResiliencePipeline _pipeline = BuildPipeline();

        public MSHttpClient()
            : base(new SocketsHttpHandler
            {
                PooledConnectionLifetime = TimeSpan.FromMinutes(2),
                PooledConnectionIdleTimeout = TimeSpan.FromMinutes(1),
                AutomaticDecompression = System.Net.DecompressionMethods.All,
            })
        {
            _cv.Init();
            Timeout = TimeSpan.FromSeconds(45);
            DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "StoreLib");
        }

        private static ResiliencePipeline BuildPipeline()
        {
            // Order matters: timeout sits INSIDE retry so each attempt has its
            // own budget; circuit breaker sits OUTSIDE both so a sustained
            // outage trips it without spending retries.
            return new ResiliencePipelineBuilder()
                .AddCircuitBreaker(new CircuitBreakerStrategyOptions
                {
                    FailureRatio = 0.5,
                    MinimumThroughput = 5,
                    SamplingDuration = TimeSpan.FromSeconds(30),
                    BreakDuration = TimeSpan.FromSeconds(30),
                    ShouldHandle = new PredicateBuilder()
                        .Handle<HttpRequestException>()
                        .Handle<TimeoutRejectedException>()
                        .Handle<TaskCanceledException>()
                        .HandleResult(r => r is HttpResponseMessage resp &&
                                           (int)resp.StatusCode >= 500),
                })
                .AddRetry(new RetryStrategyOptions
                {
                    MaxRetryAttempts = 2,
                    BackoffType = DelayBackoffType.Exponential,
                    UseJitter = true,
                    Delay = TimeSpan.FromMilliseconds(500),
                    ShouldHandle = new PredicateBuilder()
                        .Handle<HttpRequestException>()
                        .Handle<TimeoutRejectedException>()
                        .Handle<TaskCanceledException>()
                        .HandleResult(r => r is HttpResponseMessage resp &&
                                           (int)resp.StatusCode >= 500),
                })
                .AddTimeout(new TimeoutStrategyOptions
                {
                    // FE3 SOAP responses (SyncUpdates) are multi-megabyte and
                    // regularly exceed 10s on small instances — a too-tight
                    // per-attempt budget turns every packages request into a
                    // retry storm. 25s per attempt, 2 retries, 45s total cap.
                    Timeout = TimeSpan.FromSeconds(25),
                })
                .Build();
        }

        /// <summary>
        /// Override of SendAsync to add the MS-CV tracking header to every
        /// request, wrap the call in a Polly resilience pipeline, and emit an
        /// OpenTelemetry Activity for tracing.
        /// </summary>
        public override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            request.Headers.TryAddWithoutValidation("MS-CV", _cv.GetValue());
            _cv.Increment();

            // Start an OTel activity. The HttpClient instrumentation in the host
            // will add a child span for the actual HTTP call; this parent span
            // carries the resilience outcome and any tags we add here.
            using var activity = ActivitySource.StartActivity(
                $"MSStore {request.Method} {HostFromUri(request.RequestUri)}",
                ActivityKind.Client);

            if (activity is not null)
            {
                activity.SetTag("http.request.method", request.Method.Method);
                activity.SetTag("url.full", request.RequestUri?.ToString());
                activity.SetTag("danstore.upstream", "ms_store");
            }

            // CORRECTNESS: an HttpRequestMessage can only be sent ONCE — .NET
            // throws InvalidOperationException("The request message was already
            // sent") on reuse. The retry strategy therefore must send a fresh
            // clone per attempt; buffer the content bytes up front so the body
            // can be replayed.
            byte[]? contentBytes = null;
            if (request.Content is not null)
            {
                contentBytes = await request.Content.ReadAsByteArrayAsync(cancellationToken);
            }

            try
            {
                var response = await _pipeline.ExecuteAsync(
                    async ct => await base.SendAsync(BuildAttemptRequest(request, contentBytes), ct),
                    cancellationToken);

                if (activity is not null)
                {
                    activity.SetTag("http.response.status_code", (int)response.StatusCode);
                    if (!response.IsSuccessStatusCode)
                    {
                        activity.SetStatus(ActivityStatusCode.Error,
                            $"Upstream returned {(int)response.StatusCode}");
                    }
                }
                return response;
            }
            catch (BrokenCircuitException ex)
            {
                _logger.Log(Microsoft.Extensions.Logging.LogLevel.Warning, ex,
                    "MSStore circuit breaker is open — failing fast for {Method} {Url}",
                    request.Method, request.RequestUri);
                activity?.SetStatus(ActivityStatusCode.Error, "Circuit breaker open");
                throw;
            }
            catch (TimeoutRejectedException ex)
            {
                _logger.Log(Microsoft.Extensions.Logging.LogLevel.Warning, ex,
                    "MSStore attempt timed out after 25s for {Method} {Url}",
                    request.Method, request.RequestUri);
                activity?.SetStatus(ActivityStatusCode.Error, "Per-attempt timeout");
                throw;
            }
            catch (Exception ex)
            {
                _logger.Log(Microsoft.Extensions.Logging.LogLevel.Error, ex,
                    "MSStore request failed for {Method} {Url}",
                    request.Method, request.RequestUri);
                activity?.SetStatus(ActivityStatusCode.Error, ex.Message);
                throw;
            }
        }

        /// <summary>
        /// Builds a sendable clone of the caller's request for one attempt.
        /// The original message is used purely as a template so retries never
        /// reuse an already-sent HttpRequestMessage.
        /// </summary>
        private static HttpRequestMessage BuildAttemptRequest(HttpRequestMessage template, byte[]? contentBytes)
        {
            var clone = new HttpRequestMessage(template.Method, template.RequestUri)
            {
                Version = template.Version,
                VersionPolicy = template.VersionPolicy,
            };
            foreach (var header in template.Headers)
            {
                clone.Headers.TryAddWithoutValidation(header.Key, header.Value);
            }
            if (contentBytes is not null)
            {
                var content = new ByteArrayContent(contentBytes);
                if (template.Content is not null)
                {
                    foreach (var header in template.Content.Headers)
                    {
                        content.Headers.TryAddWithoutValidation(header.Key, header.Value);
                    }
                }
                clone.Content = content;
            }
            return clone;
        }

        private static string HostFromUri(Uri? uri)
        {
            if (uri is null) return "unknown";
            // Bucket the path so traces don't explode with a million cardinality.
            // We keep the first two path segments (e.g. "/displaycatalog") and
            // hash the rest away.
            var path = uri.AbsolutePath;
            var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
            return parts.Length <= 2 ? path : "/" + string.Join("/", parts.Take(2)) + "/{id}";
        }
    }
}
