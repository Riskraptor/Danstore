using System.Net;
using System.Net.Sockets;
using System.Security.Authentication;
using DanStore.Core.Store;

namespace DanStore.Core.Platform;

/// <summary>
/// Can this PC reach the servers DanStore needs, and if not, why: no
/// internet, the hosts file or a DNS filter blocking them, broken secure
/// connections, or a clock so far off that certificates look invalid.
/// </summary>
public sealed class NetworkCheck
{
    private readonly HttpMessageHandler? _handler;
    private readonly Func<string, CancellationToken, Task<IPAddress[]>> _resolve;
    private readonly Func<string?> _readHosts;
    private readonly Func<DateTime> _now;

    public NetworkCheck(
        HttpMessageHandler? handler = null,
        Func<string, CancellationToken, Task<IPAddress[]>>? resolve = null,
        Func<string?>? readHosts = null,
        Func<DateTime>? utcNow = null)
    {
        _handler = handler;
        _resolve = resolve ?? Dns.GetHostAddressesAsync;
        _readHosts = readHosts ?? ReadSystemHosts;
        _now = utcNow ?? (() => DateTime.UtcNow);
    }

    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(15);

    /// <summary>How far off the clock may be before secure connections start failing.</summary>
    public static TimeSpan ClockTolerance { get; } = TimeSpan.FromMinutes(5);

    public async Task<IReadOnlyList<SystemCheckItem>> RunAsync(CancellationToken ct)
    {
        var (lookup, reachable) = await LookUpAsync(ct).ConfigureAwait(false);
        var items = new List<SystemCheckItem> { lookup };
        if (reachable.Count == 0) return items;

        using var client = new HttpClient(_handler ?? StoreHttp.CreateHandler(), disposeHandler: _handler is null) { Timeout = Timeout };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("DanStore-Check/1.0");

        // All at once, so a PC whose firewall silently drops packets waits
        // one timeout (or two), not one per server.
        var probes = reachable.Select(ProbeUrl).ToList();
        var results = await Task.WhenAll(probes.Select(url => ProbeAsync(client, url, ct))).ConfigureAwait(false);

        // Plain HTTP's time first: it works even when the clock breaks HTTPS.
        var serverTime = results.Where(r => r.Url.StartsWith("http:", StringComparison.Ordinal)).Select(r => r.Date)
            .Concat(results.Select(r => r.Date)).FirstOrDefault(d => d is not null);
        var failures = results.Where(r => r.Failure is not null).Select(r => r.Failure!).ToList();
        var tlsFailed = results.Any(r => r.Tls);

        var clock = ClockItem(serverTime);
        if (failures.Count == 0)
        {
            items.Add(new("Connection to Microsoft", CheckStatus.Ok, "Secure connections work"));
        }
        else
        {
            var hint = tlsFailed && clock is { Status: not CheckStatus.Ok }
                ? " This PC's clock is the likely cause."
                : tlsFailed
                    ? " The cause may be a proxy, antivirus or VPN that checks secure connections, or missing root certificates."
                    : " A firewall, proxy or VPN may be in the way.";
            // Some servers answering and others not (twice) is more often a
            // passing hiccup than something on this PC: worth knowing, not a blocker.
            var status = tlsFailed || failures.Count == probes.Count ? CheckStatus.Problem : CheckStatus.Warning;
            items.Add(new("Connection to Microsoft", status, string.Join("; ", failures) + "." + hint));
        }
        if (clock is not null) items.Add(clock);
        return items;
    }

    /// <summary>A short explanation of why Microsoft's servers can't be reached, or null when nothing obvious is wrong.</summary>
    public async Task<(string Explanation, WindowsFix? Fix)?> ExplainAsync(CancellationToken ct)
    {
        try
        {
            var (lookup, _) = await LookUpAsync(ct).ConfigureAwait(false);
            return lookup.Status == CheckStatus.Ok ? null : (lookup.Detail, lookup.Fix);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            return null;
        }
    }

    private async Task<(SystemCheckItem Item, List<string> Reachable)> LookUpAsync(CancellationToken ct)
    {
        const string title = "Microsoft's Store servers";
        var hosts = HostsFile.StoreHosts;
        var lookups = await Task.WhenAll(hosts.Select(async host =>
        {
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(Timeout);
                return new Lookup(host, await _resolve(host, timeout.Token).ConfigureAwait(false));
            }
            catch (Exception ex) when (ex is SocketException or ArgumentException || (ex is OperationCanceledException && !ct.IsCancellationRequested))
            {
                return new Lookup(host, []);
            }
        })).ConfigureAwait(false);

        var hostsEntries = HostsFile.FindEntries(_readHosts() ?? "", hosts);
        var inHostsFile = hostsEntries.Select(e => e.Host).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var sinkholed = lookups.Where(l => l.Addresses.Length > 0 && l.Addresses.All(HostsFile.IsSinkhole)).Select(l => l.Host).ToList();
        var unresolved = lookups.Where(l => l.Addresses.Length == 0).Select(l => l.Host).ToList();
        var reachable = lookups.Where(l => l.Addresses.Length > 0 && !l.Addresses.All(HostsFile.IsSinkhole)).Select(l => l.Host).ToList();

        if (inHostsFile.Count > 0)
        {
            return (new SystemCheckItem(title, CheckStatus.Problem,
                $"This PC's hosts file blocks Microsoft's Store servers. DanStore needs {string.Join(", ", inHostsFile)} to find and download apps.",
                WindowsFix.HostsFile), reachable);
        }
        if (sinkholed.Count > 0)
        {
            return (new SystemCheckItem(title, CheckStatus.Problem,
                $"Your DNS server or a filter blocks Microsoft's Store servers. Allow {string.Join(", ", sinkholed)} where {(sinkholed.Count == 1 ? "it's" : "they're")} blocked: Pi-hole, AdGuard, NextDNS, a router or an antivirus setting."),
                reachable);
        }
        if (unresolved.Count == hosts.Count)
        {
            return (new SystemCheckItem(title, CheckStatus.Problem, "This PC can't find Microsoft's servers. Check that it's connected to the internet."), reachable);
        }
        if (unresolved.Count > 0)
        {
            return (new SystemCheckItem(title, CheckStatus.Problem, $"This PC can't find some of Microsoft's servers. Its DNS server may be filtering {string.Join(", ", unresolved)}."), reachable);
        }
        return (new SystemCheckItem(title, CheckStatus.Ok, "Found and not blocked"), reachable);
    }

    private readonly record struct Lookup(string Host, IPAddress[] Addresses);

    private SystemCheckItem? ClockItem(DateTimeOffset? serverTime)
    {
        if (serverTime is not { } server) return null;
        var skew = _now() - server.UtcDateTime;
        var off = skew.Duration();
        if (off <= ClockTolerance) return new("Clock", CheckStatus.Ok, "Right");
        var amount = off.TotalDays >= 2 ? $"{off.TotalDays:0} days" : off.TotalHours >= 2 ? $"{off.TotalHours:0} hours" : $"{off.TotalMinutes:0} minutes";
        return new("Clock", CheckStatus.Problem,
            $"This PC's clock is {amount} {(skew > TimeSpan.Zero ? "ahead" : "behind")}. Secure connections fail until it's right. Turn on \"Set time automatically\" in Windows Settings > Time & language. The Windows Time service must be on.");
    }

    private sealed record Probe(string Url, DateTimeOffset? Date, string? Failure, bool Tls);

    private async Task<Probe> ProbeAsync(HttpClient client, string url, CancellationToken ct)
    {
        var host = new Uri(url).Host;
        string? failure = null;
        // A second try before blaming the network: one slow answer (a busy
        // server, a Wi-Fi hiccup) isn't a problem with this PC.
        for (var attempt = 1; attempt <= 2; attempt++)
        {
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Head, url);
                using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                return new(url, response.Headers.Date, null, false);
            }
            catch (HttpRequestException ex) when (Find<AuthenticationException>(ex) is { } tls)
            {
                // Certificates don't fix themselves on a retry.
                return new(url, null, $"{host}: the secure connection failed ({tls.Message})", true);
            }
            catch (HttpRequestException ex)
            {
                failure = $"{host}: {ex.Message}";
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                failure = $"{host}: no answer within {Timeout.TotalSeconds:0} seconds";
            }
        }
        return new(url, null, failure, false);
    }

    private static string ProbeUrl(string host) =>
        host.Contains(".dl.delivery.", StringComparison.Ordinal) || host.StartsWith("dl.delivery.", StringComparison.Ordinal)
            ? $"http://{host}/"
            : $"https://{host}/";

    private static T? Find<T>(Exception ex) where T : Exception
    {
        for (Exception? e = ex; e is not null; e = e.InnerException)
        {
            if (e is T match) return match;
        }
        return null;
    }

    private static string? ReadSystemHosts()
    {
        try
        {
            var path = OperatingSystem.IsWindows() ? HostsFile.DefaultPath : "/etc/hosts";
            return File.Exists(path) ? File.ReadAllText(path) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}

/// <summary>"Check this PC": Windows settings, the network, and free space.</summary>
public static class PcCheck
{
    public static async Task<IReadOnlyList<SystemCheckItem>> RunAsync(IPlatform platform, NetworkCheck network, CancellationToken ct)
    {
        var windows = SafeAsync(() => platform.CheckAsync(ct), "Windows settings");
        var net = SafeAsync(() => network.RunAsync(ct), "Network");
        var items = new List<SystemCheckItem>();
        items.AddRange(await windows.ConfigureAwait(false));
        items.Add(SpaceItem());
        items.AddRange(await net.ConfigureAwait(false));
        return items;
    }

    private static async Task<IReadOnlyList<SystemCheckItem>> SafeAsync(Func<Task<IReadOnlyList<SystemCheckItem>>> run, string title)
    {
        try
        {
            return await run().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.Warn($"{title} check failed: {Log.Causes(ex)}");
            return [new SystemCheckItem(title, CheckStatus.Warning, $"Couldn't be checked: {ex.Message}")];
        }
    }

    private static SystemCheckItem SpaceItem()
    {
        var drive = OperatingSystem.IsWindows() ? Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\" : "/";
        var title = $"Free space on {drive.TrimEnd('\\')}";
        if (Downloads.DiskSpace.FreeBytes(drive) is not { } free) return new(title, CheckStatus.Ok, "Couldn't be measured");
        var text = $"{PackageNames.FormatSize(free)} free";
        return free < 1L << 30
            ? new(title, CheckStatus.Problem, $"{text}. Windows installs apps here and needs room to unpack them.")
            : free < 5L << 30
                ? new(title, CheckStatus.Warning, $"{text}. Large apps may not fit.")
                : new(title, CheckStatus.Ok, text);
    }
}
