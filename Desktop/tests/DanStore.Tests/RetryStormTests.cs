using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using DanStore.Core;
using DanStore.Core.Downloads;
using ScriptedServer = DanStore.Tests.FastDownloadTests.ScriptedServer;

namespace DanStore.Tests;

/// <summary>
/// After a network hiccup every part of a download fails at once. It must not
/// then race a second request for every part, retry in lockstep, run more
/// connections than allowed, let a quick error answer beat a request still on
/// its way, or fill the log with a line per part.
/// </summary>
public sealed class RetryStormTests : IDisposable
{
    private const int MB = 1024 * 1024;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "danstore-tests", Guid.NewGuid().ToString("N"));

    public RetryStormTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    internal static byte[] Payload(int size)
    {
        var data = new byte[size];
        new Random(13).NextBytes(data);
        return data;
    }

    internal static string Sha256(byte[] data) => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();

    internal static DownloadRequest Request(string dir, byte[] data, string name) =>
        new(new Uri("https://cdn.test/" + name), Path.Combine(dir, name)) { Sha256 = Sha256(data), ExpectedSize = data.Length };

    /// <summary>A download stopped earlier with <paramref name="parts"/> ranges still to fetch, as a resume after steals leaves it.</summary>
    internal static async Task<DownloadRequest> StoppedWithPartsLeftAsync(string dir, byte[] data, string name, int parts)
    {
        var request = Request(dir, data, name);
        var size = data.Length / parts;
        var state = new DownloadState
        {
            Total = data.Length,
            Sha256 = request.Sha256,
            Segments = Enumerable.Range(0, parts)
                .Select(i => new SegmentState { Start = (long)i * size, End = i == parts - 1 ? data.Length - 1 : (long)(i + 1) * size - 1 })
                .ToList(),
        };
        await File.WriteAllTextAsync(request.Path + ".dstate", state.ToJson());
        await using (var part = File.Create(request.Path + ".part")) part.SetLength(data.Length);
        return request;
    }

    // ---- No more connections than allowed ----

    [Fact]
    public void Workers_never_outnumber_the_connections_even_when_more_ranges_are_left()
    {
        using var downloader = new Downloader(new ScriptedServer([])) { Connections = 4 };
        var state = new DownloadState
        {
            Total = 20L * MB,
            Segments = Enumerable.Range(0, 20).Select(i => new SegmentState { Start = (long)i * MB, End = (i + 1L) * MB - 1 }).ToList(),
        };

        Assert.Equal(4, downloader.WorkerCount(state, onePiece: false));

        downloader.Connections = 16;
        var many = new DownloadState
        {
            Total = 40L * MB,
            Segments = Enumerable.Range(0, 40).Select(i => new SegmentState { Start = (long)i * MB, End = (i + 1L) * MB - 1 }).ToList(),
        };
        Assert.Equal(16, downloader.WorkerCount(many, onePiece: false));
        // Fewer ranges than connections: one each, as before.
        downloader.Connections = 6;
        Assert.Equal(1, downloader.WorkerCount(new DownloadState { Total = MB, Segments = [new SegmentState { Start = 0, End = MB - 1 }] }, onePiece: false));
    }

    [Fact]
    public async Task A_resumed_download_with_more_ranges_than_connections_keeps_to_the_connections()
    {
        var data = Payload(5 * MB);
        var request = await StoppedWithPartsLeftAsync(_dir, data, "resumed.msix", parts: 20);
        // Each range takes a little while, so ranges fetched at the same time overlap.
        var server = new ScriptedServer(data) { ChunkDelay = (_, _) => TimeSpan.FromMilliseconds(15) };
        using var downloader = new Downloader(server) { Connections = 4, HedgeDelay = TimeSpan.FromMinutes(5) };

        await downloader.DownloadAsync(request, null, CancellationToken.None);

        Assert.Equal(data, await File.ReadAllBytesAsync(request.Path));
        Assert.Equal(20, server.Requests);
        Assert.InRange(server.MostOpenAtOnce, 1, 4);
    }

    // ---- Retries spread out ----

    [Fact]
    public void Retry_pauses_double_and_are_spread_a_quarter_either_way()
    {
        using var downloader = new Downloader(new ScriptedServer([]));

        downloader.NextRandom = () => 0.5;
        Assert.Equal(500, downloader.RetryDelay(1).TotalMilliseconds, 1);
        Assert.Equal(1000, downloader.RetryDelay(2).TotalMilliseconds, 1);
        Assert.Equal(4000, downloader.RetryDelay(4).TotalMilliseconds, 1);

        downloader.NextRandom = () => 0;
        Assert.Equal(375, downloader.RetryDelay(1).TotalMilliseconds, 1);
        Assert.Equal(3000, downloader.RetryDelay(4).TotalMilliseconds, 1);

        downloader.NextRandom = () => 1;
        Assert.Equal(625, downloader.RetryDelay(1).TotalMilliseconds, 1);
        Assert.Equal(5000, downloader.RetryDelay(4).TotalMilliseconds, 1);
    }

    [Fact]
    public void Retry_pauses_never_pass_the_longest_pause()
    {
        using var downloader = new Downloader(new ScriptedServer([])) { MaxRetryDelay = TimeSpan.FromMilliseconds(20) };
        foreach (var random in new[] { 0, 0.3, 0.5, 0.99, 1 })
        {
            downloader.NextRandom = () => random;
            for (var failures = 1; failures <= 30; failures++)
                Assert.InRange(downloader.RetryDelay(failures).TotalMilliseconds, 0, 20);
        }

        downloader.MaxRetryDelay = TimeSpan.FromSeconds(30);
        downloader.NextRandom = () => 1;
        Assert.Equal(30_000, downloader.RetryDelay(20).TotalMilliseconds, 1);
        downloader.NextRandom = () => 0;
        Assert.Equal(22_500, downloader.RetryDelay(20).TotalMilliseconds, 1);
    }

    [Fact]
    public void Parts_that_failed_together_wait_different_times()
    {
        // Seeded, so the test always sees the same pauses.
        var random = new Random(42);
        using var downloader = new Downloader(new ScriptedServer([])) { NextRandom = random.NextDouble };

        var pauses = Enumerable.Range(0, 16).Select(_ => downloader.RetryDelay(1).TotalMilliseconds).ToList();

        Assert.All(pauses, p => Assert.InRange(p, 375, 625));
        Assert.True(pauses.Distinct().Count() >= 14, string.Join(", ", pauses));
        Assert.True(pauses.Max() - pauses.Min() >= 100, string.Join(", ", pauses));
    }

    // ---- Second requests ----

    [Fact]
    public async Task No_more_than_two_second_requests_race_at_once()
    {
        // Six parts whose requests all go unanswered for a while: a slow server, not one bad connection.
        var data = Payload(6 * 4 * MB);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var server = new ScriptedServer(data) { BeforeHeaders = (_, _, ct) => release.Task.WaitAsync(ct) };
        using var downloader = new Downloader(server)
        {
            Connections = 6,
            HedgeDelay = TimeSpan.FromMilliseconds(100),
            HeaderTimeout = TimeSpan.FromSeconds(30),
        };
        var request = Request(_dir, data, "slow.msix");

        var download = downloader.DownloadAsync(request, null, CancellationToken.None);
        try
        {
            // Six first requests and two second ones; the other four parts keep waiting on their first.
            await WaitUntil(() => server.Requests >= 8);
            await Task.Delay(800);
            Assert.Equal(8, server.Requests);
        }
        finally
        {
            release.TrySetResult();
        }
        await download.WaitAsync(TimeSpan.FromSeconds(60));

        Assert.Equal(data, await File.ReadAllBytesAsync(request.Path));
    }

    [Fact]
    public async Task A_quick_error_answer_does_not_beat_a_request_still_on_its_way()
    {
        var data = Payload(500_000);
        var refused = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var server = new ScriptedServer(data)
        {
            // The second request is refused at once; the first answers a little after that.
            Status = n =>
            {
                if (n != 2) return null;
                refused.TrySetResult();
                return HttpStatusCode.Forbidden;
            },
            BeforeHeaders = async (n, _, ct) =>
            {
                if (n != 1) return;
                await refused.Task.WaitAsync(ct);
                await Task.Delay(300, ct);
            },
        };
        using var downloader = new Downloader(server) { Connections = 1, HedgeDelay = TimeSpan.FromMilliseconds(100), HeaderTimeout = TimeSpan.FromSeconds(30) };
        var request = Request(_dir, data, "refused.msix");

        await downloader.DownloadAsync(request, null, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(60));

        Assert.Equal(data, await File.ReadAllBytesAsync(request.Path));
        Assert.Equal(2, server.Requests);
    }

    /// <summary>
    /// A race whose first request fails with <paramref name="first"/> shortly after the
    /// second arrives, and whose second is answered with <paramref name="second"/> 300 ms
    /// after it arrives (or at once, and the first fails 300 ms after it, when
    /// <paramref name="answerFirst"/>). Requests after the second get the file.
    /// </summary>
    private static ScriptedServer RacedServer(byte[] data, Exception first, HttpStatusCode second, bool answerFirst = false)
    {
        var secondArrived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        return new ScriptedServer(data)
        {
            Status = n =>
            {
                if (n != 2) return null;
                secondArrived.TrySetResult();
                return second;
            },
            StatusDelay = n => n == 2 && !answerFirst ? TimeSpan.FromMilliseconds(300) : TimeSpan.Zero,
            BeforeHeaders = async (n, _, ct) =>
            {
                if (n != 1) return;
                await secondArrived.Task.WaitAsync(ct);
                await Task.Delay(answerFirst ? 300 : 50, ct);
                throw first;
            },
        };
    }

    [Theory]
    // The first request fails, then the second is refused.
    [InlineData(false)]
    // The second is refused, then the first fails.
    [InlineData(true)]
    public async Task A_raced_range_fails_only_when_both_requests_fail_and_says_the_servers_answer(bool answerFirst)
    {
        var data = Payload(500_000);
        // The first request fails with a 400 of its own; the second is answered 403. Either way
        // round, the server's answer is what the range fails with, not the other's exception.
        var server = RacedServer(data, new HttpRequestException("Bad request.", null, HttpStatusCode.BadRequest), HttpStatusCode.Forbidden, answerFirst);
        using var downloader = new Downloader(server) { Connections = 1, HedgeDelay = TimeSpan.FromMilliseconds(100), HeaderTimeout = TimeSpan.FromSeconds(30) };
        var request = Request(_dir, data, "refused-twice.msix");
        var watch = Stopwatch.StartNew();

        var failed = await Assert.ThrowsAsync<DownloadFailedException>(() => downloader.DownloadAsync(request, null, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(60)));

        // Not given up on at the first failure: the other request was waited for.
        Assert.True(watch.Elapsed >= TimeSpan.FromMilliseconds(350), $"gave up after {watch.Elapsed}");
        Assert.Equal(HttpStatusCode.Forbidden, Assert.IsType<HttpRequestException>(failed.InnerException).StatusCode);
        Assert.Equal(2, server.Requests);
    }

    [Fact]
    public async Task An_expired_link_answered_to_a_raced_request_is_refreshed_once()
    {
        var data = Payload(500_000);
        // The first request's connection drops; then the second is answered 403: the link expired.
        var server = RacedServer(data, new IOException("The connection was reset."), HttpStatusCode.Forbidden);
        var refreshes = 0;
        using var downloader = new Downloader(server) { Connections = 1, HedgeDelay = TimeSpan.FromMilliseconds(100), HeaderTimeout = TimeSpan.FromSeconds(30), MaxRetryDelay = TimeSpan.FromMilliseconds(20) };
        var request = Request(_dir, data, "expired.msix") with
        {
            RefreshUrl = _ =>
            {
                Interlocked.Increment(ref refreshes);
                return Task.FromResult(new Uri("https://cdn.test/fresh/expired.msix"));
            },
        };

        await downloader.DownloadAsync(request, null, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(60));

        Assert.Equal(data, await File.ReadAllBytesAsync(request.Path));
        Assert.Equal(1, refreshes);
        Assert.Equal(3, server.Requests);
    }

    [Fact]
    public async Task A_changed_file_answered_to_a_raced_request_starts_the_download_over()
    {
        var data = Payload(512 * 1024);
        // Stopped halfway last time.
        var request = Request(_dir, data, "changed.msix");
        var half = data.Length / 2;
        var state = new DownloadState
        {
            Total = data.Length,
            Sha256 = request.Sha256,
            Segments = [new SegmentState { Start = 0, End = data.Length - 1, Done = half }],
        };
        await File.WriteAllTextAsync(request.Path + ".dstate", state.ToJson());
        await using (var part = File.Create(request.Path + ".part"))
        {
            part.SetLength(data.Length);
            await part.WriteAsync(data.AsMemory(0, half));
        }
        // The first request's connection drops; then the second is answered 416: the server's
        // copy is not the one half of which is here.
        var server = RacedServer(data, new IOException("The connection was reset."), HttpStatusCode.RequestedRangeNotSatisfiable);
        using var downloader = new Downloader(server) { Connections = 1, HedgeDelay = TimeSpan.FromMilliseconds(100), HeaderTimeout = TimeSpan.FromSeconds(30), MaxRetryDelay = TimeSpan.FromMilliseconds(20) };

        await downloader.DownloadAsync(request, null, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(60));

        Assert.Equal(data, await File.ReadAllBytesAsync(request.Path));
        var asked = server.Log.OrderBy(r => r.N).ToList();
        Assert.Equal([half, half], asked.Take(2).Select(r => r.From));
        // Started over: the next request asks from the first byte.
        Assert.Equal(0, asked[2].From);
    }

    [Fact]
    public async Task Each_range_of_a_download_gets_its_race_one_after_another()
    {
        // One connection, four ranges, fetched in turn. Each range's first request goes
        // unanswered; its second request is answered. So every range needs its race, and
        // more races than MaxHedges are made in one download, one after another.
        var data = Payload(4 * 256 * 1024);
        var request = await StoppedWithPartsLeftAsync(_dir, data, "in-turn.msix", parts: 4);
        var asked = new System.Collections.Concurrent.ConcurrentDictionary<long, int>();
        var server = new ScriptedServer(data)
        {
            BeforeHeaders = async (_, from, ct) =>
            {
                if (asked.AddOrUpdate(from, 1, (_, count) => count + 1) == 1) await Task.Delay(Timeout.Infinite, ct);
            },
        };
        using var downloader = new Downloader(server)
        {
            Connections = 1,
            HedgeDelay = TimeSpan.FromMilliseconds(100),
            // A range that couldn't race would wait this long for its first request.
            HeaderTimeout = TimeSpan.FromMinutes(5),
        };
        Assert.True(Downloader.MaxHedges < 4);
        using var stop = new CancellationTokenSource();

        try
        {
            await downloader.DownloadAsync(request, null, stop.Token).WaitAsync(TimeSpan.FromSeconds(20));
        }
        finally
        {
            await stop.CancelAsync();
        }

        Assert.Equal(data, await File.ReadAllBytesAsync(request.Path));
        Assert.Equal(4, asked.Count);
        Assert.All(asked, range => Assert.Equal(2, range.Value));
    }

    internal static async Task WaitUntil(Func<bool> condition)
    {
        var watch = Stopwatch.StartNew();
        while (!condition())
        {
            if (watch.Elapsed > TimeSpan.FromSeconds(30)) Assert.Fail("timed out waiting");
            await Task.Delay(10);
        }
    }
}

/// <summary>Retries are in danstore.log, but a burst of them is one or two lines, not one per part.</summary>
[Collection(DownloadsQueueTests.LogCollection)]
public sealed class RetryLogTests : IDisposable
{
    private const int MB = 1024 * 1024;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "danstore-tests", Guid.NewGuid().ToString("N"));

    public RetryLogTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private static string ReadLog(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    [Fact]
    public async Task A_burst_of_retries_is_logged_once_with_the_count_folded_in()
    {
        var log = Path.Combine(_dir, "danstore.log");
        Log.Initialize(log);
        var data = RetryStormTests.Payload(2 * MB);
        // Sixteen parts, and every one's first request meets a busy server at the same moment.
        var request = await RetryStormTests.StoppedWithPartsLeftAsync(_dir, data, "burst.msix", parts: 16);
        var server = new ScriptedServer(data) { Status = n => n <= 16 ? HttpStatusCode.ServiceUnavailable : null };
        using var downloader = new Downloader(server) { Connections = 16, HedgeDelay = TimeSpan.FromMinutes(5), MaxRetryDelay = TimeSpan.FromMilliseconds(20) };

        await downloader.DownloadAsync(request, null, CancellationToken.None);

        Assert.Equal(data, await File.ReadAllBytesAsync(request.Path));
        var lines = ReadLog(log).Split(Environment.NewLine).Where(l => l.Contains("burst.msix:", StringComparison.Ordinal) && l.Contains("again", StringComparison.Ordinal)).ToList();
        // The first retry as it happens, naming the part and why; the other fifteen folded into one line.
        Assert.Equal(2, lines.Count);
        Assert.Matches(@"INFO burst\.msix: trying part \d+ again after HttpRequestException \(Unknown, 503\): \S.*$", lines[0]);
        Assert.Matches(@"INFO burst\.msix: tried again 15 more times; the latest, part \d+, after HttpRequestException \(Unknown, 503\): \S.*$", lines[1]);
    }

    [Fact]
    public async Task A_retry_a_second_or_more_after_the_last_line_gets_its_own_line()
    {
        var log = Path.Combine(_dir, "danstore.log");
        Log.Initialize(log);
        var data = RetryStormTests.Payload(300_000);
        // One part: its first request is refused at once, its second after a second and a bit.
        var server = new ScriptedServer(data)
        {
            BeforeHeaders = async (n, _, ct) =>
            {
                if (n == 2) await Task.Delay(1200, ct);
                if (n <= 2) throw new HttpRequestException("Busy.", null, HttpStatusCode.ServiceUnavailable);
            },
        };
        using var downloader = new Downloader(server) { Connections = 1, HedgeDelay = TimeSpan.FromMinutes(5), MaxRetryDelay = TimeSpan.FromMilliseconds(20) };
        var request = RetryStormTests.Request(_dir, data, "spaced.msix");

        await downloader.DownloadAsync(request, null, CancellationToken.None);

        Assert.Equal(data, await File.ReadAllBytesAsync(request.Path));
        var lines = ReadLog(log).Split(Environment.NewLine).Where(l => l.Contains("spaced.msix:", StringComparison.Ordinal) && l.Contains("again", StringComparison.Ordinal)).ToList();
        Assert.Equal(2, lines.Count);
        Assert.All(lines, l => Assert.EndsWith("trying part 1 again after HttpRequestException (Unknown, 503): Busy.", l));
    }
}
