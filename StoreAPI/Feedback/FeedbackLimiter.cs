namespace StoreAPI.Feedback;

/// <summary>
/// Spam limits, held in memory on the single instance: 5 reports per client
/// per rolling hour, 20 per client per rolling day and 300 in total per
/// rolling day. It also remembers the last 1,000 report ids for 24 hours so
/// a double-click, or an app re-sending after a timeout that actually
/// succeeded, is never filed twice.
/// </summary>
public sealed class FeedbackLimiter(TimeProvider time)
{
    public const int PerClientPerHour = 5;
    public const int PerClientPerDay = 20;
    public const int TotalPerDay = 300;
    public const int RememberedIds = 1000;

    private static readonly TimeSpan Hour = TimeSpan.FromHours(1);
    private static readonly TimeSpan Day = TimeSpan.FromHours(24);
    private const int SweepAbove = 2000;

    private readonly object _gate = new();
    private readonly Dictionary<string, List<DateTimeOffset>> _clients = new();
    private readonly List<DateTimeOffset> _all = new();
    private readonly Dictionary<string, DateTimeOffset> _ids = new();
    private readonly Queue<(string Id, DateTimeOffset At)> _idOrder = new();

    /// <summary>Counts one report for this client, or says how long to wait.</summary>
    public bool TryAcquire(string clientKey, out TimeSpan retryAfter)
    {
        lock (_gate)
        {
            var now = time.GetUtcNow();
            Drop(_all, now - Day);
            if (_clients.Count > SweepAbove) Sweep(now);

            if (!_clients.TryGetValue(clientKey, out var mine))
                _clients[clientKey] = mine = new List<DateTimeOffset>();
            Drop(mine, now - Day);

            var wait = TimeSpan.Zero;
            if (_all.Count >= TotalPerDay)
                wait = Max(wait, _all[0] + Day - now);
            if (mine.Count >= PerClientPerDay)
                wait = Max(wait, mine[0] + Day - now);
            var inLastHour = mine.Where(t => t > now - Hour).ToList();
            if (inLastHour.Count >= PerClientPerHour)
                wait = Max(wait, inLastHour[inLastHour.Count - PerClientPerHour] + Hour - now);

            if (wait > TimeSpan.Zero)
            {
                retryAfter = wait < TimeSpan.FromSeconds(1) ? TimeSpan.FromSeconds(1) : wait;
                if (mine.Count == 0) _clients.Remove(clientKey);
                return false;
            }

            mine.Add(now);
            _all.Add(now);
            retryAfter = TimeSpan.Zero;
            return true;
        }
    }

    /// <summary>
    /// Gives back the client's most recent count (and the matching global one)
    /// when a report could not be delivered, so a GitHub outage never uses up
    /// anyone's allowance.
    /// </summary>
    public void Release(string clientKey)
    {
        lock (_gate)
        {
            if (!_clients.TryGetValue(clientKey, out var mine) || mine.Count == 0) return;
            var at = mine[^1];
            mine.RemoveAt(mine.Count - 1);
            if (mine.Count == 0) _clients.Remove(clientKey);
            var i = _all.LastIndexOf(at);
            if (i >= 0) _all.RemoveAt(i);
        }
    }

    /// <summary>True when this report id was already handled; otherwise remembers it.</summary>
    public bool SeenRecently(string reportId)
    {
        lock (_gate)
        {
            var now = time.GetUtcNow();
            Evict(now);
            if (_ids.ContainsKey(reportId)) return true;
            _ids[reportId] = now;
            _idOrder.Enqueue((reportId, now));
            Evict(now);
            return false;
        }
    }

    /// <summary>Forgets an id, so a report that failed to send can be sent again.</summary>
    public void Forget(string reportId)
    {
        lock (_gate) _ids.Remove(reportId);
    }

    private void Evict(DateTimeOffset now)
    {
        while (_idOrder.Count > 0
               && (_idOrder.Count > RememberedIds || _idOrder.Peek().At <= now - Day))
        {
            var (id, at) = _idOrder.Dequeue();
            // An id forgotten and then remembered again has a newer entry.
            if (_ids.TryGetValue(id, out var current) && current == at) _ids.Remove(id);
        }
    }

    private void Sweep(DateTimeOffset now)
    {
        foreach (var (key, queue) in _clients.ToList())
        {
            Drop(queue, now - Day);
            if (queue.Count == 0) _clients.Remove(key);
        }
    }

    private static void Drop(List<DateTimeOffset> list, DateTimeOffset before) =>
        list.RemoveAll(t => t <= before);

    private static TimeSpan Max(TimeSpan a, TimeSpan b) => a > b ? a : b;
}
