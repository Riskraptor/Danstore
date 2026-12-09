using System.Collections.Concurrent;
using System.Diagnostics;

namespace DanStore.Core.Store;

/// <summary>
/// Opens connections to hosts ahead of time with one small request each, so
/// the first real request doesn't wait for a connect and a handshake (which
/// can take seconds on a network that drops packets). It remembers which
/// hosts it opened lately: asking again within <see cref="Interval"/> sends
/// nothing, so it can be called every time a page opens.
/// </summary>
internal sealed class ConnectionWarmer(Func<Uri, CancellationToken, Task> open, TimeSpan? interval = null)
{
    /// <summary>
    /// How long an opened connection is trusted to still be there. Pooled
    /// connections are kept for 10 minutes idle (see <see cref="StoreHttp.CreateHandler"/>),
    /// so a couple of minutes is safely inside that.
    /// </summary>
    public TimeSpan Interval { get; } = interval ?? TimeSpan.FromMinutes(2);

    private readonly ConcurrentDictionary<string, long> _opened = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Opens each host's connection once (one per origin, however many addresses point there). Never throws.</summary>
    public Task WarmAsync(IEnumerable<Uri> hosts, CancellationToken ct)
    {
        var now = Stopwatch.GetTimestamp();
        var origins = hosts
            .Where(h => h.IsAbsoluteUri && (h.Scheme == Uri.UriSchemeHttp || h.Scheme == Uri.UriSchemeHttps))
            .Select(h => new Uri(h.GetLeftPart(UriPartial.Authority) + "/"))
            .DistinctBy(o => o.AbsoluteUri, StringComparer.OrdinalIgnoreCase)
            .Where(o => Claim(o.AbsoluteUri, now))
            .ToList();
        if (origins.Count == 0) return Task.CompletedTask;
        return Task.WhenAll(origins.Select(async origin =>
        {
            try
            {
                await open(origin, ct).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                // No head start this time; let the next call try again.
                _opened.TryRemove(origin.AbsoluteUri, out _);
                Log.Info($"Couldn't open a connection to {origin.Host} ahead of time: {Log.Causes(ex)}");
            }
        }));
    }

    /// <summary>True when this origin wasn't opened within <see cref="Interval"/>; marks it opened now.</summary>
    private bool Claim(string origin, long now)
    {
        while (true)
        {
            if (!_opened.TryGetValue(origin, out var last))
            {
                if (_opened.TryAdd(origin, now)) return true;
                continue;
            }
            if (Stopwatch.GetElapsedTime(last, now) < Interval) return false;
            if (_opened.TryUpdate(origin, now, last)) return true;
        }
    }
}
