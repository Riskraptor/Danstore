using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging.Console;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using StoreLib.Models;
using StoreLib.Services;
using StoreLib.Utilities;

const string ApiVersion = "2.3.7";

var builder = WebApplication.CreateBuilder(args);

// PERF: never advertise the server, and shave a header off every response.
builder.WebHost.ConfigureKestrel(o => o.AddServerHeader = false);

// ============================================
// CONFIG (env-driven, never hardcoded)
// ============================================
var apiSecret = Environment.GetEnvironmentVariable("DANSTORE_API_SECRET");
var corsOrigins = (Environment.GetEnvironmentVariable("DANSTORE_CORS_ORIGINS")
                   ?? "https://danstore-ms.vercel.app,http://localhost:5173")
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

// ============================================
// STARTUP VALIDATION (fail fast, fail loud)
// ============================================
// In Production we REQUIRE the secret to be set. Skip only in Development
// or with an explicit opt-in flag. Previously the app booted happily and
// then 503'd every request — operators only noticed from the client side.
var isProduction = string.Equals(
    Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT"),
    "Production", StringComparison.OrdinalIgnoreCase);

if (string.IsNullOrEmpty(apiSecret) && !skipSecretCheck)
{
    if (isProduction)
    {
        // Hard fail in production — the deploy should never reach a state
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
              .WithHeaders("Content-Type", "X-DanStore-Secret", "X-CSRF-TOKEN", "Accept", "Origin")
              .SetPreflightMaxAge(TimeSpan.FromMinutes(10)));
});

// CSRF protection for state-changing endpoints (donation endpoints)
builder.Services.AddAntiforgery(options =>
{
    options.HeaderName = "X-CSRF-TOKEN";
    options.Cookie.Name = "DanStore-CSRF";
    options.Cookie.SameSite = SameSiteMode.Strict;
    options.Cookie.HttpOnly = true;
    options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
});

builder.Services.AddMemoryCache(o => o.SizeLimit = cacheEntryLimit);

// PERF: Brotli + Gzip at the fastest level — JSON payloads compress 5-10x,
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

// Rate limiting — sliding window per real IP.
builder.Services.AddRateLimiter(options =>
{
    options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
    {
        // Partition by END USER, not by proxy egress IP. All browser traffic
        // arrives via the Vercel proxy from a handful of egress IPs, so
        // partitioning by RemoteIpAddress made every user share the same
        // bucket — one busy user rate-limited everyone. The proxy attests
        // the real client IP in X-DanStore-Client-Ip; trust it only when
        // the request also carries the valid shared secret so direct
        // callers can't spoof themselves fresh buckets.
        string key;
        if (!string.IsNullOrEmpty(apiSecret)
            && context.Request.Headers.TryGetValue("X-DanStore-Client-Ip", out var attestedIp)
            && attestedIp.Count > 0
            && context.Request.Headers.TryGetValue("X-DanStore-Secret", out var providedSecret)
            && CryptographicEquals(providedSecret.ToString(), apiSecret))
        {
            key = attestedIp.ToString();
        }
        else
        {
            key = context.Connection.RemoteIpAddress?.ToString() ?? "anonymous";
        }

        // Health check is unauthenticated AND unmetered.
        if (context.Request.Path.StartsWithSegments("/health"))
        {
            return RateLimitPartition.GetNoLimiter("health");
        }

        // Donation endpoints: apply separate, stricter rate limiting to prevent
        // spam of the honor-system counters while still allowing legitimate use.
        if (context.Request.Path.StartsWithSegments("/api/donate"))
        {
            return RateLimitPartition.GetSlidingWindowLimiter(key, _ => new SlidingWindowRateLimiterOptions
            {
                PermitLimit = 10, // 10 requests per minute per IP for donation endpoints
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

        // Content Security Policy — baseline; adjust per application needs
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
// DONATION STATE (in-memory, resets on restart — honor system)
// ============================================
// Kept in-process because (a) it has no durability requirement and (b)
// avoids the "where do we put the database?" question for what is
// fundamentally a tip jar. Cap the in-memory list so a flood can't OOM us.
var donationCounter = 0L;          // "I donated" click count (anonymous)
var donationTotalUsd = 0.0;        // self-reported sum (honor system)
var recentSupporters = new ConcurrentQueue<(string Name, double? AmountUsd, string? Method, string? Message, DateTime AtUtc)>();
var supporterLock = new object();

// ============================================
// PIPELINE
// ============================================
// Order matters here. CORS MUST run before auth, and auth MUST skip OPTIONS
// preflight, otherwise the browser preflight for POST /api/packages/batch
// gets 403'd before CORS can answer, and the actual POST is blocked.
app.UseForwardedHeaders();

app.UseCors();
app.UseResponseCompression();
app.UseAntiforgery();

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

    // Donation endpoints are public by design for GET (config), but POST
    // endpoints need CSRF protection to prevent forged requests.
    if (path.StartsWithSegments("/api/donate"))
    {
        // POST requests to donation endpoints require CSRF token
        if (HttpMethods.IsPost(context.Request.Method) || HttpMethods.IsPut(context.Request.Method) ||
            HttpMethods.IsDelete(context.Request.Method))
        {
            // Check for CSRF header (set by frontend for donation POSTs)
            if (!context.Request.Headers.ContainsKey("X-CSRF-TOKEN"))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                await context.Response.WriteAsJsonAsync(new { 
                    error = "Forbidden", 
                    message = "CSRF token required for donation endpoints" 
                });
                return;
            }
        }
        await next();
        return;
    }

    // CORS preflight (OPTIONS) is browser-generated and carries no
    // application headers — let it through so UseCors can answer.
    if (HttpMethods.IsOptions(context.Request.Method))
    {
        await next();
        return;
    }

    if (string.IsNullOrEmpty(apiSecret))
    {
        // Fail closed: no secret configured -> deny all traffic except /health.
        // SECURITY: never leak internal config details (env var names) to
        // end users — the real cause is logged server-side at startup and here.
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
// Currently the only "ready" check is "self" — extend with a real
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
}));

// Bump the unauthenticated /health (and /health/*) past the rate limiter:
// we already partition by IP, but a noisy health-checker shouldn't eat the
// per-IP budget for real users. Done by checking the path in the limiter
// already; kept here for documentation.

// ============================================
// HELPERS
// ============================================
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

static string ExtractId(string input)
{
    if (string.IsNullOrWhiteSpace(input)) return string.Empty;
    var match = Regex.Match(input, @"[9][a-zA-Z0-9]{11}");
    return match.Success ? match.Value : input;
}

/// <summary>
/// Validates and extracts a product ID with length constraints.
/// </summary>
/// <param name="id">The raw ID input from the request</param>
/// <param name="cleanId">Output: The cleaned/validated ID</param>
/// <param name="paramName">Name of the parameter for error messages (default: "id")</param>
/// <returns>True if valid, false otherwise</returns>
static bool TryValidateId(string id, out string cleanId, string paramName = "id")
{
    cleanId = ExtractId(id);
    if (string.IsNullOrWhiteSpace(cleanId))
        return false;
    
    // Security: Prevent excessively long IDs that could cause memory issues or upstream API abuse
    // Microsoft Store IDs are typically: 9NXXXXXXXXX (12 chars), GUIDs (36 chars), or PackageFamilyNames (< 100 chars)
    const int MaxIdLength = 100;
    if (cleanId.Length > MaxIdLength)
        return false;
    
    return true;
}

static IdentiferType ParseIdType(string? typeStr) => typeStr switch
{
    null or "" => IdentiferType.ProductID,
    "url" or "ProductId" => IdentiferType.ProductID,
    "PackageFamilyName" => IdentiferType.PackageFamilyName,
    "ContentId" => IdentiferType.ContentID,
    "XboxTitleId" => IdentiferType.XboxTitleID,
    "LegacyXboxProductId" => IdentiferType.LegacyXboxProductID,
    "LegacyWindowsStoreProductId" => IdentiferType.LegacyWindowsStoreProductID,
    "LegacyWindowsPhoneProductId" => IdentiferType.LegacyWindowsPhoneProductID,
    _ => IdentiferType.ProductID,
};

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

static MemoryCacheEntryOptions CacheOptions(TimeSpan absolute) => new()
{
    Size = 1,
    AbsoluteExpirationRelativeToNow = absolute,
    SlidingExpiration = TimeSpan.FromMinutes(15),
};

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

// All donation config is env-driven so the user can set their actual
// Binance Pay ID + crypto addresses in Render (the backend host) without
// ever touching source. The frontend just calls /api/donate and renders
// whatever the backend exposes — single source of truth.

static (string Currency, string Address, string? Network)? ReadWallet(
    string currency, string envKey, string? network = null)
{
    var addr = Environment.GetEnvironmentVariable(envKey);
    if (string.IsNullOrWhiteSpace(addr)) return null;
    return (currency, addr.Trim(), network);
}

static List<(int AmountUsd, string Title, string Description, string? Icon)> ReadMilestones()
{
    // Up to 6 milestones, each driven by a quartet of env vars:
    //   DANSTORE_MILESTONE_1_AMOUNT=50
    //   DANSTORE_MILESTONE_1_TITLE=Cover monthly hosting
    //   DANSTORE_MILESTONE_1_DESC=Server + Render bill
    //   DANSTORE_MILESTONE_1_ICON=🚀
    var list = new List<(int, string, string, string?)>();
    for (int i = 1; i <= 6; i++)
    {
        var amountStr = Environment.GetEnvironmentVariable($"DANSTORE_MILESTONE_{i}_AMOUNT");
        if (string.IsNullOrWhiteSpace(amountStr) || !int.TryParse(amountStr, out var amount))
            continue;
        var title = Environment.GetEnvironmentVariable($"DANSTORE_MILESTONE_{i}_TITLE")
                    ?? $"Milestone {i}";
        var desc = Environment.GetEnvironmentVariable($"DANSTORE_MILESTONE_{i}_DESC") ?? "";
        var icon = Environment.GetEnvironmentVariable($"DANSTORE_MILESTONE_{i}_ICON");
        list.Add((amount, title, desc, icon));
    }
    return list;
}

// Sanitize a self-reported donation amount: reject NaN/Infinity/negatives
// and cap at a sane maximum so one malicious POST can't poison the totals.
static double? SanitizeAmount(double? amountUsd)
{
    if (!amountUsd.HasValue) return null;
    var v = amountUsd.Value;
    if (double.IsNaN(v) || double.IsInfinity(v) || v <= 0) return null;
    return Math.Min(Math.Round(v, 2), 100_000);
}

static string? Truncate(string? value, int maxLength)
{
    if (string.IsNullOrWhiteSpace(value)) return null;
    var trimmed = value.Trim();
    return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength];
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

// /api/search — top-10 enrichment, ordered, coalesced, locale-aware.
app.MapGet("/api/search", async (string query, string? environment, string? packageFamily, string? market, string? lang) =>
{
    // Security: Validate query length to prevent abuse
    const int MaxQueryLength = 500;
    if (string.IsNullOrWhiteSpace(query) || query.Length > MaxQueryLength)
        return Results.BadRequest(new ProblemDetails { 
            Title = "Invalid query", 
            Detail = "Query must be 1-500 characters." 
        });

    environment ??= "Production";
    packageFamily ??= "Desktop";
    var locale = ParseLocale(market, lang);
    var cacheKey = $"search_{query}_{environment}_{packageFamily}_{locale.MarketAsString}_{locale.LanguageAsString}";

    if (cache.TryGetValue(cacheKey, out object? cachedResult))
        return Results.Json(cachedResult);

    // Performance: Reduce parallelism from 6 to 4 to reduce Microsoft Store API load
    // Add overall timeout of 30 seconds for the entire enrichment process
    return Results.Json(await CoalesceAsync<object>(cacheKey, async () =>
    {
        // Create a timeout for the entire enrichment process
        using var searchCts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        
        var endpoint = ParseEnvironment(environment);
        var handler = new DisplayCatalogHandler(endpoint, locale);
        if (!Enum.TryParse<DeviceFamily>(packageFamily, true, out var df)) df = DeviceFamily.Desktop;

        var searchResults = await handler.SearchDCATAsync(query, df);
        var topResults = searchResults.Results.Take(10).ToList();
        var remainingResults = searchResults.Results.Skip(10).Take(40).ToList();

        // Index-preserving accumulator so result order matches MS Store ordering.
        var enriched = new object?[topResults.Count + remainingResults.Count];

        // Performance: Reduce parallelism from 6 to 4, pass timeout token to parallel operations
        await Parallel.ForEachAsync(
            topResults.Select((r, i) => (r, i)),
            new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = searchCts.Token },
            async (entry, innerCt) =>
            {
                var prod = entry.r.Products?[0];
                if (prod == null) return;

                try
                {
                    var detailHandler = new DisplayCatalogHandler(endpoint, locale);
                    await detailHandler.QueryDCATAsync(prod.ProductId);

                    if (detailHandler.IsFound)
                    {
                        var p = detailHandler.ProductListing.Product;
                        var l = p.LocalizedProperties?[0];

                        var thumbnail = ImageHelpers.GetImageUri(ImagePurpose.Poster, detailHandler.ProductListing)?.ToString()
                            ?? PickImage(l?.Images, "Poster", "Tile", "BoxArt", "Logo", "Hero", "Screenshot")
                            ?? PickImage(prod.LocalizedProperties?[0]?.Images, "Poster", "Tile", "BoxArt");

                        // Production fallback for non-Production envs that omit images.
                        if (string.IsNullOrEmpty(thumbnail) && endpoint != DCatEndpoint.Production)
                        {
                            try
                            {
                                var prodHandler = DisplayCatalogHandler.ProductionConfig();
                                await prodHandler.QueryDCATAsync(p.ProductId);
                                if (prodHandler.IsFound)
                                {
                                    thumbnail = ImageHelpers.GetImageUri(ImagePurpose.Poster, prodHandler.ProductListing)?.ToString()
                                        ?? PickImage(prodHandler.ProductListing.Product.LocalizedProperties?[0]?.Images,
                                            "Poster", "Tile", "BoxArt");
                                }
                            }
                            catch (Exception ex)
                            {
                                logger.LogDebug(ex, "Production image fallback failed for {ProductId}", p.ProductId);
                            }
                        }

                        enriched[entry.i] = new
                        {
                            productId = p.ProductId,
                            title = l?.ProductTitle ?? prod.Title,
                            developer = l?.DeveloperName ?? prod.LocalizedProperties?[0]?.DeveloperName,
                            publisher = l?.PublisherName ?? prod.LocalizedProperties?[0]?.PublisherName,
                            thumbnail,
                            productKind = p.ProductKind,
                            description = l?.ShortDescription ?? prod.LocalizedProperties?[0]?.ShortDescription,
                            packageFamilyName = p.Properties?.PackageFamilyName,
                        };
                        return;
                    }
                }
                catch (Exception ex)
                {
                    logger.LogDebug(ex, "Search enrichment failed for {ProductId}", prod.ProductId);
                }

                // Fallback to thin search data.
                var images = prod.LocalizedProperties?[0]?.Images;
                enriched[entry.i] = new
                {
                    productId = prod.ProductId ?? "",
                    title = prod.Title ?? "",
                    developer = prod.LocalizedProperties?[0]?.DeveloperName,
                    publisher = prod.LocalizedProperties?[0]?.PublisherName,
                    thumbnail = PickImage(images, "Poster", "Tile", "BoxArt", "Logo", "Hero"),
                    productKind = prod.ProductKind,
                    description = prod.LocalizedProperties?[0]?.ShortDescription,
                    packageFamilyName = prod.Properties?.PackageFamilyName,
                };
            });

        for (int i = 0; i < remainingResults.Count; i++)
        {
            var prod = remainingResults[i].Products?[0];
            var images = prod?.LocalizedProperties?[0]?.Images;
            enriched[topResults.Count + i] = new
            {
                productId = prod?.ProductId ?? "",
                title = prod?.Title ?? "",
                developer = prod?.LocalizedProperties?[0]?.DeveloperName,
                publisher = prod?.LocalizedProperties?[0]?.PublisherName,
                thumbnail = PickImage(images, "Poster", "Tile", "BoxArt", "Logo", "Hero"),
                productKind = prod?.ProductKind,
                description = prod?.LocalizedProperties?[0]?.ShortDescription,
                packageFamilyName = prod?.Properties?.PackageFamilyName,
            };
        }

        var response = new
        {
            totalResults = searchResults.TotalResultCount,
            results = enriched.Where(x => x != null).ToList(),
        };

        cache.Set(cacheKey, response, CacheOptions(TimeSpan.FromMinutes(60)));
        return response;
    }));
});

// /api/query — product details by id/type.
app.MapGet("/api/query", async (string id, string? type, string? environment, string? market, string? lang) =>
{
    if (!TryValidateId(id, out var cleanId, "id"))
        return Results.BadRequest(new ProblemDetails { 
            Title = "Invalid id", 
            Detail = "ID must be 1-100 characters and contain valid characters." 
        });

    var idType = ParseIdType(type);
    var endpoint = ParseEnvironment(environment);
    var envName = environment ?? "Production";
    var locale = ParseLocale(market, lang);
    var cacheKey = $"query_{cleanId}_{idType}_{endpoint}_{locale.MarketAsString}_{locale.LanguageAsString}";

    if (cache.TryGetValue(cacheKey, out object? cachedResult))
        return Results.Json(cachedResult);

    return await CoalesceAsync<IResult>(cacheKey, async () =>
    {
        var handler = new DisplayCatalogHandler(endpoint, locale);
        try
        {
            await handler.QueryDCATAsync(cleanId, idType);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Query failed for {Id} in {Env}", cleanId, envName);
            return Results.Json(new
            {
                error = $"Failed to query {envName} environment.",
                environment = envName,
                productId = cleanId,
                idType = type ?? "ProductId",
            }, statusCode: StatusCodes.Status502BadGateway);
        }

        if (!handler.IsFound)
        {
            return Results.Json(new
            {
                found = false,
                error = $"Product not found in {envName}.",
                environment = envName,
                productId = cleanId,
                idType = type ?? "ProductId",
            }, statusCode: StatusCodes.Status404NotFound);
        }

        var p = handler.ProductListing.Product;
        var l = p.LocalizedProperties?[0];
        var m = p.MarketProperties?[0];
        var usage = m?.UsageData?[0];

        var rawImages = l?.Images;
        var images = rawImages?.Select(img => new { purpose = img.ImagePurpose, url = img.Uri }).ToList();

        var heroUri = ImageHelpers.GetImageUri(ImagePurpose.SuperHeroArt, handler.ProductListing)?.ToString()
            ?? PickImage(rawImages, "SuperHeroArt", "Hero", "FeaturePromotionalSquareArt", "Poster");
        var logoUri = ImageHelpers.GetImageUri(ImagePurpose.Logo, handler.ProductListing)?.ToString()
            ?? PickImage(rawImages, "Logo", "Tile", "BoxArt", "Icon");
        var posterUri = ImageHelpers.GetImageUri(ImagePurpose.Poster, handler.ProductListing)?.ToString()
            ?? PickImage(rawImages, "Poster", "BoxArt", "Tile");

        var response = new
        {
            found = true,
            productId = cleanId,
            packageFamilyName = p.Properties?.PackageFamilyName,
            title = l?.ProductTitle,
            description = l?.ProductDescription,
            shortDescription = l?.ShortDescription,
            developer = l?.DeveloperName,
            publisher = l?.PublisherName,
            releaseDate = m?.OriginalReleaseDate,
            minimumAge = m?.MinimumUserAge,
            productKind = p.ProductKind,
            rating = usage?.AverageRating,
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
            wuCategoryId = p.DisplaySkuAvailabilities?.FirstOrDefault()?.Sku?.Properties?.FulfillmentData?.WuCategoryId,
            skuId = p.DisplaySkuAvailabilities?.FirstOrDefault()?.Sku?.SkuId,
            contentId = p.AlternateIds?.FirstOrDefault(a => a.IdType == "ContentId")?.Value,
        };

        cache.Set(cacheKey, response, CacheOptions(TimeSpan.FromHours(2)));
        return Results.Json(response);
    });
});

// /api/packages — downloadable packages.
app.MapGet("/api/packages", async (HttpContext httpCtx, string id, string? type, string? environment, string? market, string? lang) =>
{
    // Inline FE3 handshake diagnostic: /api/packages?id=diag&diag=cookie.
    // Piggybacks on this always-routable path (a dedicated /api/diag/* path
    // 404'd at the Vercel edge). Returns the exact FE3 GetCookie outcome —
    // TLS chain status, upstream status — so packages failures are precisely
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

    if (!TryValidateId(id, out var cleanId, "id"))
        return Results.BadRequest(new ProblemDetails {
            Title = "Invalid id",
            Detail = "ID must be 1-100 characters and contain valid characters."
        });
    var idType = ParseIdType(type);
    var endpoint = ParseEnvironment(environment);
    var envName = environment ?? "Production";
    var locale = ParseLocale(market, lang);
    var cacheKey = $"packages_{cleanId}_{idType}_{endpoint}_{locale.MarketAsString}_{locale.LanguageAsString}";

    if (cache.TryGetValue(cacheKey, out object? cachedResult))
        return Results.Json(cachedResult);

    return await CoalesceAsync<IResult>(cacheKey, async () =>
    {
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

            var pkgs = await handler.GetPackagesForProductAsync();
            if (pkgs == null || pkgs.Count == 0)
            {
                return Results.Json(new
                {
                    error = true,
                    message = $"No downloadable packages for this product in {envName}.",
                    environment = envName,
                    productId = cleanId,
                }, statusCode: StatusCodes.Status404NotFound);
            }

            var title = handler.ProductListing?.Product?.LocalizedProperties?.FirstOrDefault()?.ProductTitle
                     ?? handler.ProductListing?.Product?.Title
                     ?? "Unknown Product";

            var response = new
            {
                productId = cleanId,
                name = title,
                totalPackages = pkgs.Count,
                packages = pkgs.Select(p => new
                {
                    name = !string.IsNullOrEmpty(p.PackageMoniker) && p.PackageMoniker.Contains('_')
                        ? p.PackageMoniker.Split('_')[0]
                        : (p.PackageMoniker ?? "Unknown"),
                    fileName = p.PackageMoniker ?? "",
                    type = p.RawPackageType ?? p.PackageType.ToString(),
                    architecture = DetectArchitecture(p.PackageMoniker),
                    url = p.PackageUri?.ToString() ?? "",
                    updateId = p.UpdateId ?? "",
                    resourceId = p.ResourceId ?? "",
                    version = p.Version?.ToString() ?? "",
                    size = p.SizeInBytes,
                    digest = p.FileDigest ?? "",
                }).ToList(),
            };

            cache.Set(cacheKey, response, CacheOptions(TimeSpan.FromHours(2)));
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

// /api/addons — DLC list.
app.MapGet("/api/addons", async (string id, string? type, string? environment, string? market, string? lang) =>
{
    if (!TryValidateId(id, out var cleanId, "id"))
        return Results.BadRequest(new ProblemDetails { 
            Title = "Invalid id", 
            Detail = "ID must be 1-100 characters and contain valid characters." 
        });
    var idType = ParseIdType(type);
    var endpoint = ParseEnvironment(environment);
    var locale = ParseLocale(market, lang);
    var cacheKey = $"addons_{cleanId}_{idType}_{endpoint}_{locale.MarketAsString}_{locale.LanguageAsString}";

    if (cache.TryGetValue(cacheKey, out object? cachedResult))
        return Results.Json(cachedResult);

    return await CoalesceAsync<IResult>(cacheKey, async () =>
    {
        try
        {
            var handler = new DisplayCatalogHandler(endpoint, locale);
            await handler.QueryDCATAsync(cleanId, idType);
            if (!handler.IsFound) return Results.NotFound();

            var addons = await handler.GetAddonsForProductAsync();
            var response = new
            {
                productId = cleanId,
                totalAddons = addons.Count,
                addons = addons.Select(a => new
                {
                    productId = a.ProductID,
                    title = a.DisplayName,
                    type = a.ProductType.ToString(),
                }).ToList(),
            };

            cache.Set(cacheKey, response, CacheOptions(TimeSpan.FromHours(2)));
            return Results.Json(response);
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Addons fetch failed for {Id}", cleanId);
            return Results.Json(new { productId = cleanId, totalAddons = 0, addons = Array.Empty<object>() });
        }
    });
});

// /api/diag/fe3 — protected by the shared-secret middleware (only the proxy
// can reach it, never end users). Runs the exact FE3 handshake that powers
// /api/packages and returns the precise failure — TLS chain status, upstream
// HTTP status, etc. — so packages problems are diagnosable without guessing.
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

// /api/convert — id ↔ id conversions.
app.MapGet("/api/convert", async (string id, string? type) =>
{
    type ??= "ProductID";
    
    // Security: Validate ID length
    if (!TryValidateId(id, out var cleanId, "id"))
        return Results.BadRequest(new ProblemDetails { 
            Title = "Invalid id", 
            Detail = "ID must be 1-100 characters and contain valid characters." 
        });
    
    try
    {
        var idType = IdentiferType.ProductID;

        switch (type.ToLowerInvariant())
        {
            case "url":
            case "productid":
                idType = IdentiferType.ProductID;
                cleanId = ExtractId(id);
                break;
            case "packagefamilyname":
                idType = IdentiferType.PackageFamilyName;
                cleanId = id.Trim();
                break;
            case "contentid":
                idType = IdentiferType.ContentID;
                cleanId = id.Trim();
                break;
            case "xboxtitleid":
                idType = IdentiferType.XboxTitleID;
                cleanId = id.Trim();
                break;
            case "legacywindowsphoneproductid":
                idType = IdentiferType.LegacyWindowsPhoneProductID;
                cleanId = id.Trim();
                break;
            case "legacywindowsstoreproductid":
                idType = IdentiferType.LegacyWindowsStoreProductID;
                cleanId = id.Trim();
                break;
            case "legacyxboxproductid":
                idType = IdentiferType.LegacyXboxProductID;
                cleanId = id.Trim();
                break;
            default:
                if (Enum.TryParse<IdentiferType>(type, true, out var parsed)) idType = parsed;
                cleanId = id.Trim();
                break;
        }

        logger.LogDebug("convert: id={Id} type={Type} idType={IdType}", cleanId, type, idType);

        var handler = DisplayCatalogHandler.ProductionConfig();
        await handler.QueryDCATAsync(cleanId, idType);

        if (!handler.IsFound || handler.ProductListing?.Product == null)
            return Results.NotFound(new { error = "Product not found" });

        var product = handler.ProductListing.Product;
        return Results.Json(new
        {
            productId = product.ProductId,
            packageFamilyName = product.Properties?.PackageFamilyName,
            title = product.LocalizedProperties?.FirstOrDefault()?.ProductTitle,
            productKind = product.ProductKind,
            legacyId = product.AlternateIds?.FirstOrDefault(a => a.IdType == "LegacyProductId")?.Value,
            alternateIds = product.AlternateIds?.Select(a => new { type = a.IdType, value = a.Value }).ToList(),
            wuCategoryId = product.DisplaySkuAvailabilities?.FirstOrDefault()?.Sku?.Properties?.FulfillmentData?.WuCategoryId,
        });
    }
    catch (Exception ex)
    {
        logger.LogError(ex, "Convert failed for {Id}", id);
        // Don't leak ex.Message to the client.
        return Results.Problem(title: "Convert failed", detail: "Internal error converting identifier.", statusCode: 500);
    }
});

// /api/packages/batch — up to 10 products at once.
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
            if (!TryValidateId(id, out var cleanId, "IDs"))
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
                            architecture = DetectArchitecture(p.PackageMoniker),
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
// DONATION ENDPOINTS (public — no auth required)
// ============================================
// Donation info is public by design — these are the addresses you'd
// print on a sticker. The shared-secret auth only protects the catalog
// proxy endpoints.

// /api/donate — returns everything the frontend needs to render the
// donate UI. All values come from env vars (single source of truth).
app.MapGet("/api/donate", (HttpContext ctx) =>
{
    // The config only changes when env vars change (i.e. on redeploy), so
    // cache the computed payload and let CDNs cache it too. This keeps the
    // donation modal instant and resilient to backend cold starts.
    ctx.Response.Headers.CacheControl = "public, max-age=60, s-maxage=300, stale-while-revalidate=86400";
    if (cache.TryGetValue("donate_config", out object? cachedDonateConfig) && cachedDonateConfig is not null)
        return Results.Json(cachedDonateConfig);

    var binancePayId = Environment.GetEnvironmentVariable("DANSTORE_BINANCE_PAY_ID");
    var binancePayLink = Environment.GetEnvironmentVariable("DANSTORE_BINANCE_PAY_LINK");
    var paypalUsername = Environment.GetEnvironmentVariable("DANSTORE_PAYPAL_USERNAME");
    var kofiUsername = Environment.GetEnvironmentVariable("DANSTORE_KOFI_USERNAME");

    var wallets = new List<object>();
    foreach (var w in new (string Currency, string EnvKey, string? Network)[]
    {
        ("BTC",  "DANSTORE_BTC_ADDRESS", null),
        ("ETH",  "DANSTORE_ETH_ADDRESS", null),
        ("BNB",  "DANSTORE_BNB_ADDRESS", "BEP20"),
        ("USDT", "DANSTORE_USDT_TRC20_ADDRESS", "TRC20"),
        ("USDT", "DANSTORE_USDT_BEP20_ADDRESS", "BEP20"),
        ("USDT", "DANSTORE_USDT_ERC20_ADDRESS", "ERC20"),
        ("USDT", "DANSTORE_USDT_SOL_ADDRESS", "SOL"),
        ("SOL",  "DANSTORE_SOL_ADDRESS", null),
        ("XMR",  "DANSTORE_XMR_ADDRESS", null),
    })
    {
        var read = ReadWallet(w.Currency, w.EnvKey, w.Network);
        if (read is not null)
        {
            wallets.Add(new
            {
                currency = read.Value.Currency,
                address = read.Value.Address,
                network = read.Value.Network,
            });
        }
    }

    var milestones = ReadMilestones().Select(m => new
    {
        amountUsd = m.AmountUsd,
        title = m.Title,
        description = m.Description,
        icon = m.Icon,
    }).ToList();

    var enabled = !string.IsNullOrEmpty(binancePayId) ||
                  !string.IsNullOrEmpty(binancePayLink) ||
                  wallets.Count > 0 ||
                  !string.IsNullOrEmpty(paypalUsername) ||
                  !string.IsNullOrEmpty(kofiUsername) ||
                  milestones.Count > 0;

    var donateConfig = new
    {
        enabled,
        binance = new
        {
            payId = string.IsNullOrEmpty(binancePayId) ? null : binancePayId.Trim(),
            payLink = string.IsNullOrEmpty(binancePayLink) ? null : binancePayLink.Trim(),
        },
        paypal = new
        {
            username = string.IsNullOrEmpty(paypalUsername) ? null : paypalUsername.Trim(),
            url = string.IsNullOrEmpty(paypalUsername) ? null : $"https://paypal.me/{paypalUsername.Trim()}",
        },
        kofi = new
        {
            username = string.IsNullOrEmpty(kofiUsername) ? null : kofiUsername.Trim(),
            url = string.IsNullOrEmpty(kofiUsername) ? null : $"https://ko-fi.com/{kofiUsername.Trim()}",
        },
        wallets,
        milestones,
        customMessage = Environment.GetEnvironmentVariable("DANSTORE_DONATION_MESSAGE"),
    };
    cache.Set("donate_config", (object)donateConfig, CacheOptions(TimeSpan.FromSeconds(60)));
    return Results.Json(donateConfig);
});

// /api/donate/track — honor-system counter. Anyone can POST to increment.
// Accepts optional { amountUsd, method, message } but the counter is the
// only thing that actually matters server-side.
app.MapPost("/api/donate/track", async (HttpContext ctx) =>
{
    double? amountUsd = null;
    string? method = null;
    string? message = null;
    try
    {
        var body = await ctx.Request.ReadFromJsonAsync<TrackRequest>();
        if (body is not null)
        {
            amountUsd = SanitizeAmount(body.AmountUsd);
            method = Truncate(body.Method, 50);
            message = Truncate(body.Message, 280);
        }
    }
    catch
    {
        // Empty body is fine — just increment the counter.
    }

    var entry = ("anonymous", amountUsd, method, message, DateTime.UtcNow);
    long totalCount;
    double totalUsd;
    lock (supporterLock)
    {
        totalCount = Interlocked.Increment(ref donationCounter);
        if (amountUsd.HasValue) donationTotalUsd += amountUsd.Value;
        totalUsd = donationTotalUsd;
        recentSupporters.Enqueue(entry);
        while (recentSupporters.Count > 200) recentSupporters.TryDequeue(out _);
    }

    return Results.Json(new
    {
        ok = true,
        totalCount,
        totalUsd = Math.Round(totalUsd, 2),
    });
});

// /api/donate/leaderboard — public list of recent supporters (anonymous + opt-in).
app.MapGet("/api/donate/leaderboard", (HttpContext ctx) =>
{
    ctx.Response.Headers.CacheControl = "public, max-age=15, s-maxage=30, stale-while-revalidate=300";
    var entries = recentSupporters
        .OrderByDescending(e => e.AtUtc)
        .Take(20)
        .Select(e => new
        {
            name = e.Name,
            amountUsd = e.AmountUsd,
            method = e.Method,
            message = e.Message,
            timeAgo = HumanizeTimeAgo(e.AtUtc),
        })
        .ToList();
    long totalCount;
    double totalUsd;
    lock (supporterLock)
    {
        totalCount = Interlocked.Read(ref donationCounter);
        totalUsd = donationTotalUsd;
    }
    return Results.Json(new
    {
        totalCount,
        totalUsd = Math.Round(totalUsd, 2),
        recent = entries,
    });
});

// /api/donate/leaderboard POST — opt-in: donor submits their own entry.
app.MapPost("/api/donate/leaderboard", async (HttpContext ctx) =>
{
    try
    {
        var body = await ctx.Request.ReadFromJsonAsync<SupporterEntryRequest>();
        if (body is null || string.IsNullOrWhiteSpace(body.Name))
            return Results.BadRequest(new { error = "Name is required" });
        if (body.Name.Length > 50)
            return Results.BadRequest(new { error = "Name too long (max 50 chars)" });
        if (!string.IsNullOrEmpty(body.Message) && body.Message.Length > 280)
            return Results.BadRequest(new { error = "Message too long (max 280 chars)" });

        var amount = SanitizeAmount(body.AmountUsd);
        var entry = (body.Name.Trim(), amount, Truncate(body.Method, 50), Truncate(body.Message, 280), DateTime.UtcNow);
        lock (supporterLock)
        {
            Interlocked.Increment(ref donationCounter);
            if (amount.HasValue) donationTotalUsd += amount.Value;
            recentSupporters.Enqueue(entry);
            while (recentSupporters.Count > 200) recentSupporters.TryDequeue(out _);
        }
        return Results.Json(new { ok = true });
    }
    catch (Exception ex)
    {
        logger.LogWarning(ex, "Failed to record supporter entry");
        return Results.Problem(title: "Could not record supporter", statusCode: 500);
    }
});

// ============================================
// SEO: XML SITEMAP
// ============================================
// Generate XML sitemap for better search engine indexing.
// Includes static pages and can be extended with dynamic content.
app.MapGet("/sitemap.xml", () =>
{
    var baseUrl = "https://danstore-ms.vercel.app";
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
</urlset>";
    
    return Results.Content(xml, "application/xml");
});

// ============================================
// STARTUP
// ============================================
static string DetectArchitecture(string? moniker)
{
    if (string.IsNullOrEmpty(moniker)) return "neutral";
    var lower = moniker.ToLowerInvariant();
    if (lower.Contains("x64")) return "x64";
    if (lower.Contains("x86")) return "x86";
    if (lower.Contains("arm64")) return "arm64";
    if (lower.Contains("arm")) return "arm";
    return "neutral";
}

logger.LogInformation(
    "DanStore API v{Version} starting (rate limit: {Rate}/min, cache entries: {Cache}, " +
    "secret configured: {HasSecret}, CORS origins: {Origins}, OTel: enabled)",
    ApiVersion, rateLimitPerMinute, cacheEntryLimit,
    !string.IsNullOrEmpty(apiSecret),
    string.Join(", ", corsOrigins));

app.Run();

record BatchRequest(string[] Ids, string? Environment, string? Market, string? Lang);
record TrackRequest(double? AmountUsd, string? Method, string? Message);
record SupporterEntryRequest(string Name, double? AmountUsd, string? Method, string? Message);
