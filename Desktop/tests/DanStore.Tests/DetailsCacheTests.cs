using System.Collections.Concurrent;
using DanStore.Core.Store;

namespace DanStore.Tests;

public sealed class DetailsCacheTests
{
    private DateTime _now = new(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);
    private readonly ConcurrentDictionary<string, TaskCompletionSource<AppDetails?>> _pending = new();
    private readonly ConcurrentQueue<string> _fetches = new();

    private static AppDetails Page(string id) => new() { ProductId = id, Title = "App " + id };

    /// <summary>A fetch that waits until the test answers it.</summary>
    private Task<AppDetails?> Fetch(string id, CancellationToken ct)
    {
        _fetches.Enqueue(id);
        return _pending.GetOrAdd(id, _ => new TaskCompletionSource<AppDetails?>(TaskCreationOptions.RunContinuationsAsynchronously)).Task;
    }

    private void Answer(string id, AppDetails? page)
    {
        Assert.True(_pending.TryRemove(id, out var tcs));
        tcs.SetResult(page);
    }

    private void Fail(string id, Exception error)
    {
        Assert.True(_pending.TryRemove(id, out var tcs));
        tcs.SetException(error);
    }

    private DetailsCache Cache(int capacity = 64, int maxPrefetches = 3) =>
        new(Fetch, TimeSpan.FromMinutes(10), capacity, maxPrefetches, () => _now);

    [Fact]
    public async Task One_fetch_is_shared_and_a_revisit_is_instant()
    {
        var cache = Cache();
        var first = cache.GetAsync("A", CancellationToken.None);
        var second = cache.GetAsync("a", CancellationToken.None);
        Assert.False(cache.TryGet("A", out _));

        Answer("A", Page("A"));

        Assert.Equal("A", (await first)?.ProductId);
        Assert.Same(await first, await second);
        Assert.True(cache.TryGet("A", out var again));
        Assert.Same(await first, again);
        Assert.True(cache.GetAsync("A", CancellationToken.None).IsCompletedSuccessfully);
        Assert.Single(_fetches);
    }

    [Fact]
    public async Task Pages_expire()
    {
        var cache = Cache();
        var task = cache.GetAsync("A", CancellationToken.None);
        Answer("A", Page("A"));
        await task;

        _now += TimeSpan.FromMinutes(11);

        Assert.False(cache.TryGet("A", out _));
        _ = cache.GetAsync("A", CancellationToken.None);
        Assert.Equal(2, _fetches.Count);
    }

    [Fact]
    public async Task Failures_and_missing_pages_are_not_kept()
    {
        var cache = Cache();
        var failing = cache.GetAsync("A", CancellationToken.None);
        Fail("A", new StoreServiceException("HTTP 500"));
        await Assert.ThrowsAsync<StoreServiceException>(() => failing);

        var missing = cache.GetAsync("B", CancellationToken.None);
        Answer("B", null);
        Assert.Null(await missing);

        await WaitUntil(() => cache.Count == 0);
        _ = cache.GetAsync("A", CancellationToken.None);
        _ = cache.GetAsync("B", CancellationToken.None);
        Assert.Equal(4, _fetches.Count);
    }

    [Fact]
    public async Task Giving_up_waiting_does_not_cancel_the_fetch_for_others()
    {
        var cache = Cache();
        using var cts = new CancellationTokenSource();
        var impatient = cache.GetAsync("A", cts.Token);
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => impatient);

        var patient = cache.GetAsync("A", CancellationToken.None);
        Answer("A", Page("A"));

        Assert.Equal("A", (await patient)?.ProductId);
        Assert.Single(_fetches);
    }

    [Fact]
    public async Task Only_a_few_guesses_run_at_once()
    {
        var cache = Cache(maxPrefetches: 2);
        Assert.True(cache.Prefetch("A"));
        Assert.True(cache.Prefetch("B"));
        Assert.False(cache.Prefetch("C"));
        Assert.True(cache.Prefetch("A")); // already on its way
        Assert.Equal(["A", "B"], _fetches);

        Answer("A", Page("A"));
        await WaitUntil(() => cache.TryGet("A", out _));
        await WaitUntil(() => cache.Prefetch("C"));
        Assert.Equal(["A", "B", "C"], _fetches);

        // Opening a page is never dropped, however many guesses are running.
        _ = cache.GetAsync("D", CancellationToken.None);
        Assert.Contains("D", _fetches);
    }

    [Fact]
    public async Task Old_pages_make_room_for_new_ones()
    {
        var cache = Cache(capacity: 2);
        foreach (var id in new[] { "A", "B", "C" })
        {
            var t = cache.GetAsync(id, CancellationToken.None);
            Answer(id, Page(id));
            await t;
            _now += TimeSpan.FromSeconds(1);
        }

        Assert.Equal(2, cache.Count);
        Assert.False(cache.TryGet("A", out _));
        Assert.True(cache.TryGet("C", out _));
    }

    [Fact]
    public async Task A_fetch_that_throws_straight_away_is_reported_and_forgotten()
    {
        var cache = new DetailsCache((_, _) => throw new InvalidOperationException("boom"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => cache.GetAsync("A", CancellationToken.None));
        await WaitUntil(() => cache.Count == 0);
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        for (var i = 0; i < 200 && !condition(); i++) await Task.Delay(10);
        Assert.True(condition());
    }
}
