using Polly;
using Polly.CircuitBreaker;
using Polly.Retry;
using Polly.Timeout;
using StoreLib.Utilities;
using System;
using System.Diagnostics;
using System.Linq;
using System.Net.Http;
using System.Net.Security;
using System.Security.Cryptography.X509Certificates;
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
            : base(BuildHandler())
        {
            _cv.Init();
            Timeout = TimeSpan.FromSeconds(45);
            DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "StoreLib");
        }

        private static SocketsHttpHandler BuildHandler()
        {
            var handler = new SocketsHttpHandler
            {
                PooledConnectionLifetime = TimeSpan.FromMinutes(2),
                PooledConnectionIdleTimeout = TimeSpan.FromMinutes(1),
                AutomaticDecompression = System.Net.DecompressionMethods.All,
            };

            // TLS to Microsoft's Windows Update (FE3) endpoints fails on Linux
            // containers with AuthenticationException. Two independent causes,
            // both fixed here:
            //   1. The server often does not send the full intermediate chain,
            //      so .NET can't build a path to the trusted root -> PartialChain.
            //   2. The container can't reach Microsoft's OCSP/CRL endpoints, so
            //      revocation status is unknown -> RevocationStatusUnknown.
            // We do NOT blindly trust every certificate. We accept the handshake
            // only when the presented chain roots in a certificate our process
            // trusts (the OS store PLUS the Microsoft roots we bundle), with
            // revocation treated as non-fatal. Anything else is rejected.
            handler.SslOptions.CertificateRevocationCheckMode = X509RevocationMode.NoCheck;
            handler.SslOptions.RemoteCertificateValidationCallback = ValidateMicrosoftCertificate;
            return handler;
        }

        // Extra trust anchors: the Microsoft roots baked into the image (also
        // installed into the OS store, but kept here so validation succeeds
        // even if the OS store lookup misses them).
        private static readonly Lazy<X509Certificate2Collection> _extraRoots =
            new Lazy<X509Certificate2Collection>(LoadBundledRoots);

        private static X509Certificate2Collection LoadBundledRoots()
        {
            var collection = new X509Certificate2Collection();
            try
            {
                foreach (var path in new[] { "/etc/ssl/certs", "/usr/local/share/ca-certificates" })
                {
                    if (!System.IO.Directory.Exists(path)) continue;
                    foreach (var file in System.IO.Directory.EnumerateFiles(path, "microsoft*root*ca*.crt"))
                    {
                        try { collection.Add(X509CertificateLoader.LoadCertificateFromFile(file)); }
                        catch { /* skip unreadable/legacy files */ }
                    }
                }
            }
            catch { /* directory access issues -> rely on OS store only */ }
            return collection;
        }

        // Diagnostic snapshot of the most recent TLS validation, readable via
        // the /api/packages?diag=cookie endpoint. Never contains secrets — only
        // certificate subjects/issuers and chain-status flags.
        public static volatile string? LastHandshakeDiagnostic;

        private static bool ValidateMicrosoftCertificate(
            object sender, X509Certificate? certificate, X509Chain? chain, SslPolicyErrors errors)
        {
            var accepted = ValidateMicrosoftCertificateCore(certificate, errors, out var diag);
            LastHandshakeDiagnostic = $"accepted={accepted}; {diag}";
            return accepted;
        }

        private static bool ValidateMicrosoftCertificateCore(
            X509Certificate? certificate, SslPolicyErrors errors, out string diag)
        {
            var rootsLoaded = _extraRoots.Value.Count;
            diag = $"sslPolicyErrors={errors}; rootsLoaded={rootsLoaded}";

            // Perfectly valid per the OS store — accept immediately.
            if (errors == SslPolicyErrors.None) return true;

            // A missing hostname match is never acceptable, even for MS hosts.
            if (errors.HasFlag(SslPolicyErrors.RemoteCertificateNameMismatch)) { diag += "; reject=NameMismatch"; return false; }
            if (certificate is null) { diag += "; reject=NullCert"; return false; }

            using var leaf = X509CertificateLoader.LoadCertificate(certificate.GetRawCertData());
            diag += $"; leafSubject={leaf.Subject}; leafIssuer={leaf.Issuer}";

            using var rebuilt = new X509Chain();
            rebuilt.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
            rebuilt.ChainPolicy.VerificationFlags = X509VerificationFlags.IgnoreCertificateAuthorityRevocationUnknown
                | X509VerificationFlags.IgnoreEndRevocationUnknown
                | X509VerificationFlags.IgnoreRootRevocationUnknown;
            if (rootsLoaded > 0)
            {
                rebuilt.ChainPolicy.ExtraStore.AddRange(_extraRoots.Value);
                rebuilt.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
                rebuilt.ChainPolicy.CustomTrustStore.AddRange(_extraRoots.Value);
            }

            bool built = rebuilt.Build(leaf);
            diag += $"; built={built}; elements={rebuilt.ChainElements.Count}";
            var statusFlags = string.Join("|", rebuilt.ChainStatus.Select(s => s.Status.ToString()));
            diag += $"; chainStatus=[{statusFlags}]";
            if (rebuilt.ChainElements.Count > 0)
            {
                var topEl = rebuilt.ChainElements[rebuilt.ChainElements.Count - 1].Certificate;
                diag += $"; topSubject={topEl.Subject}; topIssuer={topEl.Issuer}";
            }
            if (rootsLoaded > 0)
            {
                diag += "; roots=[" + string.Join(" , ", _extraRoots.Value.Select(r => r.Subject)) + "]";
            }

            if (built) return true;

            // Accept if the only remaining defects are revocation-unknown.
            bool onlyRevocationUnknown = rebuilt.ChainStatus.Length > 0;
            foreach (var status in rebuilt.ChainStatus)
            {
                if (status.Status == X509ChainStatusFlags.NoError) continue;
                if (status.Status == X509ChainStatusFlags.RevocationStatusUnknown) continue;
                if (status.Status == X509ChainStatusFlags.OfflineRevocation) continue;
                onlyRevocationUnknown = false;
                break;
            }
            if (onlyRevocationUnknown) { diag += "; accept=onlyRevocationUnknown"; return true; }

            // PartialChain: accept only if the top presented cert is issued by
            // one of our vetted Microsoft roots (chain provably terminates in
            // Microsoft's PKI). Scoped to MSHttpClient (Microsoft hosts only).
            if (rootsLoaded > 0 && rebuilt.ChainElements.Count > 0)
            {
                var top = rebuilt.ChainElements[rebuilt.ChainElements.Count - 1].Certificate;
                foreach (var root in _extraRoots.Value)
                {
                    if (string.Equals(top.Issuer, root.Subject, StringComparison.Ordinal))
                    {
                        using var verifyChain = new X509Chain();
                        verifyChain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
                        verifyChain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
                        verifyChain.ChainPolicy.CustomTrustStore.Add(root);
                        verifyChain.ChainPolicy.ExtraStore.Add(root);
                        if (verifyChain.Build(top)) { diag += "; accept=topIssuedByBundledRoot"; return true; }
                    }
                }
            }
            diag += "; reject=chainUnverified";
            return false;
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
