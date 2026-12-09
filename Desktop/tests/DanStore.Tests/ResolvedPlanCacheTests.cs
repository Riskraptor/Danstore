using DanStore.Core.Store;

namespace DanStore.Tests;

public sealed class ResolvedPlanCacheTests
{
    private DateTime _now = new(2026, 12, 9, 12, 0, 0, DateTimeKind.Utc);

    private sealed record FakeSource(string Id) : InstallSource(Id, "Fake app")
    {
        public override long DownloadSize => 1000;
        public override string? Version => "1.0.0.0";
    }

    private ResolvedPlanCache Cache(int background = 2) => new(() => _now, background);

    private static Func<CancellationToken, Task<InstallSource>> Counting(Action count, string id = "9NBLGGH4QGHW") =>
        _ => { count(); return Task.FromResult<InstallSource>(new FakeSource(id)); };

    [Fact]
    public async Task A_plan_is_reused_until_its_links_are_too_old()
    {
        var cache = Cache();
        var searches = 0;
        var key = ResolvedPlanCache.Key("9nblggh4qghw", StoreMarket.UnitedStates, "x64", true);

        var first = await cache.GetAsync(key, Counting(() => searches++), CancellationToken.None);
        _now += TimeSpan.FromMinutes(44);
        var again = await cache.GetAsync(key, Counting(() => searches++), CancellationToken.None);
        Assert.Same(first, again);
        Assert.True(cache.TryGet(key, out _));
        Assert.Equal(1, searches);

        _now += TimeSpan.FromMinutes(2);
        Assert.False(cache.TryGet(key, out _));
        Assert.False(cache.Contains(key));
        var fresh = await cache.GetAsync(key, Counting(() => searches++), CancellationToken.None);
        Assert.NotSame(first, fresh);
        Assert.Equal(2, searches);
        Assert.Equal(_now, fresh.ResolvedUtc);
    }

    [Fact]
    public async Task An_invalidated_plan_is_found_again()
    {
        var cache = Cache();
        var searches = 0;
        await cache.GetAsync("k", Counting(() => searches++), CancellationToken.None);
        cache.Invalidate("k");
        Assert.False(cache.TryGet("k", out _));
        await cache.GetAsync("k", Counting(() => searches++), CancellationToken.None);
        Assert.Equal(2, searches);
    }

    [Fact]
    public async Task A_failed_search_is_not_kept()
    {
        var cache = Cache();
        var searches = 0;
        await Assert.ThrowsAsync<StoreServiceException>(() => cache.GetAsync("k", _ =>
        {
            searches++;
            throw new StoreServiceException("Windows Update didn't answer.");
        }, CancellationToken.None));
        Assert.False(cache.Contains("k"));

        await cache.GetAsync("k", Counting(() => searches++), CancellationToken.None);
        Assert.Equal(2, searches);
    }

    [Fact]
    public async Task One_search_serves_everyone_asking_at_the_same_time()
    {
        var cache = Cache();
        var searches = 0;
        var gate = new TaskCompletionSource<InstallSource>(TaskCreationOptions.RunContinuationsAsynchronously);
        Func<CancellationToken, Task<InstallSource>> resolve = _ => { Interlocked.Increment(ref searches); return gate.Task; };

        cache.Prefetch("k", resolve);
        var a = cache.GetAsync("k", resolve, CancellationToken.None);
        var b = cache.GetAsync("k", resolve, CancellationToken.None);
        Assert.True(cache.Contains("k"));
        gate.SetResult(new FakeSource("A"));

        Assert.Same(await a, await b);
        Assert.Equal(1, searches);
    }

    [Fact]
    public async Task Giving_up_waiting_does_not_call_off_the_search()
    {
        var cache = Cache();
        var searches = 0;
        var gate = new TaskCompletionSource<InstallSource>(TaskCreationOptions.RunContinuationsAsynchronously);
        Func<CancellationToken, Task<InstallSource>> resolve = _ => { Interlocked.Increment(ref searches); return gate.Task; };
        using var cts = new CancellationTokenSource();

        var waiting = cache.GetAsync("k", resolve, cts.Token);
        await cts.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);

        gate.SetResult(new FakeSource("A"));
        var plan = await cache.GetAsync("k", resolve, CancellationToken.None);
        Assert.Equal("A", plan.Source.ProductId);
        Assert.Equal(1, searches);
    }

    [Fact]
    public async Task Background_searches_wait_their_turn_but_an_install_does_not()
    {
        var cache = Cache(background: 1);
        var started = new List<string>();
        var slow = new TaskCompletionSource<InstallSource>(TaskCreationOptions.RunContinuationsAsynchronously);
        Func<CancellationToken, Task<InstallSource>> Resolve(string id, Task<InstallSource>? wait = null) => _ =>
        {
            lock (started) started.Add(id);
            return wait ?? Task.FromResult<InstallSource>(new FakeSource(id));
        };

        cache.Prefetch("A", Resolve("A", slow.Task));
        cache.Prefetch("B", Resolve("B"));
        await WaitUntil(() => { lock (started) return started.Contains("A"); });
        await Task.Delay(50);
        lock (started) Assert.DoesNotContain("B", started);

        // Clicking Install on B doesn't wait for A's background search.
        var b = await cache.GetAsync("B", Resolve("B"), CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal("B", b.Source.ProductId);

        slow.SetResult(new FakeSource("A"));
        await cache.GetAsync("A", Resolve("A"), CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30));
        await Task.Delay(50);
        lock (started) Assert.Equal(["A", "B"], started);
    }

    [Fact]
    public async Task A_background_search_still_waiting_can_be_called_off()
    {
        var cache = Cache(background: 1);
        var started = new List<string>();
        var slow = new TaskCompletionSource<InstallSource>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var leftPage = new CancellationTokenSource();

        cache.Prefetch("A", _ => { lock (started) started.Add("A"); return slow.Task; });
        cache.Prefetch("B", _ => { lock (started) started.Add("B"); return Task.FromResult<InstallSource>(new FakeSource("B")); }, leftPage.Token);
        await WaitUntil(() => { lock (started) return started.Contains("A"); });
        await leftPage.CancelAsync();
        await WaitUntil(() => !cache.Contains("B"));

        slow.SetResult(new FakeSource("A"));
        await cache.GetAsync("A", _ => throw new InvalidOperationException(), CancellationToken.None);
        await Task.Delay(50);
        lock (started) Assert.Equal(["A"], started);
    }

    [Fact]
    public void A_plan_depends_on_region_processor_and_scope()
    {
        var us = ResolvedPlanCache.Key("9NBLGGH4QGHW", StoreMarket.UnitedStates, "x64", true);
        Assert.Equal(us, ResolvedPlanCache.Key(" 9nblggh4qghw ", new StoreMarket("US", "en"), "X64", true));
        Assert.NotEqual(us, ResolvedPlanCache.Key("9NBLGGH4QGHW", new StoreMarket("GB", "en"), "x64", true));
        Assert.NotEqual(us, ResolvedPlanCache.Key("9NBLGGH4QGHW", StoreMarket.UnitedStates, "arm64", true));
        Assert.NotEqual(us, ResolvedPlanCache.Key("9NBLGGH4QGHW", StoreMarket.UnitedStates, "x64", false));
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (!condition())
        {
            if (watch.Elapsed > TimeSpan.FromSeconds(30)) Assert.Fail("timed out waiting");
            await Task.Delay(10);
        }
    }

    [Fact]
    public async Task Waiting_for_a_plan_to_show_its_version_neither_starts_nor_hurries_a_search()
    {
        var cache = Cache(background: 1);
        Assert.Null(cache.WhenFound("b"));

        var first = new TaskCompletionSource<InstallSource>();
        var searches = 0;
        cache.Prefetch("a", _ => first.Task);
        cache.Prefetch("b", Counting(() => searches++, "9NBLGGH5R558"));
        var waiting = cache.WhenFound("b");
        Assert.NotNull(waiting);
        await Task.Delay(100);
        Assert.False(waiting.IsCompleted);
        Assert.Equal(0, searches); // still waiting its turn behind "a"

        first.SetResult(new FakeSource("9NBLGGH4QGHW"));
        var plan = await waiting.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal("9NBLGGH5R558", plan.Source.ProductId);
        Assert.Equal(1, searches);
        Assert.Same(plan, await cache.WhenFound("b")!);

        _now += ResolvedPlanCache.Lifetime;
        Assert.Null(cache.WhenFound("b"));
    }
}
