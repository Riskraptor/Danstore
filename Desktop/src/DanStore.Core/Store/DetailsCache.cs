namespace DanStore.Core.Store;

/// <summary>
/// App pages fetched a moment ago, or being fetched now, so opening one is
/// quick: search results and pointer hovers start the fetch early, and going
/// back to a page reuses it. Entries live for a few minutes; a fetch that
/// fails or finds nothing is forgotten, so the next visit asks again.
/// <para>
/// One fetch per product is shared by everyone who wants it. Cancelling a
/// <see cref="GetAsync"/> only stops that caller waiting; the fetch carries on
/// for the others (it is bounded by the HTTP timeout).
/// </para>
/// </summary>
public sealed class DetailsCache
{
    private readonly Func<string, CancellationToken, Task<AppDetails?>> _fetch;
    private readonly Func<DateTime> _utcNow;
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _lock = new();
    private int _prefetching;

    public DetailsCache(Func<string, CancellationToken, Task<AppDetails?>> fetch, TimeSpan? keepFor = null, int capacity = 64, int maxPrefetches = 3, Func<DateTime>? utcNow = null)
    {
        _fetch = fetch;
        KeepFor = keepFor ?? TimeSpan.FromMinutes(10);
        Capacity = Math.Max(1, capacity);
        MaxPrefetches = Math.Max(0, maxPrefetches);
        _utcNow = utcNow ?? (() => DateTime.UtcNow);
    }

    public TimeSpan KeepFor { get; }
    public int Capacity { get; }

    /// <summary>How many guesses (<see cref="Prefetch"/>) may run at once; more are dropped.</summary>
    public int MaxPrefetches { get; }

    public int Count
    {
        get { lock (_lock) return _entries.Count; }
    }

    /// <summary>The page, if it has already arrived and is still recent.</summary>
    public bool TryGet(string productId, out AppDetails details)
    {
        lock (_lock)
        {
            if (Live(productId) is { Task.IsCompletedSuccessfully: true } entry && entry.Task.Result is { } d)
            {
                details = d;
                return true;
            }
        }
        details = null!;
        return false;
    }

    /// <summary>The page: from memory, from a fetch already under way, or fetched now.</summary>
    public Task<AppDetails?> GetAsync(string productId, CancellationToken ct)
    {
        Task<AppDetails?> task;
        lock (_lock) task = (Live(productId) ?? Start(productId, prefetch: false)).Task;
        return task.IsCompleted ? task : task.WaitAsync(ct);
    }

    /// <summary>Starts fetching a page the user will probably open. Returns false when it was dropped.</summary>
    public bool Prefetch(string productId)
    {
        if (string.IsNullOrWhiteSpace(productId)) return false;
        lock (_lock)
        {
            if (Live(productId) is not null) return true;
            if (_prefetching >= MaxPrefetches) return false;
            Start(productId, prefetch: true);
            return true;
        }
    }

    public void Forget(string productId)
    {
        lock (_lock) _entries.Remove(productId);
    }

    public void Clear()
    {
        lock (_lock) _entries.Clear();
    }

    // Callers hold _lock.
    private Entry? Live(string productId)
    {
        if (!_entries.TryGetValue(productId, out var entry)) return null;
        if (entry.Task.IsCompleted && _utcNow() - entry.Started > KeepFor)
        {
            _entries.Remove(productId);
            return null;
        }
        return entry;
    }

    // Callers hold _lock.
    private Entry Start(string productId, bool prefetch)
    {
        if (_entries.Count >= Capacity) DropOldest();
        if (prefetch) _prefetching++;
        Task<AppDetails?> task;
        try
        {
            task = _fetch(productId, CancellationToken.None);
        }
        catch (Exception ex)
        {
            task = Task.FromException<AppDetails?>(ex);
        }
        var entry = new Entry(task, _utcNow());
        _entries[productId] = entry;
        _ = task.ContinueWith(t =>
        {
            lock (_lock)
            {
                if (prefetch) _prefetching--;
                // Don't keep failures or "not found": the next visit should ask again.
                if (!t.IsCompletedSuccessfully || t.Result is null)
                {
                    if (_entries.TryGetValue(productId, out var current) && current == entry) _entries.Remove(productId);
                }
            }
            if (t.IsFaulted) _ = t.Exception; // observed: the caller who waits sees it, a guess doesn't need to
        }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        return entry;
    }

    // Callers hold _lock.
    private void DropOldest()
    {
        var oldest = _entries.Where(e => e.Value.Task.IsCompleted).OrderBy(e => e.Value.Started).Select(e => e.Key).FirstOrDefault()
            ?? _entries.OrderBy(e => e.Value.Started).First().Key;
        _entries.Remove(oldest);
    }

    private sealed record Entry(Task<AppDetails?> Task, DateTime Started);
}
