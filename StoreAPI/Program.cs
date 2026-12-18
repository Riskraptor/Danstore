using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging.Console;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using StoreAPI.Catalog;
using StoreAPI.Hosting;
using StoreAPI.Donations;
using StoreAPI.Feedback;
using StoreLib.Models;
using StoreLib.Services;
using StoreLib.Utilities;

const string ApiVersion = "2.7.0";

var builder = WebApplication.CreateBuilder(args);

// PERF: never advertise the server, and shave a header off every response.
builder.WebHost.ConfigureKestrel(o => o.AddServerHeader = false);

// Error tracking: on only when SENTRY_DSN is set. Unhandled exceptions and
// error-level logs only: no tracing, no request bodies, no personal data.
var sentryDsn = Environment.GetEnvironmentVariable("SENTRY_DSN");
if (!string.IsNullOrWhiteSpace(sentryDsn))
{
    builder.WebHost.UseSentry(o =>
    {
        o.Dsn = sentryDsn;
        o.Release = $"danstore-api@{ApiVersion}";
        o.Environment = builder.Environment.EnvironmentName.ToLowerInvariant();
        o.SendDefaultPii = false;
        o.MaxRequestBodySize = Sentry.Extensibility.RequestSize.None;
        o.TracesSampleRate = 0;
    });
}

// ============================================
// CONFIG (env-driven, never hardcoded)
// ============================================
var apiSecret = Environment.GetEnvironmentVariable("DANSTORE_API_SECRET");
var corsOrigins = (Environment.GetEnvironmentVariable("DANSTORE_CORS_ORIGINS")
                   ?? "https://danstore.kavangi.co.ke,https://danstore-ms.vercel.app,http://localhost:5173")
    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
    .Where(origin => !string.IsNullOrWhiteSpace(origin))
    .Where(origin => Uri.TryCreate(origin, UriKind.Absolute, out var uri))
    .Where(origin =>
    {
        var uri = new Uri(origin);
        // Only allow https:// (except localhost for development)
        return uri.Scheme == Uri.UriSchemeHttps ||
               (uri.Scheme == Uri.UriSchemeHttp && uri.Host == "localhost");
    })
    .Select(origin => origin.TrimEnd('/'))
    .Distinct()
    .ToArray();

var rateLimitPerMinute = int.TryParse(Environment.GetEnvironmentVariable("DANSTORE_RATE_LIMIT_PER_MIN"), out var rl) ? rl : 120;
var cacheEntryLimit = int.TryParse(Environment.GetEnvironmentVariable("DANSTORE_CACHE_ENTRIES"), out var ce) ? ce : 2048;
var skipSecretCheck = string.Equals(
    Environment.GetEnvironmentVariable("DANSTORE_ALLOW_NO_SECRET"), "true",
    StringComparison.OrdinalIgnoreCase);
// When true, upstream error responses include the exception message for
// diagnostics. Off by default so internals never leak to users.
var diagEnabled = string.Equals(
    Environment.GetEnvironmentVariable("DANSTORE_DIAG"), "true",
    StringComparison.OrdinalIgnoreCase);

// ----- Donations (Ko-fi) -----
// Everything the donate page shows comes from these env vars, and every
// payment is confirmed by Ko-fi calling POST /api/donate/kofi/webhook with
// the verification token below. Nothing is self-reported by visitors.
var kofiUsername = KofiLinks.NormalizeUsername(Environment.GetEnvironmentVariable("DANSTORE_KOFI_USERNAME"));
var kofiVerificationToken = Environment.GetEnvironmentVariable("DANSTORE_KOFI_VERIFICATION_TOKEN")?.Trim();
var kofiCurrency = KofiWebhookParser.NormalizeCurrency(Environment.GetEnvironmentVariable("DANSTORE_KOFI_CURRENCY"));
// Owner-only token for operational endpoints (webhook status). Without it
// those endpoints answer 404, exactly like a route that doesn't exist.
var adminToken = Environment.GetEnvironmentVariable("DANSTORE_ADMIN_TOKEN")?.Trim();
// Where the donation ledger lives. On Render, attach a persistent disk and
// point this at its mount path so records survive deploys and restarts.
var donationDataDir = Environment.GetEnvironmentVariable("DANSTORE_DATA_DIR");
if (string.IsNullOrWhiteSpace(donationDataDir))
    donationDataDir = Path.Combine(builder.Environment.ContentRootPath, "data");
if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("DANSTORE_KOFI_USERNAME")) && kofiUsername is null)
{
    Console.Error.WriteLine(
        "[WARN] DANSTORE_KOFI_USERNAME is not a valid Ko-fi username (letters, digits, '_', '.', '-'); donations are disabled.");
}

// ============================================
// STARTUP VALIDATION (fail fast, fail loud)
// ============================================
// In Production we REQUIRE the secret to be set. Skip only in Development
// or with an explicit opt-in flag. Previously the app booted happily and
// then 503'd every request: operators only noticed from the client side.
var isProduction = string.Equals(
    Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT"),
    "Production", StringComparison.OrdinalIgnoreCase);

if (string.IsNullOrEmpty(apiSecret) && !skipSecretCheck)
{
    if (isProduction)
    {
        // Hard fail in production: the deploy should never reach a state
        // where the secret is missing.
        throw new InvalidOperationException(
            "DANSTORE_API_SECRET is not set. Refusing to start in Production. " +
            "Set the env var or DANSTORE_ALLOW_NO_SECRET=true for emergency boot.");
    }
    Console.Error.WriteLine(
        "[WARN] DANSTORE_API_SECRET is not set. All non-health requests will return 503. " +
        "Set DANSTORE_API_SECRET or DANSTORE_ALLOW_NO_SECRET=true.");
}

if (corsOrigins.Length == 0)
{
    throw new InvalidOperationException(
        "DANSTORE_CORS_ORIGINS resolved to an empty list or contains only invalid origins. " +
        "At least one valid HTTPS origin is required (or http://localhost for development).");
}

// ============================================
// STRUCTURED LOGGING
// ============================================
// JSON to stdout in non-Development envs so log aggregators can parse it.
builder.Logging.ClearProviders();
builder.Logging.AddSimpleConsole(o =>
{
    o.SingleLine = true;
    o.TimestampFormat = "yyyy-MM-ddTHH:mm:ss.fffZ ";
    o.UseUtcTimestamp = true;
});
if (!builder.Environment.IsDevelopment())
{
    builder.Logging.AddJsonConsole(o =>
    {
        o.JsonWriterOptions = new System.Text.Json.JsonWriterOptions { Indented = false };
        o.UseUtcTimestamp = true;
        o.TimestampFormat = "yyyy-MM-ddTHH:mm:ss.fffZ";
    });
}

// ============================================
// OPENTELEMETRY
// ============================================
// Trace + metric every HTTP request, every upstream MS Store call, and the
// .NET runtime. The exporter is console by default; flip to OTLP via env
// vars (OTEL_EXPORTER_OTLP_ENDPOINT) for production.
var otelServiceName = Environment.GetEnvironmentVariable("OTEL_SERVICE_NAME") ?? "DanStoreAPI";
// PERF: the console exporter serializes every span/metric to stdout, which
// is measurable overhead per request in production. Only wire it up in
// Development; production exports via OTLP when an endpoint is configured
// (OTEL_EXPORTER_OTLP_ENDPOINT), otherwise instrumentation stays passive.
var otlpEndpoint = Environment.GetEnvironmentVariable("OTEL_EXPORTER_OTLP_ENDPOINT");
var useConsoleExporter = builder.Environment.IsDevelopment();
builder.Services.AddOpenTelemetry()
    .ConfigureResource(r => r
        .AddService(serviceName: otelServiceName, serviceVersion: ApiVersion)
        .AddAttributes(new KeyValuePair<string, object>[]
        {
            new("deployment.environment", Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") ?? "Production"),
        }))
    .WithTracing(t =>
    {
        t.AddSource(StoreLib.Services.MSHttpClient.ActivitySource.Name)
            .AddAspNetCoreInstrumentation()
            .AddHttpClientInstrumentation();
        if (useConsoleExporter) t.AddConsoleExporter();
        if (!string.IsNullOrEmpty(otlpEndpoint)) t.AddOtlpExporter();
    })
    .WithMetrics(m =>
    {
        m.AddAspNetCoreInstrumentation()
            .AddHttpClientInstrumentation()
            .AddRuntimeInstrumentation();
        if (useConsoleExporter) m.AddConsoleExporter();
        if (!string.IsNullOrEmpty(otlpEndpoint)) m.AddOtlpExporter();
    });

// ============================================
// SERVICE CONFIGURATION
// ============================================
builder.Services.AddCors(opt =>
{
    opt.AddDefaultPolicy(policy =>
        policy.WithOrigins(corsOrigins)
              .WithMethods("GET", "POST", "OPTIONS")
              .WithHeaders("Content-Type", "X-DanStore-Secret", "Accept", "Origin")
              .SetPreflightMaxAge(TimeSpan.FromMinutes(10)));
});

builder.Services.AddMemoryCache(o => o.SizeLimit = cacheEntryLimit);

// Verified-donation ledger (see Donations/DonationStore.cs). A singleton so
// the webhook, the public supporters feed and tests all see the same data.
builder.Services.AddSingleton(sp =>
    new DonationStore(donationDataDir, sp.GetRequiredService<ILogger<DonationStore>>()));

// Reports and suggestions become issues in a private GitHub repository (see
// Feedback/ and docs/feedback.md). Tests swap the tracker, the limiter and the
// options through DI.
builder.Services.AddSingleton(FeedbackOptions.FromEnvironment(Environment.GetEnvironmentVariable));
builder.Services.AddSingleton(_ => new FeedbackLimiter(TimeProvider.System));
builder.Services.AddSingleton<IIssueTracker>(sp =>
    new GitHubIssueTracker(new HttpClient(), sp.GetRequiredService<FeedbackOptions>(), TimeProvider.System,
        sp.GetRequiredService<ILogger<GitHubIssueTracker>>()));

// PERF: Brotli + Gzip at the fastest level: JSON payloads compress 5-10x,
// which matters a lot on Render's constrained egress.
builder.Services.AddResponseCompression(o =>
{
    o.EnableForHttps = true;
    o.Providers.Add<Microsoft.AspNetCore.ResponseCompression.BrotliCompressionProvider>();
    o.Providers.Add<Microsoft.AspNetCore.ResponseCompression.GzipCompressionProvider>();
});
builder.Services.Configure<Microsoft.AspNetCore.ResponseCompression.BrotliCompressionProviderOptions>(
    o => o.Level = System.IO.Compression.CompressionLevel.Fastest);
builder.Services.Configure<Microsoft.AspNetCore.ResponseCompression.GzipCompressionProviderOptions>(
    o => o.Level = System.IO.Compression.CompressionLevel.Fastest);

// Wire MSHttpClient.Shared as a singleton AND plug in the host logger so
// the resilience pipeline emits structured logs.
builder.Services.AddSingleton<MSHttpClient>(sp =>
{
    var client = MSHttpClient.Shared;
    client.Logger = sp.GetRequiredService<ILogger<MSHttpClient>>();
    return client;
});

builder.Services.AddSingleton<StorefrontClient>();

// The clock /api/query's wait for trailers runs on; tests bring their own.
builder.Services.TryAddSingleton(TimeProvider.System);

// Keeps the API warm on Render's free plan (see Hosting/KeepAliveService.cs).
var keepAlive = KeepAliveOptions.FromEnvironment(Environment.GetEnvironmentVariable);
builder.Services.AddSingleton(keepAlive);
builder.Services.AddHostedService<KeepAliveService>();

builder.Services.AddProblemDetails();

// Liveness vs readiness: liveness is "process is alive", readiness is
// "I can serve traffic". Render / k8s use these differently.
builder.Services.AddHealthChecks()
    .AddCheck("self", () => HealthCheckResult.Healthy("API process is alive"),
        tags: new[] { "live" });

// Respect X-Forwarded-* from the trusted proxy (Render / Vercel) so that
// rate limiting partitions by real client IP, not the proxy IP.
builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    o.KnownIPNetworks.Clear();
    o.KnownProxies.Clear();
});

// Rate limiting: sliding window per real IP.
builder.Services.AddRateLimiter(options =>
{
    options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
    {
        // Partition by END USER, not by proxy egress IP (see ClientKey).
        var key = ClientKey(context);

        // Health check is unauthenticated AND unmetered.
        if (context.Request.Path.StartsWithSegments("/health"))
        {
            return RateLimitPartition.GetNoLimiter("health");
        }

        // Ko-fi's servers call the webhook directly (never through the Vercel
        // proxy). It authenticates itself with the verification token, so it
        // only needs a generous ceiling against floods, in its own bucket so
        // a burst of real payments can never be starved by page traffic.
        if (context.Request.Path.StartsWithSegments("/api/donate/kofi/webhook"))
        {
            return RateLimitPartition.GetSlidingWindowLimiter("kofi-webhook:" + key, _ => new SlidingWindowRateLimiterOptions
            {
                PermitLimit = 120,
                Window = TimeSpan.FromMinutes(1),
                SegmentsPerWindow = 6,
                QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                QueueLimit = 0,
            });
        }

        // The feedback status check asks GitHub (at most every few minutes,
        // see GitHubIssueTracker.CheckAsync); nobody needs it more than a
        // few times a minute, so it has a small bucket of its own.
        if (context.Request.Path.StartsWithSegments("/api/feedback/status"))
        {
            return RateLimitPartition.GetSlidingWindowLimiter("feedback-status:" + key, _ => new SlidingWindowRateLimiterOptions
            {
                PermitLimit = 10,
                Window = TimeSpan.FromMinutes(1),
                SegmentsPerWindow = 6,
                QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                QueueLimit = 0,
            });
        }

        // Public donation endpoints: the donate page polls the supporters
        // feed every ~10s while a visitor is paying, so allow that comfortably
        // while still capping abuse well below the general limit.
        if (context.Request.Path.StartsWithSegments("/api/donate"))
        {
            return RateLimitPartition.GetSlidingWindowLimiter("donate:" + key, _ => new SlidingWindowRateLimiterOptions
            {
                PermitLimit = 40,
                Window = TimeSpan.FromMinutes(1),
                SegmentsPerWindow = 6,
                QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                QueueLimit = 0,
            });
        }

        return RateLimitPartition.GetSlidingWindowLimiter(key, _ => new SlidingWindowRateLimiterOptions
        {
            PermitLimit = rateLimitPerMinute,
            Window = TimeSpan.FromMinutes(1),
            SegmentsPerWindow = 6,
            QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
            QueueLimit = 0,
        });
    });

    options.OnRejected = async (context, token) =>
    {
        context.HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
        context.HttpContext.Response.Headers["Retry-After"] = "60";
        await context.HttpContext.Response.WriteAsJsonAsync(new
        {
            error = "Too Many Requests",
            message = "Rate limit exceeded. Please wait before making more requests.",
            retryAfter = 60,
        }, token);
    };
});

var app = builder.Build();
var logger = app.Services.GetRequiredService<ILogger<Program>>();
var cache = app.Services.GetRequiredService<IMemoryCache>();
var time = app.Services.GetRequiredService<TimeProvider>();

// ============================================
// SECURITY HEADERS MIDDLEWARE
// ============================================
// Add security headers to all responses to mitigate XSS, clickjacking, etc.
app.Use(async (context, next) =>
{
    // Headers must be queued via OnStarting: once the endpoint writes the
    // response body the headers are frozen, and mutating them after
    // `await next()` throws "response has already started".
    context.Response.OnStarting(() =>
    {
        var headers = context.Response.Headers;

        // Prevent MIME type sniffing
        if (!headers.ContainsKey("X-Content-Type-Options"))
            headers["X-Content-Type-Options"] = "nosniff";

        // Prevent clickjacking
        if (!headers.ContainsKey("X-Frame-Options"))
            headers["X-Frame-Options"] = "DENY";

        // Control referrer information
        if (!headers.ContainsKey("Referrer-Policy"))
            headers["Referrer-Policy"] = "strict-origin-when-cross-origin";

        // Permissions policy (formerly Feature-Policy)
        if (!headers.ContainsKey("Permissions-Policy"))
            headers["Permissions-Policy"] = "geolocation=(), microphone=(), camera=(), payment=()";

        // Content Security Policy: baseline; adjust per application needs
        if (!headers.ContainsKey("Content-Security-Policy"))
            headers["Content-Security-Policy"] = "default-src 'self'; script-src 'self' 'unsafe-inline' 'unsafe-eval'; style-src 'self' 'unsafe-inline'; img-src 'self' data: https:; font-src 'self' https:; connect-src 'self' https:; frame-ancestors 'none'; form-action 'self'; base-uri 'self'";

        // Strict Transport Security (HSTS) - only for HTTPS
        if (context.Request.IsHttps && !headers.ContainsKey("Strict-Transport-Security"))
            headers["Strict-Transport-Security"] = "max-age=31536000; includeSubDomains; preload";

        return Task.CompletedTask;
    });

    await next();
});

// In-flight request coalescing: identical concurrent requests share one task
// instead of fanning out to N upstream calls. The Lazy<Task<T>> entries live
// only as long as the underlying request, then get evicted from the cache.
var inflight = new ConcurrentDictionary<string, Lazy<Task<object>>>();

// ============================================
// DONATION STATE (verified Ko-fi payments, persisted)
// ============================================
// Resolving the singleton here (rather than lazily on first request) makes
// the ledger load, and any "data dir not writable" warning, happen at
// startup where operators actually see it.
var donations = app.Services.GetRequiredService<DonationStore>();

// ============================================
// PIPELINE
// ============================================
// Order matters here. CORS MUST run before auth, and auth MUST skip OPTIONS
// preflight, otherwise the browser preflight for POST /api/packages/batch
// gets 403'd before CORS can answer, and the actual POST is blocked.
app.UseForwardedHeaders();

app.UseCors();
app.UseResponseCompression();

// Shared-secret middleware (constant-time compare).
app.Use(async (context, next) =>
{
    var path = context.Request.Path;

    // Health probes never require auth.
    if (path.StartsWithSegments("/health"))
    {
        await next();
        return;
    }

    // Donation endpoints are public by design: the config and supporters
    // feed are read-only, and the only writer is Ko-fi's webhook, which
    // authenticates itself with the verification token inside its payload
    // (Ko-fi cannot send our shared secret header).
    if (path.StartsWithSegments("/api/donate"))
    {
        await next();
        return;
    }

    // CORS preflight (OPTIONS) is browser-generated and carries no
    // application headers: let it through so UseCors can answer.
    if (HttpMethods.IsOptions(context.Request.Method))
    {
        await next();
        return;
    }

    if (string.IsNullOrEmpty(apiSecret))
    {
        // Fail closed: no secret configured -> deny all traffic except /health.
        // SECURITY: never leak internal config details (env var names) to
        // end users: the real cause is logged server-side at startup and here.
        logger.LogError("Rejecting {Path}: DANSTORE_API_SECRET is not configured", path);
        context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        await context.Response.WriteAsJsonAsync(new
        {
            error = "Service Unavailable",
            message = "The service is temporarily unavailable. Please try again shortly.",
        });
        return;
    }

    if (!context.Request.Headers.TryGetValue("X-DanStore-Secret", out var provided) || provided.Count == 0)
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        await context.Response.WriteAsJsonAsync(new { error = "Forbidden", message = "Missing API secret" });
        return;
    }

    if (!CryptographicEquals(provided.ToString(), apiSecret))
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        await context.Response.WriteAsJsonAsync(new { error = "Forbidden", message = "Invalid API secret" });
        return;
    }

    await next();
});

app.UseRateLimiter();

// ============================================
// HEALTH ENDPOINTS
// ============================================
// Liveness: process is alive. Always 200 unless the process is dying.
// Use this for `livenessProbe` / Render restart decisions.
app.MapHealthChecks("/health/live", new Microsoft.AspNetCore.Diagnostics.HealthChecks.HealthCheckOptions
{
    Predicate = check => check.Tags.Contains("live"),
    ResponseWriter = HealthResponseWriter,
});

// Readiness: process is alive AND we have the basics to serve traffic.
// Currently the only "ready" check is "self": extend with a real
// MS Store ping if you want active dependency checks.
app.MapHealthChecks("/health/ready", new Microsoft.AspNetCore.Diagnostics.HealthChecks.HealthCheckOptions
{
    ResponseWriter = HealthResponseWriter,
});

// Legacy single-endpoint health (kept for backward compatibility with
// any existing uptime monitor pointed at /health).
app.MapGet("/health", () => Results.Json(new
{
    status = "healthy",
    timestamp = DateTime.UtcNow,
    version = ApiVersion,
    environment = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") ?? "Production",
    errorTracking = !string.IsNullOrWhiteSpace(sentryDsn),
    keepAlive = new
    {
        enabled = keepAlive.Enabled,
        intervalMinutes = keepAlive.Interval.TotalMinutes,
        lastSuccessUtc = KeepAliveService.LastSuccessUtc,
    },
}));

// Bump the unauthenticated /health (and /health/*) past the rate limiter:
// we already partition by IP, but a noisy health-checker shouldn't eat the
// per-IP budget for real users. Done by checking the path in the limiter
// already; kept here for documentation.

// ============================================
// HELPERS
// ============================================
// The real end user behind a request. All browser traffic arrives via the
// Vercel proxy from a handful of egress IPs, so partitioning by
// RemoteIpAddress made every user share the same bucket: one busy user
// rate-limited everyone. The proxy attests the real client IP in
// X-DanStore-Client-Ip; trust it only when the request also carries the
// valid shared secret so direct callers can't spoof themselves fresh buckets.
string ClientKey(HttpContext context)
{
    if (!string.IsNullOrEmpty(apiSecret)
        && context.Request.Headers.TryGetValue("X-DanStore-Client-Ip", out var attestedIp)
        && attestedIp.Count > 0
        && context.Request.Headers.TryGetValue("X-DanStore-Secret", out var providedSecret)
        && CryptographicEquals(providedSecret.ToString(), apiSecret))
    {
        return attestedIp.ToString();
    }
    return context.Connection.RemoteIpAddress?.ToString() ?? "anonymous";
}

static bool CryptographicEquals(string a, string b)
{
    if (a is null || b is null) return false;
    if (a.Length != b.Length) return false;
    return System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(
        System.Text.Encoding.UTF8.GetBytes(a),
        System.Text.Encoding.UTF8.GetBytes(b));
}

static async Task HealthResponseWriter(Microsoft.AspNetCore.Http.HttpContext context, HealthReport report)
{
    context.Response.ContentType = "application/json";
    await context.Response.WriteAsJsonAsync(new
    {
        status = report.Status.ToString(),
        totalDuration = report.TotalDuration.TotalMilliseconds,
        checks = report.Entries.Select(e => new
        {
            name = e.Key,
            status = e.Value.Status.ToString(),
            description = e.Value.Description,
            duration = e.Value.Duration.TotalMilliseconds,
            error = e.Value.Exception?.Message,
        }),
        timestamp = DateTime.UtcNow,
        version = ApiVersion,
    });
}

static IResult InvalidId() => Results.BadRequest(new ProblemDetails
{
    Title = "Invalid id",
    Detail = $"ID must be 1-{StoreIds.MaxLength} characters: letters, digits, '.', '-', '_' or a Microsoft Store link.",
});

// The storefront service takes a locale like "en-us".
static string StorefrontLocale(Locale locale) =>
    $"{locale.LanguageAsString}-{locale.MarketAsString}".ToLowerInvariant();

// The Store's chart names, by the names this API exposes.
static string? ChartCollection(string? chart) => chart?.Trim().ToLowerInvariant() switch
{
    null or "" or "top-free" => "TopFree",
    "top-grossing" => "TopGrossing",
    "trending" => "toptrendingvariant",
    _ => null,
};

static string? ChartMediaType(string? media) => media?.Trim().ToLowerInvariant() switch
{
    null or "" or "apps" => "Apps",
    "games" => "Games",
    _ => null,
};

// A storefront card in the shape search results use.
static object ShapeCard(StorefrontCard r) => new
{
    productId = r.ProductId,
    title = r.Title,
    developer = r.Publisher,
    publisher = r.Publisher,
    thumbnail = SizedImage(r.Thumbnail, 160),
    productKind = r.ProductKind,
    description = Truncate(r.Description, 300),
    averageRating = r.AverageRating,
    ratingCount = r.RatingCount,
    price = r.Price,
    displayPrice = r.DisplayPrice,
    categories = r.Categories,
    isWin32 = r.IsWin32,
};

static string? Truncate(string? value, int max) =>
    value is null || value.Length <= max ? value : value[..max].TrimEnd() + "…";

// Store images are served at full resolution (often 1080px+) unless asked
// for a size; a search page of thumbnails is megabytes without this. Both
// Microsoft image services accept w/h parameters.
static string? SizedImage(string? url, int px)
{
    if (string.IsNullOrWhiteSpace(url)) return url;
    var absolute = url.StartsWith("//", StringComparison.Ordinal) ? "https:" + url : url;
    if (!Uri.TryCreate(absolute, UriKind.Absolute, out var uri)) return url;
    var host = uri.Host.ToLowerInvariant();
    if (host != "store-images.s-microsoft.com" && host != "images-eds-ssl.xboxlive.com") return absolute;
    if (System.Web.HttpUtility.ParseQueryString(uri.Query)["w"] is not null) return absolute;
    return absolute + (string.IsNullOrEmpty(uri.Query) ? "?" : "&") + $"w={px}&h={px}";
}

// Ratings: prefer the all-time aggregate over the 7/30-day windows.
static UsageDatum? PickUsage(Product? p)
{
    var usage = p?.MarketProperties?.FirstOrDefault()?.UsageData;
    if (usage is null || usage.Count == 0) return null;
    return usage.FirstOrDefault(u => string.Equals(u.AggregateTimeSpan, "AllTime", StringComparison.OrdinalIgnoreCase))
           ?? usage[0];
}

// A package's file extension as reported by older code paths ("AppxBundle",
// ".msix" ...), normalised; null when the value is not a package extension.
static string? NormalizeExtension(string? raw)
{
    var ext = raw?.Trim().TrimStart('.').ToLowerInvariant();
    return ext is "appx" or "msix" or "appxbundle" or "msixbundle" or "eappx" or "emsix"
        or "eappxbundle" or "emsixbundle" or "xap" ? ext : null;
}

// winget installer types → the file extension the installer is saved with.
static string InstallerExtension(string? installerType) => installerType switch
{
    "msi" or "wix" => "msi",
    "msix" => "msix",
    "appx" => "appx",
    "zip" => "zip",
    _ => "exe",
};

static string SafeFileStem(string name)
{
    var invalid = Path.GetInvalidFileNameChars();
    var cleaned = new string(name.Select(c => invalid.Contains(c) || char.IsWhiteSpace(c) ? '_' : c).ToArray()).Trim('_', '.');
    return cleaned.Length == 0 ? "installer" : cleaned.Length > 60 ? cleaned[..60] : cleaned;
}

// Trailers as the app page and the watch page use them: hls is the link browsers play
// (StorefrontTrailer.Hls). Always a list, empty when there are none.
static List<object> ShapeTrailers(IReadOnlyList<StorefrontTrailer> trailers) => trailers
    .Select(t => (object)new
    {
        title = t.Title,
        image = t.ImageUrl,
        width = t.Width > 0 ? t.Width : (int?)null,
        height = t.Height > 0 ? t.Height : (int?)null,
        hls = t.Hls,
    })
    .ToList();

static object ShapeCatalogProduct(DisplayCatalogModel listing, IReadOnlyList<StorefrontTrailer> trailers)
{
    var p = listing.Product;
    var l = p.LocalizedProperties?.FirstOrDefault();
    var m = p.MarketProperties?.FirstOrDefault();
    var usage = PickUsage(p);
    var sku = p.DisplaySkuAvailabilities?.FirstOrDefault();
    var skuProps = sku?.Sku?.Properties;
    // The catalog lists every published version; describe the newest one.
    var mainPackage = skuProps?.Packages?
        .Where(pk => pk.PackageFamilyName == p.Properties?.PackageFamilyName)
        .OrderByDescending(pk => PackageHelpers.TryParseMoniker(pk.PackageFullName, out _, out var v, out _)
            && Version.TryParse(v, out var parsed) ? parsed : new Version(0, 0))
        .FirstOrDefault() ?? skuProps?.Packages?.FirstOrDefault();
    var price = sku?.Availabilities?.FirstOrDefault(a => a.OrderManagementData?.Price is not null)?.OrderManagementData?.Price;

    var rawImages = l?.Images;
    var images = rawImages?.Select(img => new { purpose = img.ImagePurpose, url = img.Uri, width = img.Width, height = img.Height }).ToList();

    var heroUri = ImageHelpers.GetImageUri(ImagePurpose.SuperHeroArt, listing)?.ToString()
        ?? PickImage(rawImages, "SuperHeroArt", "Hero", "FeaturePromotionalSquareArt", "Poster");
    var logoUri = ImageHelpers.GetImageUri(ImagePurpose.Logo, listing)?.ToString()
        ?? PickImage(rawImages, "Logo", "Tile", "BoxArt", "Icon");
    var posterUri = ImageHelpers.GetImageUri(ImagePurpose.Poster, listing)?.ToString()
        ?? PickImage(rawImages, "Poster", "BoxArt", "Tile");

    ulong minWindows = 0;
    string? platform = null;
    foreach (var dep in mainPackage?.PlatformDependencies ?? new List<PlatformDependency>())
    {
        if (dep.MinVersion > 0 && (minWindows == 0 || (ulong)dep.MinVersion < minWindows))
        {
            minWindows = (ulong)dep.MinVersion;
            platform = dep.PlatformName;
        }
    }

    return new
    {
        found = true,
        // The product's own ID: when the lookup was by package family name
        // or another alternate ID, the input is not a product ID.
        productId = p.ProductId,
        packageFamilyName = p.Properties?.PackageFamilyName,
        title = l?.ProductTitle,
        description = l?.ProductDescription,
        shortDescription = l?.ShortDescription,
        developer = l?.DeveloperName,
        publisher = l?.PublisherName,
        releaseDate = m?.OriginalReleaseDate,
        minimumAge = m?.MinimumUserAge,
        productKind = p.ProductKind,
        rating = usage is { AverageRating: > 0 and <= 5 } ? Math.Round(usage.AverageRating, 1) : (double?)null,
        ratingCount = usage?.RatingCount,
        images,
        heroImage = heroUri,
        logoImage = logoUri,
        posterImage = posterUri,
        hasAddons = p.Properties?.HasAddOns ?? false,
        lastModified = p.LastModifiedDate,
        productType = p.ProductType,
        isMicrosoftProduct = p.IsMicrosoftProduct,
        validationData = p.ValidationData,
        alternateIds = p.AlternateIds?.Select(a => new { type = a.IdType, value = a.Value }).ToList(),
        wuCategoryId = skuProps?.FulfillmentData?.WuCategoryId,
        skuId = sku?.Sku?.SkuId,
        contentId = p.AlternateIds?.FirstOrDefault(a => a.IdType == "ContentId")?.Value,
        category = p.Properties?.Category,
        price = price is null ? null : new { amount = price.ListPrice, currency = price.CurrencyCode },
        architectures = mainPackage?.Architectures ?? new List<string>(),
        capabilities = mainPackage?.Capabilities ?? new List<string>(),
        minWindowsVersion = PackageHelpers.DecodeWindowsVersion(minWindows),
        platform,
        downloadSize = mainPackage?.MaxDownloadSizeInBytes > 0 ? mainPackage.MaxDownloadSizeInBytes : (long?)null,
        installSize = long.TryParse(mainPackage?.MaxInstallSizeInBytes, out var installSize) && installSize > 0 ? installSize : (long?)null,
        currentPackage = mainPackage?.PackageFullName,
        lastUpdated = skuProps?.LastUpdateDate,
        websiteUrl = l?.PublisherWebsiteUri,
        supportUrl = l?.SupportUri,
        backgroundColor = p.Properties?.PdpBackgroundColor,
        trailers = ShapeTrailers(trailers),
        isWin32 = false,
    };
}

static object ShapeStorefrontProduct(StorefrontProduct sp)
{
    var logo = sp.Images.FirstOrDefault(i => i.Purpose == "Logo")?.Url;
    var hero = sp.Images.FirstOrDefault(i => i.Purpose == "SuperHeroArt")?.Url
               ?? sp.Images.FirstOrDefault(i => i.Purpose == "Screenshot")?.Url;
    return new
    {
        found = true,
        productId = sp.ProductId,
        packageFamilyName = (string?)null,
        title = sp.Title,
        description = sp.Description,
        shortDescription = sp.ShortDescription,
        developer = sp.Developer ?? sp.Publisher,
        publisher = sp.Publisher,
        productKind = "Application",
        rating = sp.AverageRating,
        ratingCount = sp.RatingCount,
        images = sp.Images.Select(i => new { purpose = i.Purpose, url = i.Url, width = i.Width, height = i.Height }).ToList(),
        heroImage = hero,
        logoImage = logo,
        posterImage = logo,
        hasAddons = false,
        lastModified = sp.LastUpdatedUtc,
        category = sp.Categories.FirstOrDefault(),
        price = sp.Price is null ? null : new { amount = sp.Price.Value, currency = (string?)null },
        displayPrice = sp.DisplayPrice,
        architectures = sp.Architectures,
        websiteUrl = sp.WebsiteUrl,
        privacyUrl = sp.PrivacyUrl,
        installerType = sp.InstallerType,
        backgroundColor = sp.BackgroundColor,
        trailers = ShapeTrailers(sp.Trailers),
        isWin32 = true,
    };
}

static DCatEndpoint ParseEnvironment(string? envStr) => envStr switch
{
    null or "" or "Production" => DCatEndpoint.Production,
    "Int" => DCatEndpoint.Int,
    "Xbox" => DCatEndpoint.Xbox,
    "XboxInt" => DCatEndpoint.XboxInt,
    "Dev" => DCatEndpoint.Dev,
    "OneP" => DCatEndpoint.OneP,
    "OnePInt" => DCatEndpoint.OnePInt,
    _ => DCatEndpoint.Production,
};

static Locale ParseLocale(string? marketStr, string? langStr)
{
    var market = Market.US;
    var lang = Lang.en;
    if (!string.IsNullOrWhiteSpace(marketStr) && Enum.TryParse<Market>(marketStr, true, out var m))
        market = m;
    if (!string.IsNullOrWhiteSpace(langStr) && Enum.TryParse<Lang>(langStr, true, out var l))
        lang = l;
    return new Locale(market, lang, true);
}

static string? PickImage(IEnumerable<StoreLib.Models.Image>? images, params string[] purposes)
{
    if (images == null) return null;
    var list = images as IList<StoreLib.Models.Image> ?? images.ToList();
    foreach (var purpose in purposes)
    {
        var match = list.FirstOrDefault(i => i.ImagePurpose == purpose);
        if (match != null) return match.Uri;
    }
    return list.FirstOrDefault()?.Uri;
}

// App details (/api/query). Kept short: the package list (/api/packages) is
// fetched fresh far more often, and a longer cache showed an older "current
// version" on the app page than its own packages page listed.
static TimeSpan ProductDetailsTtl() => TimeSpan.FromMinutes(30);

// Kept for the whole of `absolute`, however rarely asked for in between.
static MemoryCacheEntryOptions CacheOptions(TimeSpan absolute) => SharedAnswers.For(absolute);

// Keeps an answer for `ttl`, noting when it stops being kept, so caches in between
// (Vercel's edge) can be told how long they may share it. See Catalog/SharedAnswers.cs.
KeptAnswer Keep(string key, object answer, TimeSpan ttl)
{
    var kept = new KeptAnswer(answer, time.GetUtcNow() + ttl);
    cache.Set(key, kept, SharedAnswers.For(ttl));
    return kept;
}

// A kept answer, sent with how much longer caches in between may keep it.
IResult Shared(KeptAnswer kept) => new SharedUntil(Results.Json(kept.Answer), kept.Until, time);

// Coalesce concurrent identical work into a single task that all callers await.
async Task<T> CoalesceAsync<T>(string key, Func<Task<T>> factory) where T : class
{
    var lazy = inflight.GetOrAdd(key, _ => new Lazy<Task<object>>(async () => (object)(await factory())!));
    try
    {
        return (T)await lazy.Value;
    }
    finally
    {
        inflight.TryRemove(key, out _);
    }
}

// All donation config is env-driven so the owner can change the Ko-fi
// handle, goal and milestones in Render (the backend host) without ever
// touching source. The frontend just calls /api/donate and renders whatever
// the backend exposes: single source of truth.

static List<(decimal Amount, string Title, string Description, string? Icon)> ReadMilestones()
{
    // Up to 6 milestones, each driven by a quartet of env vars:
    //   DANSTORE_MILESTONE_1_AMOUNT=50
    //   DANSTORE_MILESTONE_1_TITLE=Cover monthly hosting
    //   DANSTORE_MILESTONE_1_DESC=Server + Render bill
    //   DANSTORE_MILESTONE_1_ICON=🚀
    // Amounts are in DANSTORE_KOFI_CURRENCY and are measured against the
    // verified total from the Ko-fi webhook.
    var list = new List<(decimal, string, string, string?)>();
    for (int i = 1; i <= 6; i++)
    {
        var amountStr = Environment.GetEnvironmentVariable($"DANSTORE_MILESTONE_{i}_AMOUNT");
        if (string.IsNullOrWhiteSpace(amountStr)
            || !decimal.TryParse(amountStr, NumberStyles.Number, CultureInfo.InvariantCulture, out var amount)
            || amount <= 0)
            continue;
        var title = KofiWebhookParser.SanitizeText(Environment.GetEnvironmentVariable($"DANSTORE_MILESTONE_{i}_TITLE"), 80)
                    ?? $"Milestone {i}";
        var desc = KofiWebhookParser.SanitizeText(Environment.GetEnvironmentVariable($"DANSTORE_MILESTONE_{i}_DESC"), 200) ?? "";
        var icon = KofiWebhookParser.SanitizeText(Environment.GetEnvironmentVariable($"DANSTORE_MILESTONE_{i}_ICON"), 8);
        list.Add((amount, title, desc, icon));
    }
    return list.OrderBy(m => m.Item1).ToList();
}

// Optional fundraising goal shown as a progress bar on the donate page:
//   DANSTORE_DONATION_GOAL_AMOUNT=120
//   DANSTORE_DONATION_GOAL_TITLE=One year of hosting
static (decimal Amount, string Title)? ReadGoal()
{
    var raw = Environment.GetEnvironmentVariable("DANSTORE_DONATION_GOAL_AMOUNT");
    if (string.IsNullOrWhiteSpace(raw)
        || !decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out var amount)
        || amount <= 0)
        return null;
    var title = KofiWebhookParser.SanitizeText(Environment.GetEnvironmentVariable("DANSTORE_DONATION_GOAL_TITLE"), 80)
                ?? "Fundraising goal";
    return (amount, title);
}

// Ko-fi posts `application/x-www-form-urlencoded` with the JSON in a `data`
// field. Accept raw JSON too (handy for curl and for tests), including a
// JSON object that wraps the payload as {"data": "<json string>"}.
static async Task<string?> ReadKofiBodyAsync(HttpRequest request)
{
    if (request.HasFormContentType)
    {
        var form = await request.ReadFormAsync();
        return form.TryGetValue("data", out var data) ? data.ToString() : null;
    }

    using var reader = new StreamReader(request.Body, Encoding.UTF8);
    var raw = await reader.ReadToEndAsync();
    return KofiWebhookParser.UnwrapDataEnvelope(raw);
}

static string HumanizeTimeAgo(DateTime utc)
{
    var diff = DateTime.UtcNow - utc;
    if (diff.TotalSeconds < 60) return "just now";
    if (diff.TotalMinutes < 60) return $"{(int)diff.TotalMinutes}m ago";
    if (diff.TotalHours < 24) return $"{(int)diff.TotalHours}h ago";
    if (diff.TotalDays < 30) return $"{(int)diff.TotalDays}d ago";
    return utc.ToString("yyyy-MM-dd");
}

// ============================================
// ENDPOINTS
// ============================================

// /api/search: relevance-ranked Store search.
// Production desktop searches go to the storefront service: the same ranking
// as the Store app, covering MSIX and Win32 apps with icons, ratings and prices
// in one request. Other environments and device families use DisplayCatalog's
// autosuggest, enriched with one batched lookup instead of a request per hit.
// Parameters are optional in the signatures so a missing one gets the same
// JSON error as a malformed one, instead of ASP.NET's empty 400.
app.MapGet("/api/search", async (StorefrontClient storefront, string? query, string? environment, string? packageFamily,
    string? market, string? lang, string? cursor) =>
{
    var q = Regex.Replace(query ?? "", @"\s+", " ").Trim();
    if (q.Length == 0 || q.Length > 200)
        return Results.BadRequest(new ProblemDetails { Title = "Invalid query", Detail = "Query must be 1-200 characters." });
    if (cursor is { Length: > 4096 })
        return Results.BadRequest(new ProblemDetails { Title = "Invalid cursor" });

    environment ??= "Production";
    packageFamily ??= "Desktop";
    var locale = ParseLocale(market, lang);
    var endpoint = ParseEnvironment(environment);
    if (!Enum.TryParse<DeviceFamily>(packageFamily, true, out var df)) df = DeviceFamily.Desktop;
    var useStorefront = endpoint == DCatEndpoint.Production && df == DeviceFamily.Desktop;
    var cacheKey = $"search2_{q.ToLowerInvariant()}_{endpoint}_{df}_{locale.MarketAsString}_{locale.LanguageAsString}_{cursor}";

    if (cache.TryGetValue(cacheKey, out object? cachedResult))
        return Results.Json(cachedResult);

    return Results.Json(await CoalesceAsync<object>(cacheKey, async () =>
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        if (useStorefront)
        {
            try
            {
                var page = await storefront.SearchAsync(q, locale.MarketAsString, StorefrontLocale(locale), cursor, cts.Token);
                var storefrontResponse = new
                {
                    totalResults = page.Results.Count,
                    results = page.Results.Select(ShapeCard).ToList(),
                    nextCursor = page.NextCursor,
                    source = "storefront",
                };
                cache.Set(cacheKey, (object)storefrontResponse, CacheOptions(TimeSpan.FromMinutes(30)));
                return storefrontResponse;
            }
            catch (Exception ex) when (cursor is null)
            {
                // Fall back to DisplayCatalog so search keeps working if the
                // storefront service is down.
                logger.LogWarning(ex, "Storefront search failed for {Query}; falling back to DisplayCatalog", q);
            }
        }

        var handler = new DisplayCatalogHandler(endpoint, locale);
        var searchResults = await handler.SearchDCATAsync(q, df);
        var hits = searchResults.Results
            .Select(r => r.Products?.FirstOrDefault())
            .Where(p => p != null && !string.IsNullOrEmpty(p.ProductId))
            .Take(50)
            .ToList();

        // One batched lookup for every hit's details, then fall back to the
        // thin autosuggest data for anything the lookup didn't return.
        var details = new Dictionary<string, Product>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var p in await handler.QueryManyAsync(hits.Select(h => h!.ProductId), cts.Token))
                if (!string.IsNullOrEmpty(p.ProductId)) details[p.ProductId] = p;
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Search enrichment failed for {Query}", q);
        }

        var response = new
        {
            totalResults = searchResults.TotalResultCount,
            results = hits.Select(hit =>
            {
                details.TryGetValue(hit!.ProductId, out var p);
                var l = p?.LocalizedProperties?.FirstOrDefault();
                var thinL = hit.LocalizedProperties?.FirstOrDefault();
                var usage = PickUsage(p);
                return new
                {
                    productId = hit.ProductId,
                    title = l?.ProductTitle ?? hit.Title ?? "",
                    developer = l?.DeveloperName ?? thinL?.DeveloperName,
                    publisher = l?.PublisherName ?? thinL?.PublisherName,
                    thumbnail = SizedImage(PickImage(l?.Images, "Logo", "Tile", "BoxArt", "Poster")
                        ?? PickImage(thinL?.Images, "Logo", "Tile", "BoxArt", "Poster", "Hero"), 160),
                    productKind = p?.ProductKind ?? hit.ProductKind,
                    description = Truncate(l?.ShortDescription ?? thinL?.ShortDescription, 300),
                    packageFamilyName = p?.Properties?.PackageFamilyName ?? hit.Properties?.PackageFamilyName,
                    averageRating = usage is { AverageRating: > 0 and <= 5 } ? Math.Round(usage.AverageRating, 1) : (double?)null,
                    ratingCount = usage?.RatingCount,
                    isWin32 = false,
                };
            }).ToList(),
            nextCursor = (string?)null,
            source = "displaycatalog",
        };

        cache.Set(cacheKey, (object)response, CacheOptions(TimeSpan.FromMinutes(30)));
        return response;
    }));
});

// /api/charts: the Store's own charts (top free, top grossing, trending) for
// apps or games, in chart order. They change slowly, so they are cached for
// six hours; the home page and app pages use them for "popular" lists.
app.MapGet("/api/charts", async (StorefrontClient storefront, string? chart, string? media, string? market, string? lang, int? size) =>
{
    var collection = ChartCollection(chart);
    var mediaType = ChartMediaType(media);
    if (collection is null || mediaType is null)
        return Results.BadRequest(new ProblemDetails
        {
            Title = "Invalid chart",
            Detail = "chart must be top-free, top-grossing or trending; media must be apps or games.",
        });

    var locale = ParseLocale(market, lang);
    var take = Math.Clamp(size ?? 24, 1, 100);
    var cacheKey = $"chart_{collection}_{mediaType}_{locale.MarketAsString}_{locale.LanguageAsString}";
    if (!cache.TryGetValue(cacheKey, out List<object>? entries) || entries is null)
    {
        try
        {
            entries = await CoalesceAsync(cacheKey, async () =>
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                var cards = await storefront.GetCollectionAsync(collection, mediaType, locale.MarketAsString, StorefrontLocale(locale), 100, cts.Token);
                var list = cards.Select(ShapeCard).ToList();
                cache.Set(cacheKey, list, CacheOptions(TimeSpan.FromHours(6)));
                return list;
            });
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Chart {Chart}/{Media} failed", collection, mediaType);
            return Results.Json(new { error = "The Microsoft Store charts are unavailable right now." }, statusCode: StatusCodes.Status502BadGateway);
        }
    }

    return Results.Json(new
    {
        chart = chart ?? "top-free",
        media = media ?? "apps",
        totalResults = entries.Count,
        results = entries.Take(take),
    });
});

// /api/sitemap/apps: every app on the Store's charts (apps and games, top
// free, top grossing and trending), each once, for the app-page sitemap.
// Cached for 12 hours; a chart that fails is skipped rather than failing
// the whole list.
app.MapGet("/api/sitemap/apps", async (StorefrontClient storefront) =>
{
    const string cacheKey = "sitemap_apps";
    if (cache.TryGetValue(cacheKey, out object? cachedApps) && cachedApps is not null)
        return Results.Json(cachedApps);

    var response = await CoalesceAsync<object>(cacheKey, async () =>
    {
        var sources = new[] { "TopFree", "TopGrossing", "toptrendingvariant" }
            .SelectMany(c => new[] { "Apps", "Games" }, (c, m) => (Collection: c, Media: m))
            .ToList();
        var lists = await Task.WhenAll(sources.Select(async source =>
        {
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                return await storefront.GetCollectionAsync(source.Collection, source.Media, "US", "en-us", 100, cts.Token);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Sitemap chart {Chart}/{Media} failed", source.Collection, source.Media);
                return (IReadOnlyList<StorefrontCard>)Array.Empty<StorefrontCard>();
            }
        }));

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var apps = lists.SelectMany(l => l)
            .Where(c => seen.Add(c.ProductId))
            .Select(c => new { productId = c.ProductId, title = c.Title, productKind = c.ProductKind })
            .ToList();
        var result = new { generatedAt = DateTime.UtcNow, totalApps = apps.Count, apps };
        // An empty list means every chart failed: retry soon instead of
        // serving an empty sitemap for half a day.
        cache.Set(cacheKey, (object)result, CacheOptions(apps.Count > 0 ? TimeSpan.FromHours(12) : TimeSpan.FromMinutes(5)));
        return result;
    });
    return Results.Json(response);
});

// An app's trailers, from the storefront answer the desktop app reads (never from DisplayCatalog),
// so trailer n is the same video on the app page, on /watch/{id}/{n} and in the app. Null when the
// storefront couldn't be asked, or when no longer wanted (`stop`): the answer then goes without them.
async Task<IReadOnlyList<StorefrontTrailer>?> StorefrontTrailersAsync(StorefrontClient storefront, string productId, Locale locale, CancellationToken stop)
{
    try
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10), time);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(stop, limit.Token);
        var sp = await storefront.GetProductAsync(productId, locale.MarketAsString, StorefrontLocale(locale), cts.Token);
        return sp?.Trailers ?? [];
    }
    catch (OperationCanceledException) when (stop.IsCancellationRequested)
    {
        return null;
    }
    catch (Exception ex)
    {
        logger.LogWarning(ex, "Storefront trailer lookup failed for {Id}", productId);
        return null;
    }
}

// How much longer than DisplayCatalog an /api/query answer waits for its trailers. App pages are
// rendered from this answer before anything is sent, so a slow storefront mustn't hold it up.
static TimeSpan TrailerWait() => TimeSpan.FromSeconds(1.5);

// An answer whose trailers aren't known (still being looked up, or the lookup failed) is kept only
// this long, and never by caches in between: a look a little later can then find them.
static TimeSpan WithoutTrailersTtl() => TimeSpan.FromMinutes(2);

// True when `task` finishes within `wait`, on the app's clock.
async Task<bool> FinishesWithin(Task task, TimeSpan wait)
{
    if (task.IsCompleted) return true;
    using var stopWaiting = new CancellationTokenSource();
    var first = await Task.WhenAny(task, Task.Delay(wait, time, stopWaiting.Token));
    stopWaiting.Cancel();
    return first == task;
}

// /api/query: product details by id/type.
app.MapGet("/api/query", async (StorefrontClient storefront, MSHttpClient http, string? id, string? type, string? environment, string? market, string? lang) =>
{
    var idType = StoreIds.ParseType(type);
    if (!StoreIds.TryNormalize(id, idType, out var cleanId))
        return InvalidId();

    var endpoint = ParseEnvironment(environment);
    var envName = environment ?? "Production";
    var locale = ParseLocale(market, lang);
    var cacheKey = $"query2_{cleanId}_{idType}_{endpoint}_{locale.MarketAsString}_{locale.LanguageAsString}";

    if (cache.TryGetValue(cacheKey, out object? cachedResult))
        return cachedResult switch
        {
            WithoutTrailers pending => new NoStore(Results.Json(pending.Answer)),
            KeptAnswer kept => Shared(kept),
            _ => Results.Json(cachedResult),
        };

    return await CoalesceAsync<IResult>(cacheKey, async () =>
    {
        // Win32 (XP...) apps are not in DisplayCatalog; the storefront has them.
        if (idType == IdentiferType.ProductID && StoreIds.IsWin32ProductId(cleanId))
        {
            StorefrontProduct? sp;
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                sp = await storefront.GetProductAsync(cleanId, locale.MarketAsString, StorefrontLocale(locale), cts.Token);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Storefront product lookup failed for {Id}", cleanId);
                return Results.Json(new { error = "Failed to query the Microsoft Store.", productId = cleanId }, statusCode: StatusCodes.Status502BadGateway);
            }
            if (sp is null)
                return Results.Json(new { found = false, error = "Product not found.", productId = cleanId }, statusCode: StatusCodes.Status404NotFound);

            return Shared(Keep(cacheKey, ShapeStorefrontProduct(sp), ProductDetailsTtl()));
        }

        // Asked alongside the catalog. The storefront only has production listings. Stopped
        // when the catalog has nothing to show them with; otherwise it runs to its end, even
        // after the answer has gone without it (see below).
        var stopTrailers = new CancellationTokenSource();
        var trailersTask = idType == IdentiferType.ProductID && endpoint == DCatEndpoint.Production
            ? StorefrontTrailersAsync(storefront, cleanId, locale, stopTrailers.Token)
            : null;
        var handler = new DisplayCatalogHandler(endpoint, locale, http);
        try
        {
            await handler.QueryDCATAsync(cleanId, idType);
        }
        catch (Exception ex)
        {
            stopTrailers.Cancel();
            logger.LogWarning(ex, "Query failed for {Id} in {Env}", cleanId, envName);
            return Results.Json(new
            {
                error = $"Failed to query {envName} environment.",
                environment = envName,
                productId = cleanId,
                idType = type ?? "ProductId",
            }, statusCode: StatusCodes.Status502BadGateway);
        }

        if (!handler.IsFound || handler.ProductListing?.Product is null)
        {
            stopTrailers.Cancel();
            return Results.Json(new
            {
                found = false,
                error = $"Product not found in {envName}.",
                environment = envName,
                productId = cleanId,
                idType = type ?? "ProductId",
            }, statusCode: StatusCodes.Status404NotFound);
        }

        var listing = handler.ProductListing;
        // Looked up by another kind of ID (a package family name, say): the product ID is known now.
        if (trailersTask is null && endpoint == DCatEndpoint.Production && listing.Product.ProductId is { Length: > 0 } productId)
            trailersTask = StorefrontTrailersAsync(storefront, productId, locale, stopTrailers.Token);
        if (trailersTask is null)
        {
            return Shared(Keep(cacheKey, ShapeCatalogProduct(listing, []), ProductDetailsTtl()));
        }

        if (!await FinishesWithin(trailersTask, TrailerWait()))
        {
            // Answered now without them; when they come, the whole answer takes this one's place.
            var early = ShapeCatalogProduct(listing, []);
            cache.Set(cacheKey, new WithoutTrailers(early), CacheOptions(WithoutTrailersTtl()));
            _ = trailersTask.ContinueWith(done =>
            {
                if (done.IsCompletedSuccessfully && done.Result is { } late)
                    Keep(cacheKey, ShapeCatalogProduct(listing, late), ProductDetailsTtl());
            }, TaskScheduler.Default);
            return new NoStore(Results.Json(early));
        }

        var trailers = await trailersTask;
        var response = ShapeCatalogProduct(listing, trailers ?? []);
        if (trailers is null)
        {
            cache.Set(cacheKey, new WithoutTrailers(response), CacheOptions(WithoutTrailersTtl()));
            return new NoStore(Results.Json(response));
        }
        return Shared(Keep(cacheKey, response, ProductDetailsTtl()));
    });
});

// /api/packages: downloadable packages.
app.MapGet("/api/packages", async (HttpContext httpCtx, StorefrontClient storefront, string? id, string? type, string? environment, string? market, string? lang) =>
{
    // Inline FE3 handshake diagnostic: /api/packages?id=diag&diag=cookie.
    // Piggybacks on this always-routable path (a dedicated /api/diag/* path
    // 404'd at the Vercel edge). Returns the exact FE3 GetCookie outcome -
    // TLS chain status, upstream status: so packages failures are precisely
    // diagnosable. Protected by the same shared-secret middleware as the rest.
    if (string.Equals(httpCtx.Request.Query["diag"], "cookie", StringComparison.OrdinalIgnoreCase))
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            var cookie = await StoreLib.Services.FE3Handler.GetCookieAsync();
            sw.Stop();
            return Results.Json(new { ok = true, step = "GetCookie", elapsedMs = sw.ElapsedMilliseconds, cookieLength = cookie?.Length ?? 0, version = ApiVersion });
        }
        catch (Exception dex)
        {
            sw.Stop();
            var baseEx = dex.GetBaseException();
            return Results.Json(new
            {
                ok = false,
                step = "GetCookie",
                elapsedMs = sw.ElapsedMilliseconds,
                reason = baseEx.GetType().FullName,
                message = baseEx.Message,
                inner = dex.InnerException?.GetType().FullName,
                innerMessage = dex.InnerException?.Message,
                // Exact TLS validation snapshot from inside the cert callback:
                // roots loaded, chain status flags, cert subjects/issuers.
                tls = StoreLib.Services.MSHttpClient.LastHandshakeDiagnostic,
                version = ApiVersion,
            }, statusCode: StatusCodes.Status502BadGateway);
        }
    }

    var idType = StoreIds.ParseType(type);
    if (!StoreIds.TryNormalize(id, idType, out var cleanId))
        return InvalidId();
    var endpoint = ParseEnvironment(environment);
    var envName = environment ?? "Production";
    var locale = ParseLocale(market, lang);
    var cacheKey = $"packages2_{cleanId}_{idType}_{endpoint}_{locale.MarketAsString}_{locale.LanguageAsString}";

    // Shared only as long as the backend keeps it: until every link still has time to be clicked.
    if (cache.TryGetValue(cacheKey, out object? cachedResult))
        return cachedResult is KeptAnswer kept ? Shared(kept) : Results.Json(cachedResult);

    return await CoalesceAsync<IResult>(cacheKey, async () =>
    {
        if (idType == IdentiferType.ProductID && StoreIds.IsWin32ProductId(cleanId))
            return await Win32PackagesAsync(storefront, cleanId, locale, cacheKey);

        try
        {
            var handler = new DisplayCatalogHandler(endpoint, locale);
            await handler.QueryDCATAsync(cleanId, idType);

            if (!handler.IsFound || handler.ProductListing?.Product == null)
            {
                return Results.Json(new
                {
                    error = true,
                    message = $"Product not found in {envName}.",
                    environment = envName,
                    productId = cleanId,
                }, statusCode: StatusCodes.Status404NotFound);
            }

            var product = handler.ProductListing.Product;
            var pkgs = await handler.GetPackagesForProductAsync();
            if (pkgs == null || pkgs.Count == 0)
            {
                return Results.Json(new
                {
                    error = true,
                    message = $"No downloadable packages for this product in {envName}.",
                    environment = envName,
                    productId = product.ProductId ?? cleanId,
                }, statusCode: StatusCodes.Status404NotFound);
            }

            var title = product.LocalizedProperties?.FirstOrDefault()?.ProductTitle
                     ?? product.Title
                     ?? "Unknown Product";
            var familyName = product.Properties?.PackageFamilyName;
            var now = DateTime.UtcNow;
            var linksExpireAt = PackageLinkPolicy.EarliestExpiry(pkgs.Select(p => p.LinkExpiresUtc));

            var response = new
            {
                productId = product.ProductId ?? cleanId,
                name = title,
                packageFamilyName = familyName,
                // Identity name of the app itself ("Microsoft.WindowsTerminal"),
                // so the UI can tell the app from its dependencies.
                mainPackageName = familyName is { } pfn && pfn.LastIndexOf('_') is var cut and > 0 ? pfn[..cut] : null,
                logoImage = SizedImage(ImageHelpers.GetImageUri(ImagePurpose.Logo, handler.ProductListing)?.ToString()
                    ?? PickImage(product.LocalizedProperties?.FirstOrDefault()?.Images, "Logo", "Tile", "BoxArt"), 128),
                source = "windowsupdate",
                generatedAt = now,
                linksExpireAt,
                totalPackages = pkgs.Count,
                packages = pkgs.Select(p =>
                {
                    PackageHelpers.TryParseMoniker(p.PackageMoniker, out var identity, out var version, out var arch);
                    var extension = p.FileExtension ?? NormalizeExtension(p.RawPackageType);
                    return new
                    {
                        name = p.PackageIdentityName ?? identity ?? p.PackageMoniker ?? "Unknown",
                        // What the file should be saved as: the CDN serves it
                        // under a GUID, so the moniker is the meaningful name.
                        fileName = p.PackageMoniker is null ? "" : extension is null ? p.PackageMoniker : $"{p.PackageMoniker}.{extension}",
                        type = extension ?? p.RawPackageType ?? p.PackageType.ToString(),
                        architecture = arch ?? PackageHelpers.ArchitectureFromMoniker(p.PackageMoniker),
                        url = p.PackageUri?.ToString() ?? "",
                        updateId = p.UpdateId ?? "",
                        revisionNumber = p.RevisionNumber,
                        resourceId = p.ResourceId ?? "",
                        version = p.Version?.ToString() ?? version ?? "",
                        size = p.SizeInBytes,
                        digest = p.FileDigest ?? "",
                        digestAlgorithm = p.DigestAlgorithm,
                        digestHex = PackageHelpers.DigestToHex(p.FileDigest),
                        modified = p.ModifiedUtc,
                        isFramework = p.IsFramework,
                        isBundle = p.IsBundle,
                        bundledArchitectures = p.BundledArchitectures ?? Array.Empty<string>(),
                        minWindowsVersion = p.MinWindowsVersion,
                        expiresAt = p.LinkExpiresUtc,
                    };
                }).ToList(),
            };

            // Cache only while every link still has time left to be clicked.
            if (PackageLinkPolicy.CacheDuration(linksExpireAt, now) is { } ttl)
                return Shared(Keep(cacheKey, response, ttl));
            return Results.Json(response);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Packages fetch failed for {Id} in {Env}", cleanId, envName);
            return Results.Json(new
            {
                error = true,
                message = $"Error fetching packages from {envName}. Please try again or use a different environment.",
                // Machine-readable failure class (exception type only, no
                // internals) so operators can diagnose from the client side:
                // HttpRequestException = upstream rejected/unreachable,
                // XmlException = upstream returned non-XML,
                // TimeoutRejectedException = upstream too slow,
                // BrokenCircuitException = circuit breaker open,
                // AuthenticationException = TLS handshake failure.
                reason = ex.GetBaseException().GetType().Name,
                // Full exception detail only when DANSTORE_DIAG=true. TLS chain
                // errors ("PartialChain", "RevocationStatusUnknown", …) are
                // generic and safe, but keep them behind a flag by default.
                detail = diagEnabled ? ex.GetBaseException().Message : null,
                environment = envName,
                productId = cleanId,
            }, statusCode: StatusCodes.Status502BadGateway);
        }
    });
});

// Win32 (XP...) Store apps ship as the publisher's installer, not an MSIX
// package. Their winget manifest lists the installers, mirrored on
// Microsoft's CDN with a SHA-256 for each.
async Task<IResult> Win32PackagesAsync(StorefrontClient storefront, string productId, Locale locale, string cacheKey)
{
    Win32Manifest? manifest;
    StorefrontProduct? product = null;
    try
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var manifestTask = storefront.GetManifestAsync(productId, locale.MarketAsString, StorefrontLocale(locale), cts.Token);
        var productTask = storefront.GetProductAsync(productId, locale.MarketAsString, StorefrontLocale(locale), cts.Token);
        manifest = await manifestTask;
        try { product = await productTask; }
        catch (Exception ex) { logger.LogDebug(ex, "Storefront product lookup failed for {Id}", productId); }
    }
    catch (Exception ex)
    {
        logger.LogWarning(ex, "Installer manifest lookup failed for {Id}", productId);
        return Results.Json(new
        {
            error = true,
            message = "Error fetching installers from the Microsoft Store. Please try again.",
            reason = ex.GetBaseException().GetType().Name,
            productId,
        }, statusCode: StatusCodes.Status502BadGateway);
    }

    if (manifest is null || manifest.Installers.Count == 0)
    {
        return Results.Json(new
        {
            error = true,
            message = manifest is { ProhibitedCount: > 0 }
                ? "The publisher does not allow direct downloads of this app. Install it from the Microsoft Store."
                : "No downloadable installers are listed for this app.",
            downloadProhibited = manifest is { ProhibitedCount: > 0 },
            productId,
        }, statusCode: StatusCodes.Status404NotFound);
    }

    var name = product?.Title ?? manifest.Name ?? productId;
    var response = new
    {
        productId,
        name,
        packageFamilyName = (string?)null,
        mainPackageName = name,
        logoImage = SizedImage(product?.Images.FirstOrDefault(i => i.Purpose == "Logo")?.Url, 128),
        source = "storefront",
        generatedAt = DateTime.UtcNow,
        linksExpireAt = (DateTime?)null,
        totalPackages = manifest.Installers.Count,
        packages = manifest.Installers.Select(i =>
        {
            var extension = InstallerExtension(i.InstallerType);
            var arch = i.Architecture ?? "neutral";
            return new
            {
                name,
                fileName = $"{SafeFileStem(name)}_{manifest.Version ?? "latest"}_{arch}{(i.Locale is null ? "" : "_" + i.Locale)}.{extension}",
                type = extension,
                architecture = arch,
                url = i.Url,
                updateId = "",
                revisionNumber = (string?)null,
                resourceId = "",
                version = manifest.Version ?? "",
                size = 0L,
                digest = i.Sha256 ?? "",
                digestAlgorithm = i.Sha256 is null ? null : "SHA256",
                digestHex = i.Sha256,
                modified = (DateTime?)null,
                isFramework = false,
                isBundle = false,
                bundledArchitectures = Array.Empty<string>(),
                minWindowsVersion = (string?)null,
                expiresAt = (DateTime?)null,
                installerType = i.InstallerType,
                scope = i.Scope,
                locale = i.Locale,
                silentSwitch = i.SilentSwitch,
            };
        }).ToList(),
    };
    // Installer URLs are content-addressed CDN paths without a signed expiry.
    return Shared(Keep(cacheKey, response, TimeSpan.FromHours(1)));
}

// /api/addons: DLC list.
app.MapGet("/api/addons", async (MSHttpClient http, string? id, string? type, string? environment, string? market, string? lang) =>
{
    var idType = StoreIds.ParseType(type);
    if (!StoreIds.TryNormalize(id, idType, out var cleanId))
        return InvalidId();
    var endpoint = ParseEnvironment(environment);
    var locale = ParseLocale(market, lang);
    var cacheKey = $"addons2_{cleanId}_{idType}_{endpoint}_{locale.MarketAsString}_{locale.LanguageAsString}";

    if (cache.TryGetValue(cacheKey, out object? cachedResult))
        return cachedResult is KeptAnswer kept ? Shared(kept) : Results.Json(cachedResult);

    return await CoalesceAsync<IResult>(cacheKey, async () =>
    {
        try
        {
            var handler = new DisplayCatalogHandler(endpoint, locale, http);
            await handler.QueryDCATAsync(cleanId, idType);
            if (!handler.IsFound) return Results.NotFound();

            var addons = await handler.GetAddonsForProductAsync();
            var response = new
            {
                productId = handler.ProductListing?.Product?.ProductId ?? cleanId,
                totalAddons = addons.Count,
                addons = addons.Select(a => new
                {
                    productId = a.ProductID,
                    title = a.DisplayName,
                    type = a.ProductType.ToString(),
                }).ToList(),
            };

            return Shared(Keep(cacheKey, response, TimeSpan.FromHours(2)));
        }
        catch (Exception ex)
        {
            // An empty list stands in for one that couldn't be fetched: never kept or shared.
            logger.LogDebug(ex, "Addons fetch failed for {Id}", cleanId);
            return Results.Json(new { productId = cleanId, totalAddons = 0, addons = Array.Empty<object>() });
        }
    });
});

// /api/diag/fe3: protected by the shared-secret middleware (only the proxy
// can reach it, never end users). Runs the exact FE3 handshake that powers
// /api/packages and returns the precise failure: TLS chain status, upstream
// HTTP status, etc.: so packages problems are diagnosable without guessing.
app.MapGet("/api/diag/fe3", async () =>
{
    var sw = System.Diagnostics.Stopwatch.StartNew();
    try
    {
        var cookie = await StoreLib.Services.FE3Handler.GetCookieAsync();
        sw.Stop();
        return Results.Json(new
        {
            ok = true,
            step = "GetCookie",
            elapsedMs = sw.ElapsedMilliseconds,
            cookieLength = cookie?.Length ?? 0,
            version = ApiVersion,
        });
    }
    catch (Exception ex)
    {
        sw.Stop();
        var baseEx = ex.GetBaseException();
        return Results.Json(new
        {
            ok = false,
            step = "GetCookie",
            elapsedMs = sw.ElapsedMilliseconds,
            reason = baseEx.GetType().FullName,
            message = baseEx.Message,
            inner = ex.InnerException?.GetType().FullName,
            version = ApiVersion,
        }, statusCode: StatusCodes.Status502BadGateway);
    }
});

// /api/convert: id ↔ id conversions.
app.MapGet("/api/convert", async (StorefrontClient storefront, MSHttpClient http, string? id, string? type) =>
{
    var idType = StoreIds.ParseType(type);
    if (!StoreIds.TryNormalize(id, idType, out var cleanId))
        return InvalidId();

    // An app's IDs hardly ever change, so a conversion is kept as long as add-on lists are.
    var cacheKey = $"convert_{cleanId}_{idType}";
    var convertTtl = TimeSpan.FromHours(2);
    if (cache.TryGetValue(cacheKey, out KeptAnswer? keptConversion) && keptConversion is not null)
        return Shared(keptConversion);

    try
    {
        if (idType == IdentiferType.ProductID && StoreIds.IsWin32ProductId(cleanId))
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var sp = await storefront.GetProductAsync(cleanId, "US", "en-us", cts.Token);
            if (sp is null) return Results.NotFound(new { error = "Product not found" });
            // Win32 apps have no package family or Windows Update category.
            return Shared(Keep(cacheKey, new
            {
                productId = sp.ProductId,
                packageFamilyName = (string?)null,
                title = sp.Title,
                productKind = "Application",
                legacyId = (string?)null,
                alternateIds = Array.Empty<object>(),
                wuCategoryId = (string?)null,
                isWin32 = true,
            }, convertTtl));
        }

        // What DisplayCatalogHandler.ProductionConfig() makes, through the host's client.
        var handler = new DisplayCatalogHandler(DCatEndpoint.Production, new Locale(Market.US, Lang.en, true), http);
        await handler.QueryDCATAsync(cleanId, idType);

        if (!handler.IsFound || handler.ProductListing?.Product == null)
            return Results.NotFound(new { error = "Product not found" });

        var product = handler.ProductListing.Product;
        return Shared(Keep(cacheKey, new
        {
            productId = product.ProductId,
            packageFamilyName = product.Properties?.PackageFamilyName,
            title = product.LocalizedProperties?.FirstOrDefault()?.ProductTitle,
            productKind = product.ProductKind,
            legacyId = product.AlternateIds?.FirstOrDefault(a => a.IdType == "LegacyProductId")?.Value,
            alternateIds = product.AlternateIds?.Select(a => new { type = a.IdType, value = a.Value }).ToList(),
            wuCategoryId = product.DisplaySkuAvailabilities?.FirstOrDefault()?.Sku?.Properties?.FulfillmentData?.WuCategoryId,
            isWin32 = false,
        }, convertTtl));
    }
    catch (Exception ex)
    {
        logger.LogError(ex, "Convert failed for {Id}", cleanId);
        // Don't leak ex.Message to the client.
        return Results.Problem(title: "Convert failed", detail: "Internal error converting identifier.", statusCode: 500);
    }
});

// /api/packages/batch: up to 10 products at once.
app.MapPost("/api/packages/batch", async (HttpContext context) =>
{
    try
    {
        var body = await context.Request.ReadFromJsonAsync<BatchRequest>();
        if (body?.Ids == null || body.Ids.Length == 0)
            return Results.BadRequest(new { error = "No IDs provided", message = "Please provide an array of product IDs" });
        if (body.Ids.Length > 10)
            return Results.BadRequest(new { error = "Too many IDs", message = "Maximum 10 products per batch request" });
        
        // Security: Validate each ID in the batch
        var validatedIds = new List<string>();
        foreach (var id in body.Ids)
        {
            if (!StoreIds.TryNormalize(id, IdentiferType.ProductID, out var cleanId))
                return Results.BadRequest(new { 
                    error = "Invalid ID", 
                    message = "Each ID must be 1-100 characters and contain valid characters." 
                });
            validatedIds.Add(cleanId);
        }

        var environment = body.Environment ?? "Production";
        var endpoint = ParseEnvironment(environment);
        var locale = ParseLocale(body.Market, body.Lang);

        var results = new object?[validatedIds.Count];
        var errors = new ConcurrentBag<object>();

        await Parallel.ForEachAsync(
            validatedIds.Select((id, i) => (id, i)),
            new ParallelOptions { MaxDegreeOfParallelism = 4 },
            async (entry, ct) =>
            {
                try
                {
                    // Already validated, just use the clean ID
                    var cleanId = entry.id;
                    var handler = new DisplayCatalogHandler(endpoint, locale);
                    await handler.QueryDCATAsync(cleanId);

                    if (!handler.IsFound || handler.ProductListing?.Product == null)
                    {
                        errors.Add(new { productId = cleanId, error = "Product not found" });
                        return;
                    }

                    var pkgs = await handler.GetPackagesForProductAsync();
                    var title = handler.ProductListing?.Product?.LocalizedProperties?.FirstOrDefault()?.ProductTitle ?? "Unknown";

                    results[entry.i] = new
                    {
                        productId = cleanId,
                        name = title,
                        totalPackages = pkgs?.Count ?? 0,
                        packages = pkgs?.Select(p => new
                        {
                            name = !string.IsNullOrEmpty(p.PackageMoniker) && p.PackageMoniker.Contains('_')
                                ? p.PackageMoniker.Split('_')[0]
                                : (p.PackageMoniker ?? "Unknown"),
                            type = p.RawPackageType ?? p.PackageType.ToString(),
                            architecture = PackageHelpers.ArchitectureFromMoniker(p.PackageMoniker),
                            url = p.PackageUri?.ToString() ?? "",
                            size = p.SizeInBytes,
                            version = p.Version?.ToString() ?? "",
                        }).ToList(),
                    };
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "Batch entry failed for {Id}", entry.id);
                    errors.Add(new { productId = entry.id, error = "Failed to fetch packages" });
                }
            });

        return Results.Json(new
        {
            success = true,
            environment,
            totalProducts = results.Count(x => x != null),
            totalErrors = errors.Count,
            products = results.Where(x => x != null).ToList(),
            errors = errors.ToList(),
        });
    }
    catch (Exception ex)
    {
        logger.LogError(ex, "Batch endpoint failed");
        return Results.Problem(title: "Batch failed", detail: "Internal error.", statusCode: 500);
    }
});

// ============================================
// DONATION ENDPOINTS (Ko-fi: public, no shared secret)
// ============================================
// Payments happen on ko-fi.com. DanStore never touches card details; it
// only learns about a payment when Ko-fi calls the webhook below with the
// verification token. The public endpoints are read-only views over that
// verified ledger: nothing on this page is self-reported by visitors.

// /api/donate: everything the frontend needs to render the donate page.
// All values come from env vars (single source of truth).
app.MapGet("/api/donate", (HttpContext ctx) =>
{
    // The config only changes when env vars change (i.e. on redeploy), so
    // cache the computed payload and let CDNs cache it too. This keeps the
    // donate page instant and resilient to backend cold starts.
    ctx.Response.Headers.CacheControl = "public, max-age=60, s-maxage=300, stale-while-revalidate=86400";
    if (cache.TryGetValue("donate_config", out object? cachedDonateConfig) && cachedDonateConfig is not null)
        return Results.Json(cachedDonateConfig);

    var milestones = ReadMilestones().Select(m => new
    {
        amount = m.Amount,
        title = m.Title,
        description = m.Description,
        icon = m.Icon,
    }).ToList();
    var goal = ReadGoal();

    var donateConfig = new
    {
        enabled = kofiUsername is not null,
        provider = "kofi",
        kofi = kofiUsername is null ? null : new
        {
            username = kofiUsername,
            url = KofiLinks.ProfileUrl(kofiUsername),
            embedUrl = KofiLinks.EmbedUrl(kofiUsername),
            buttonImageUrl = KofiLinks.ButtonImageUrl,
        },
        currency = kofiCurrency,
        // True when the webhook can confirm payments, so the frontend knows
        // whether to wait for a live "thank you" or just link out.
        liveConfirmation = kofiUsername is not null && !string.IsNullOrEmpty(kofiVerificationToken),
        goal = goal is null ? null : new { amount = goal.Value.Amount, title = goal.Value.Title },
        milestones,
        customMessage = KofiWebhookParser.SanitizeText(Environment.GetEnvironmentVariable("DANSTORE_DONATION_MESSAGE"), 280),
    };
    cache.Set("donate_config", (object)donateConfig, CacheOptions(TimeSpan.FromSeconds(60)));
    return Results.Json(donateConfig);
});

// /api/donate/supporters: verified totals, goal progress and the public
// supporter wall. `since` (ISO-8601) additionally reports payments the
// webhook accepted after that instant, which is how the donate page shows
// a real "thank you" the moment Ko-fi confirms a payment.
app.MapGet("/api/donate/supporters", (HttpContext ctx, string? since, int? limit) =>
{
    ctx.Response.Headers.CacheControl = "public, max-age=5, s-maxage=5, stale-while-revalidate=30";

    var take = Math.Clamp(limit ?? 12, 1, 50);
    DateTime? sinceUtc = null;
    if (!string.IsNullOrWhiteSpace(since))
    {
        if (!DateTimeOffset.TryParse(since, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed))
            return Results.BadRequest(new { error = "Invalid 'since' timestamp; use ISO-8601." });
        sinceUtc = parsed.UtcDateTime;
    }

    var totals = donations.Totals();
    var primary = totals.ByCurrency.FirstOrDefault(c => c.Currency == kofiCurrency);
    var raised = primary?.Amount ?? 0m;
    var goal = ReadGoal();

    object Shape(DonationRecord r, bool revealName) => new
    {
        name = revealName ? r.FromName : "A supporter",
        amount = r.Amount,
        currency = r.Currency,
        message = revealName ? r.Message : null,
        type = r.Type.ToString(),
        tierName = revealName ? r.TierName : null,
        isSubscription = r.IsSubscription,
        isFirstSubscriptionPayment = r.IsFirstSubscriptionPayment,
        atUtc = r.ReceivedAtUtc,
        timeAgo = HumanizeTimeAgo(r.ReceivedAtUtc),
    };

    var recent = donations.Recent(take, publicOnly: true).Select(r => Shape(r, true)).ToList();

    object? newSince = null;
    if (sinceUtc.HasValue)
    {
        // Payments that landed after the visitor opened the page. Names and
        // messages are only revealed when the supporter opted in to being
        // public: a private tip still triggers the thank-you, anonymously.
        var entries = donations.Recent(5, publicOnly: false, sinceUtc)
            .Select(r => Shape(r, r.IsPublic))
            .ToList();
        newSince = new { count = donations.CountSince(sinceUtc.Value), entries };
    }

    return Results.Json(new
    {
        serverTimeUtc = DateTime.UtcNow,
        currency = kofiCurrency,
        liveConfirmation = kofiUsername is not null && !string.IsNullOrEmpty(kofiVerificationToken),
        totals = new
        {
            count = totals.Count,
            supporterCount = totals.SupporterCount,
            subscriptionCount = totals.SubscriptionCount,
            raised,
            byCurrency = totals.ByCurrency.Select(c => new { c.Currency, c.Amount, c.Count }).ToList(),
            firstAtUtc = totals.FirstAtUtc,
            latestAtUtc = totals.LatestAtUtc,
        },
        goal = goal is null ? null : new
        {
            amount = goal.Value.Amount,
            title = goal.Value.Title,
            raised,
            percent = Math.Clamp(Math.Round(raised / goal.Value.Amount * 100m, 1), 0m, 100m),
            reached = raised >= goal.Value.Amount,
        },
        recent,
        newSince,
    });
});

// /api/donate/webhook/status: owner-only operational view to confirm the
// Ko-fi webhook is wired up (use Ko-fi's "Send test" button and watch
// testDeliveries / lastTestAtUtc move). Requires the X-DanStore-Admin-Token
// header to match DANSTORE_ADMIN_TOKEN; anything else gets a plain 404 so
// the endpoint is invisible to the public.
app.MapGet("/api/donate/webhook/status", (HttpContext ctx) =>
{
    ctx.Response.Headers.CacheControl = "no-store";
    if (string.IsNullOrEmpty(adminToken)
        || !ctx.Request.Headers.TryGetValue("X-DanStore-Admin-Token", out var providedAdmin)
        || providedAdmin.Count == 0
        || !CryptographicEquals(providedAdmin.ToString().Trim(), adminToken))
    {
        return Results.NotFound();
    }

    var s = donations.Status;
    return Results.Json(new
    {
        configured = !string.IsNullOrEmpty(kofiVerificationToken),
        kofiConfigured = kofiUsername is not null,
        persistent = donations.IsPersistent,
        storedCount = donations.Totals().Count,
        received = Interlocked.Read(ref s.Received),
        accepted = Interlocked.Read(ref s.Accepted),
        duplicates = Interlocked.Read(ref s.Duplicates),
        testDeliveries = Interlocked.Read(ref s.TestDeliveries),
        rejectedToken = Interlocked.Read(ref s.RejectedToken),
        malformed = Interlocked.Read(ref s.Malformed),
        lastReceivedAtUtc = s.LastReceivedAtUtc,
        lastAcceptedAtUtc = s.LastAcceptedAtUtc,
        lastTestAtUtc = s.LastTestAtUtc,
        lastRejectedAtUtc = s.LastRejectedAtUtc,
        lastMalformedAtUtc = s.LastMalformedAtUtc,
        serverTimeUtc = DateTime.UtcNow,
    });
});

// /api/donate/kofi/webhook: the endpoint to paste into Ko-fi:
//   Ko-fi → Settings → API / Webhooks → Webhook URL
//   https://<this backend host>/api/donate/kofi/webhook
// Ko-fi POSTs application/x-www-form-urlencoded with one field, `data`,
// holding the JSON payload; the `verification_token` inside it must match
// DANSTORE_KOFI_VERIFICATION_TOKEN. Ko-fi treats any non-2xx as a failed
// delivery and retries, so: duplicates are acknowledged with 200, only a
// bad token (401) or an unparseable body (400) is refused, and every
// accepted record is written to disk before the 200 goes back.
app.MapPost("/api/donate/kofi/webhook", async (HttpContext ctx) =>
{
    var now = DateTime.UtcNow;
    donations.MarkReceived(now);

    if (string.IsNullOrEmpty(kofiVerificationToken))
    {
        logger.LogError("Ko-fi webhook called but DANSTORE_KOFI_VERIFICATION_TOKEN is not configured");
        return Results.Json(new { error = "Webhook not configured" }, statusCode: StatusCodes.Status503ServiceUnavailable);
    }

    // Real payloads are ~1 KB. Refuse anything absurd before reading it.
    if (ctx.Request.ContentLength is > 64 * 1024)
    {
        donations.MarkMalformed(now);
        return Results.Json(new { error = "Payload too large" }, statusCode: StatusCodes.Status413PayloadTooLarge);
    }

    string? json;
    try
    {
        json = await ReadKofiBodyAsync(ctx.Request);
    }
    catch (Exception ex) when (ex is InvalidDataException or IOException or InvalidOperationException)
    {
        donations.MarkMalformed(now);
        logger.LogWarning(ex, "Ko-fi webhook: unreadable request body");
        return Results.BadRequest(new { error = "Unreadable request body" });
    }

    var parse = KofiWebhookParser.TryParse(json, out var payload);
    if (parse != KofiWebhookParser.ParseStatus.Ok || payload is null)
    {
        donations.MarkMalformed(now);
        logger.LogWarning("Ko-fi webhook: malformed payload ({Reason})", parse);
        return Results.BadRequest(new { error = "Malformed Ko-fi payload", reason = parse.ToString() });
    }

    if (!KofiWebhookParser.VerifyToken(payload, kofiVerificationToken))
    {
        donations.MarkRejectedToken(now);
        logger.LogWarning("Ko-fi webhook: verification token mismatch (message {MessageId})", payload.MessageId);
        return Results.Json(new { error = "Invalid verification token" }, statusCode: StatusCodes.Status401Unauthorized);
    }

    var record = KofiWebhookParser.ToRecord(payload, now);
    var result = donations.TryAdd(record);
    if (result == AddResult.Duplicate)
    {
        donations.MarkDuplicate();
        logger.LogInformation("Ko-fi webhook: duplicate delivery of {MessageId} acknowledged", record.Id);
        return Results.Json(new { ok = true, duplicate = true, test = record.IsTest });
    }

    if (record.IsTest)
    {
        donations.MarkTest(now);
        logger.LogInformation("Ko-fi webhook: test delivery accepted ({MessageId})", record.Id);
        return Results.Json(new { ok = true, duplicate = false, test = true });
    }

    donations.MarkAccepted(now);
    logger.LogInformation(
        "Ko-fi {Type}: {Amount} {Currency} from {Name} (public: {IsPublic}, subscription: {IsSubscription}, id {MessageId})",
        record.Type, record.Amount, record.Currency, record.FromName, record.IsPublic, record.IsSubscription, record.Id);
    return Results.Json(new { ok = true, duplicate = false, test = false });
});

// ============================================
// SEO: XML SITEMAP
// ============================================
// Generate XML sitemap for better search engine indexing.
// Includes static pages and can be extended with dynamic content.
app.MapGet("/sitemap.xml", () =>
{
    var baseUrl = "https://danstore.kavangi.co.ke";
    var lastMod = DateTime.UtcNow.ToString("yyyy-MM-dd");
    
    var xml = $@"<?xml version=""1.0"" encoding=""UTF-8""?>
<urlset xmlns=""http://www.sitemaps.org/schemas/sitemap/0.9"">
  <url>
    <loc>{baseUrl}</loc>
    <lastmod>{lastMod}</lastmod>
    <changefreq>daily</changefreq>
    <priority>1.0</priority>
  </url>
  <url>
    <loc>{baseUrl}/packages</loc>
    <lastmod>{lastMod}</lastmod>
    <changefreq>daily</changefreq>
    <priority>0.9</priority>
  </url>
  <url>
    <loc>{baseUrl}/query</loc>
    <lastmod>{lastMod}</lastmod>
    <changefreq>daily</changefreq>
    <priority>0.9</priority>
  </url>
  <url>
    <loc>{baseUrl}/convert</loc>
    <lastmod>{lastMod}</lastmod>
    <changefreq>weekly</changefreq>
    <priority>0.8</priority>
  </url>
  <url>
    <loc>{baseUrl}/donate</loc>
    <lastmod>{lastMod}</lastmod>
    <changefreq>monthly</changefreq>
    <priority>0.4</priority>
  </url>
</urlset>";
    
    return Results.Content(xml, "application/xml");
});

// ============================================
// FEEDBACK (reports and suggestions -> private GitHub issues)
// ============================================
app.MapFeedback(ClientKey);

// ============================================
// STARTUP
// ============================================
logger.LogInformation(
    "DanStore API v{Version} starting (rate limit: {Rate}/min, cache entries: {Cache}, " +
    "secret configured: {HasSecret}, CORS origins: {Origins}, OTel: enabled, " +
    "Ko-fi: {Kofi}, Ko-fi webhook: {Webhook}, donation ledger: {Ledger})",
    ApiVersion, rateLimitPerMinute, cacheEntryLimit,
    !string.IsNullOrEmpty(apiSecret),
    string.Join(", ", corsOrigins),
    kofiUsername ?? "(not configured)",
    string.IsNullOrEmpty(kofiVerificationToken) ? "not configured" : "configured",
    donations.IsPersistent ? donations.FilePath : "memory-only");

// Said once, so a host without the settings is noticed. Names only, never values.
if (!app.Services.GetRequiredService<FeedbackOptions>().IsConfigured)
    logger.LogWarning("Reports are switched off: DANSTORE_FEEDBACK_REPO / DANSTORE_FEEDBACK_TOKEN not set");

app.Run();

record BatchRequest(string[] Ids, string? Environment, string? Market, string? Lang);

/// <summary>An /api/query answer kept while its trailers aren't known: sent with <see cref="NoStore"/>.</summary>
sealed record WithoutTrailers(object Answer);

/// <summary>
/// An answer no cache in between may keep (Vercel's edge, the browser, the app page's render),
/// so a look a little later gets the fuller one.
/// </summary>
sealed class NoStore(IResult inner) : IResult
{
    public Task ExecuteAsync(HttpContext httpContext)
    {
        httpContext.Response.Headers.CacheControl = "no-store";
        return inner.ExecuteAsync(httpContext);
    }
}

// Lets the integration tests host the app in-process via WebApplicationFactory.
public partial class Program { }
