namespace StoreAPI.Hosting;

/// <summary>Where and how often the keep-alive pings, or no target when it is off.</summary>
public sealed record KeepAliveOptions(Uri? Target, TimeSpan Interval)
{
    /// <summary>Render stops a free instance after 15 idle minutes; stay safely under that.</summary>
    public static readonly TimeSpan MaxInterval = TimeSpan.FromMinutes(14);

    public bool Enabled => Target is not null;

    /// <summary>
    /// Reads the configuration. On Render, RENDER_EXTERNAL_URL (set by Render
    /// for every web service) turns the keep-alive on with no setup;
    /// DANSTORE_KEEPALIVE_URL points it elsewhere, DANSTORE_KEEPALIVE=false
    /// turns it off, and DANSTORE_KEEPALIVE_MINUTES changes the interval.
    /// </summary>
    public static KeepAliveOptions FromEnvironment(Func<string, string?> env)
    {
        var interval = int.TryParse(env("DANSTORE_KEEPALIVE_MINUTES"), out var minutes)
            ? TimeSpan.FromMinutes(Math.Clamp(minutes, 1, (int)MaxInterval.TotalMinutes))
            : TimeSpan.FromMinutes(10);

        var switchValue = env("DANSTORE_KEEPALIVE")?.Trim().ToLowerInvariant();
        if (switchValue is "false" or "0" or "off" or "no") return new KeepAliveOptions(null, interval);

        var raw = env("DANSTORE_KEEPALIVE_URL")?.Trim();
        if (string.IsNullOrEmpty(raw) && env("RENDER_EXTERNAL_URL")?.Trim() is { Length: > 0 } external)
            raw = external.TrimEnd('/') + "/health/live";

        return Uri.TryCreate(raw, UriKind.Absolute, out var target)
               && (target.Scheme == Uri.UriSchemeHttps || target.Scheme == Uri.UriSchemeHttp)
            ? new KeepAliveOptions(target, interval)
            : new KeepAliveOptions(null, interval);
    }
}

/// <summary>
/// Keeps the API warm on hosts that put idle instances to sleep. Render's
/// free plan stops a web service after 15 minutes without inbound traffic,
/// and the next visitor then waits for a cold start. A request to the
/// service's own public URL travels through Render's edge, so it counts as
/// inbound traffic and the instance stays up.
/// </summary>
public sealed class KeepAliveService : BackgroundService
{
    private readonly KeepAliveOptions _options;
    private readonly ILogger<KeepAliveService> _logger;
    private readonly HttpClient _http;

    /// <summary>When the last ping succeeded (UTC), for the /health report.</summary>
    public static DateTime? LastSuccessUtc { get; private set; }

    public KeepAliveService(KeepAliveOptions options, ILogger<KeepAliveService> logger, HttpMessageHandler? handler = null)
    {
        _options = options;
        _logger = logger;
        _http = handler is null ? new HttpClient() : new HttpClient(handler);
        _http.Timeout = TimeSpan.FromSeconds(30);
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("DanStore-KeepAlive/1.0");
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_options.Enabled)
        {
            _logger.LogInformation("Keep-alive is off (no public URL configured)");
            return;
        }

        _logger.LogInformation("Keep-alive: pinging {Target} every {Minutes} min", _options.Target, _options.Interval.TotalMinutes);
        using var timer = new PeriodicTimer(_options.Interval);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                await PingOnceAsync(stoppingToken);
            }
        }
        catch (OperationCanceledException)
        {
            // Shutting down.
        }
    }

    /// <summary>Sends one ping. A failure is logged and retried on the next tick.</summary>
    public async Task<bool> PingOnceAsync(CancellationToken cancellationToken)
    {
        if (_options.Target is null) return false;
        try
        {
            using var response = await _http.GetAsync(_options.Target, cancellationToken);
            if (response.IsSuccessStatusCode)
            {
                LastSuccessUtc = DateTime.UtcNow;
                _logger.LogDebug("Keep-alive ping returned {Status}", (int)response.StatusCode);
                return true;
            }
            _logger.LogWarning("Keep-alive ping returned {Status}", (int)response.StatusCode);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "Keep-alive ping failed");
        }
        return false;
    }

    public override void Dispose()
    {
        _http.Dispose();
        base.Dispose();
    }
}
