using System.Diagnostics.CodeAnalysis;

namespace DanStore.Core.Store;

/// <summary>What to download for an app on this PC, and when that was found out.</summary>
public sealed record ResolvedPlan(InstallSource Source, DateTime ResolvedUtc);

/// <summary>
/// Install plans found ahead of time (when an app page opens, or when the
/// update check finds updates), so Install and Update can start downloading
/// at once instead of first asking the Store which files this PC needs.
/// <para>
/// One search per app at a time: an install that comes while its plan is
/// still being found waits for that search instead of starting another.
/// Plans are kept for <see cref="Lifetime"/>, a little less than the hour
/// their signed download links stay good; an older plan is found again.
/// Searches started in the background run a few at a time and can be called
/// off while they wait their turn.
/// </para>
/// </summary>
public sealed class ResolvedPlanCache
{
    /// <summary>How long a plan's download links are trusted.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(45);

    private const int NotStarted = 0, Running = 1, CalledOff = 2;

    private readonly object _gate = new();
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim _background;
    private readonly Func<DateTime> _clock;

    /// <param name="clock">The current UTC time (replaceable for tests).</param>
    /// <param name="backgroundSearches">How many background searches may run at once.</param>
    public ResolvedPlanCache(Func<DateTime>? clock = null, int backgroundSearches = 2)
    {
        _clock = clock ?? (() => DateTime.UtcNow);
        _background = new SemaphoreSlim(Math.Max(1, backgroundSearches));
    }

    public DateTime UtcNow => _clock();

    /// <summary>A plan depends on the app, the Store region, the processor and the preferred install scope.</summary>
    public static string Key(string productId, StoreMarket market, string architecture, bool preferUserScope) =>
        $"{productId.Trim().ToUpperInvariant()}|{market.Market}-{market.Language}|{architecture.ToLowerInvariant()}|{(preferUserScope ? "user" : "machine")}";

    /// <summary>True while a plan found at <paramref name="resolvedUtc"/> can still be used.</summary>
    public bool IsFresh(DateTime resolvedUtc) => _clock() - resolvedUtc < Lifetime;

    /// <summary>A plan that is ready and still fresh.</summary>
    public bool TryGet(string key, [NotNullWhen(true)] out ResolvedPlan? plan)
    {
        lock (_gate)
        {
            if (_entries.TryGetValue(key, out var entry) && entry.Plan is { } ready)
            {
                if (IsFresh(ready.ResolvedUtc))
                {
                    plan = ready;
                    return true;
                }
                _entries.Remove(key);
            }
        }
        plan = null;
        return false;
    }

    /// <summary>True when a fresh plan is ready or being found.</summary>
    public bool Contains(string key)
    {
        lock (_gate)
        {
            return _entries.TryGetValue(key, out var entry) && (entry.Plan is null ? entry.State != CalledOff : IsFresh(entry.Plan.ResolvedUtc));
        }
    }

    /// <summary>
    /// The plan for <paramref name="key"/>: a fresh one that is ready, the one
    /// being found right now, or a new search started straight away (ahead of
    /// any background searches still waiting their turn).
    /// </summary>
    public async Task<ResolvedPlan> GetAsync(string key, Func<CancellationToken, Task<InstallSource>> resolve, CancellationToken ct)
    {
        Entry entry;
        bool start;
        lock (_gate)
        {
            if (!_entries.TryGetValue(key, out entry!) || entry.State == CalledOff || entry.Plan is { } old && !IsFresh(old.ResolvedUtc))
            {
                entry = new Entry(resolve);
                _entries[key] = entry;
            }
            start = entry.State == NotStarted;
            if (start) entry.State = Running;
        }
        if (start) _ = Task.Run(() => RunAsync(key, entry), CancellationToken.None);
        return await entry.Done.Task.WaitAsync(ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Finds the plan in the background unless it is ready or on its way.
    /// Cancelling <paramref name="ct"/> calls the search off only while it
    /// waits its turn; once it runs, it finishes (someone may be waiting).
    /// </summary>
    public void Prefetch(string key, Func<CancellationToken, Task<InstallSource>> resolve, CancellationToken ct = default)
    {
        Entry entry;
        lock (_gate)
        {
            if (_entries.TryGetValue(key, out var existing) && existing.State != CalledOff
                && (existing.Plan is null || IsFresh(existing.Plan.ResolvedUtc))) return;
            entry = new Entry(resolve);
            _entries[key] = entry;
        }
        _ = QueueAsync(key, entry, ct);
    }

    /// <summary>
    /// The plan for <paramref name="key"/> once it is found, without starting
    /// or hurrying a search: null when none is ready or on its way.
    /// </summary>
    public Task<ResolvedPlan>? WhenFound(string key)
    {
        lock (_gate)
        {
            if (!_entries.TryGetValue(key, out var entry) || entry.State == CalledOff) return null;
            if (entry.Plan is { } ready) return IsFresh(ready.ResolvedUtc) ? Task.FromResult(ready) : null;
            return entry.Done.Task;
        }
    }

    /// <summary>Forgets a plan (its links stopped working, or installing with it failed), so the next install finds it again.</summary>
    public void Invalidate(string key)
    {
        lock (_gate) _entries.Remove(key);
    }

    private async Task QueueAsync(string key, Entry entry, CancellationToken ct)
    {
        try
        {
            await _background.WaitAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            var calledOff = false;
            lock (_gate)
            {
                if (entry.State == NotStarted)
                {
                    entry.State = CalledOff;
                    calledOff = true;
                    if (_entries.TryGetValue(key, out var current) && current == entry) _entries.Remove(key);
                }
            }
            if (calledOff) entry.Done.TrySetCanceled(ct);
            return;
        }
        try
        {
            bool start;
            lock (_gate)
            {
                start = entry.State == NotStarted;
                if (start) entry.State = Running;
            }
            // An install may have started it already, without waiting its turn.
            if (start) await RunAsync(key, entry).ConfigureAwait(false);
        }
        finally
        {
            _background.Release();
        }
    }

    private async Task RunAsync(string key, Entry entry)
    {
        try
        {
            // Not tied to whoever asked first: others may be waiting for it too.
            var source = await entry.Resolve(CancellationToken.None).ConfigureAwait(false);
            var plan = new ResolvedPlan(source, _clock());
            lock (_gate) entry.Plan = plan;
            entry.Done.TrySetResult(plan);
        }
        catch (Exception ex)
        {
            // A failed search isn't kept: the next install tries again.
            lock (_gate)
            {
                if (_entries.TryGetValue(key, out var current) && current == entry) _entries.Remove(key);
            }
            entry.Done.TrySetException(ex);
        }
    }

    private sealed class Entry
    {
        public Entry(Func<CancellationToken, Task<InstallSource>> resolve)
        {
            Resolve = resolve;
            // A background search nobody waited for may fail; that is not an unhandled error.
            _ = Done.Task.ContinueWith(static t => _ = t.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
        }

        public Func<CancellationToken, Task<InstallSource>> Resolve { get; }
        public TaskCompletionSource<ResolvedPlan> Done { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int State { get; set; }
        public ResolvedPlan? Plan { get; set; }
    }
}
