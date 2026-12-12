using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using DanStore.Core.Downloads;

namespace DanStore.Tests;

/// <summary>A download starting at once: no size check when the size is known, a second request racing a slow first one, connections helping each other finish.</summary>
public sealed class FastDownloadTests : IDisposable
{
    private const int MB = 1024 * 1024;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "danstore-tests", Guid.NewGuid().ToString("N"));

    public FastDownloadTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private static byte[] Payload(int size)
    {
        var data = new byte[size];
        new Random(7).NextBytes(data);
        return data;
    }

    private static string Sha256(byte[] data) => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();

    private DownloadRequest Request(byte[] data, string name, bool sizeKnown = true) =>
        new(new Uri("https://cdn.test/" + name), Path.Combine(_dir, name)) { Sha256 = Sha256(data), ExpectedSize = sizeKnown ? data.Length : null };

    [Fact]
    public async Task The_size_check_is_skipped_when_the_size_is_known()
    {
        var data = Payload(300_000);
        var server = new ScriptedServer(data);
        // No racing a second request here, however slow the machine: every request is counted.
        using var downloader = new Downloader(server) { Connections = 1, HedgeDelay = TimeSpan.FromMinutes(5) };
        var request = Request(data, "known.msix");

        await downloader.DownloadAsync(request, null, CancellationToken.None);

        Assert.Equal(data, await File.ReadAllBytesAsync(request.Path));
        var only = Assert.Single(server.Log);
        Assert.Equal((0L, data.Length - 1L), (only.From, only.To));
    }

    [Fact]
    public async Task The_size_is_still_checked_when_it_is_unknown()
    {
        var data = Payload(300_000);
        var server = new ScriptedServer(data);
        using var downloader = new Downloader(server) { Connections = 1, HedgeDelay = TimeSpan.FromMinutes(5) };
        var request = Request(data, "unknown.msix", sizeKnown: false);

        await downloader.DownloadAsync(request, null, CancellationToken.None);

        Assert.Equal(data, await File.ReadAllBytesAsync(request.Path));
        Assert.Equal(2, server.Requests);
        Assert.Equal((0L, 0L), (server.Log.First().From, server.Log.First().To));
    }

    [Fact]
    public async Task A_second_request_wins_when_the_first_gets_no_answer()
    {
        var data = Payload(500_000);
        // The first request's connection is lost: no answer, ever.
        var server = new ScriptedServer(data) { BeforeHeaders = (n, _, ct) => n == 1 ? Task.Delay(Timeout.Infinite, ct) : Task.CompletedTask };
        using var downloader = new Downloader(server) { Connections = 1, HedgeDelay = TimeSpan.FromMilliseconds(100), HeaderTimeout = TimeSpan.FromSeconds(30) };
        var request = Request(data, "hedge.msix");
        var watch = Stopwatch.StartNew();

        await downloader.DownloadAsync(request, null, CancellationToken.None);

        Assert.Equal(data, await File.ReadAllBytesAsync(request.Path));
        Assert.Equal(2, server.Requests);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(60), $"took {watch.Elapsed}");
        // The loser is called off rather than left hanging.
        await WaitUntil(() => server.Cancelled == 1);
    }

    [Fact]
    public async Task A_second_request_wins_when_the_first_answers_but_sends_nothing()
    {
        var data = Payload(500_000);
        var server = new ScriptedServer(data) { FirstByteDelay = (n, _) => n == 1 ? Timeout.InfiniteTimeSpan : TimeSpan.Zero };
        using var downloader = new Downloader(server) { Connections = 1, HedgeDelay = TimeSpan.FromMilliseconds(100), HeaderTimeout = TimeSpan.FromSeconds(30) };
        var request = Request(data, "hedge-body.msix");

        await downloader.DownloadAsync(request, null, CancellationToken.None);

        Assert.Equal(data, await File.ReadAllBytesAsync(request.Path));
        Assert.Equal(2, server.Requests);
        await WaitUntil(() => server.Cancelled == 1);
    }

    [Fact]
    public async Task A_request_with_no_answer_in_time_is_tried_again()
    {
        var data = Payload(400_000);
        var server = new ScriptedServer(data) { BeforeHeaders = (n, _, ct) => n == 1 ? Task.Delay(Timeout.Infinite, ct) : Task.CompletedTask };
        // No racing here: only the timeout can rescue it.
        using var downloader = new Downloader(server)
        {
            Connections = 1,
            HedgeDelay = TimeSpan.FromMinutes(5),
            HeaderTimeout = TimeSpan.FromSeconds(1),
            MaxRetryDelay = TimeSpan.FromMilliseconds(50),
        };
        var request = Request(data, "timeout.msix");
        var watch = Stopwatch.StartNew();

        await downloader.DownloadAsync(request, null, CancellationToken.None);

        Assert.Equal(data, await File.ReadAllBytesAsync(request.Path));
        Assert.Equal(2, server.Requests);
        await WaitUntil(() => server.Cancelled == 1);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(60), $"took {watch.Elapsed}");
    }

    /// <summary>
    /// SocketsHttpHandler reports a read on a connection it has already torn
    /// down (a timeout firing just as the bytes arrived) as an
    /// ObjectDisposedException, not an IOException. That is a dropped
    /// connection like any other: the range is asked for again.
    /// </summary>
    [Theory]
    // Mid-range: a later read of the body (RunSegmentAsync's read loop), as in the log.
    [InlineData(256 * 1024)]
    // The very first read of the body (ConnectAsync, before the reply is handed over).
    [InlineData(0)]
    public async Task A_connection_torn_down_under_a_read_is_retried_like_a_dropped_one(int after)
    {
        var data = Payload(3 * MB);
        var torn = 0;
        var server = new ScriptedServer(data)
        {
            BeforeChunk = (n, _, sent, _) => n == 1 && sent >= after && Interlocked.Exchange(ref torn, 1) == 0
                ? Task.FromException(new ObjectDisposedException("System.Net.Sockets.NetworkStream"))
                : Task.CompletedTask,
        };
        using var downloader = new Downloader(server)
        {
            Connections = 1,
            HedgeDelay = TimeSpan.FromMinutes(5),
            MaxRetryDelay = TimeSpan.FromMilliseconds(20),
        };
        var request = Request(data, "torn.msix");

        await downloader.DownloadAsync(request, null, CancellationToken.None);

        Assert.Equal(1, torn);
        Assert.Equal(data, await File.ReadAllBytesAsync(request.Path));
        Assert.True(server.Requests >= 2, $"{server.Requests} requests");
    }

    [Theory]
    // At a read of the body under way (RunSegmentAsync).
    [InlineData(256 * 1024)]
    // At the very first read (ConnectAsync).
    [InlineData(0)]
    public async Task A_pause_that_tears_the_connection_down_stops_as_a_pause_not_a_failure(int after)
    {
        var data = Payload(3 * MB);
        using var pause = new CancellationTokenSource();
        var server = new ScriptedServer(data)
        {
            // The pause lands, and its cancelling tears the connection down under the read.
            BeforeChunk = (n, _, sent, _) =>
            {
                if (n != 1 || sent < after) return Task.CompletedTask;
                pause.Cancel();
                return Task.FromException(new ObjectDisposedException("System.Net.Sockets.NetworkStream"));
            },
        };
        using var downloader = new Downloader(server)
        {
            Connections = 1,
            HedgeDelay = TimeSpan.FromMinutes(5),
            MaxRetryDelay = TimeSpan.FromMilliseconds(20),
        };
        var request = Request(data, "paused-torn.msix");

        var stopped = await Record.ExceptionAsync(() => downloader.DownloadAsync(request, null, pause.Token));

        // A cancellation, which the install manager turns into Paused; not a failure, not "unexpected".
        Assert.IsAssignableFrom<OperationCanceledException>(stopped);
        Assert.Equal(1, server.Requests);
    }

    [Fact]
    public async Task A_reply_whose_header_timeout_fired_during_its_first_read_is_asked_for_again()
    {
        var data = Payload(1 * MB);
        // The first reply's first bytes come just after its header timeout has fired (the read
        // itself doesn't notice). SocketsHttpHandler has torn that connection down by then.
        var server = new ScriptedServer(data)
        {
            BeforeChunk = (n, _, sent, _) => n == 1 && sent == 0 ? Task.Delay(TimeSpan.FromMilliseconds(900)) : Task.CompletedTask,
        };
        using var downloader = new Downloader(server)
        {
            Connections = 1,
            HedgeDelay = TimeSpan.FromMinutes(5),
            HeaderTimeout = TimeSpan.FromMilliseconds(300),
            MaxRetryDelay = TimeSpan.FromMilliseconds(20),
        };
        var request = Request(data, "late.msix");

        await downloader.DownloadAsync(request, null, CancellationToken.None);

        Assert.Equal(data, await File.ReadAllBytesAsync(request.Path));
        Assert.Equal(2, server.Requests);
    }

    [Fact]
    public async Task The_size_check_with_no_answer_in_time_is_tried_again()
    {
        var data = Payload(200_000);
        var server = new ScriptedServer(data) { BeforeHeaders = (n, _, ct) => n == 1 ? Task.Delay(Timeout.Infinite, ct) : Task.CompletedTask };
        using var downloader = new Downloader(server)
        {
            Connections = 1,
            HedgeDelay = TimeSpan.FromMinutes(5),
            HeaderTimeout = TimeSpan.FromSeconds(1),
            MaxRetryDelay = TimeSpan.FromMilliseconds(50),
        };
        var request = Request(data, "probe-timeout.msix", sizeKnown: false);

        await downloader.DownloadAsync(request, null, CancellationToken.None);

        Assert.Equal(data, await File.ReadAllBytesAsync(request.Path));
        Assert.Equal(3, server.Requests);
    }

    [Fact]
    public async Task A_finished_connection_takes_over_half_of_a_slow_one_and_the_file_is_identical()
    {
        var data = Payload(8 * MB + 5);
        var half = data.Length / 2;
        // The range that starts in the middle sends its first bytes, then stalls until another
        // connection asks for part of it; the first range is quick.
        var takenOver = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var server = new ScriptedServer(data)
        {
            BeforeHeaders = (_, from, _) =>
            {
                if (from > half) takenOver.TrySetResult();
                return Task.CompletedTask;
            },
            BeforeChunk = (_, from, sent, ct) => from == half && sent > 0
                ? takenOver.Task.WaitAsync(TimeSpan.FromSeconds(20), ct).ContinueWith(t => { }, CancellationToken.None, TaskContinuationOptions.NotOnCanceled, TaskScheduler.Default)
                : Task.CompletedTask,
        };
        using var downloader = new Downloader(server) { Connections = 2, HedgeDelay = TimeSpan.FromMinutes(5) };
        var request = Request(data, "steal.msix");

        await downloader.DownloadAsync(request, null, CancellationToken.None);

        // Checked against its SHA-256 by the download itself, and here byte for byte.
        Assert.Equal(data, await File.ReadAllBytesAsync(request.Path));
        Assert.Equal(Sha256(data), Sha256(await File.ReadAllBytesAsync(request.Path)));
        var ranges = server.Log.ToList();
        Assert.Contains(ranges, r => r.From == 0 && r.To == half - 1);
        Assert.Contains(ranges, r => r.From == half && r.To == data.Length - 1);
        // The back half of what the slow range had left.
        Assert.Contains(ranges, r => r.From > half + MB && r.From < data.Length - MB && r.To == data.Length - 1);
        Assert.False(File.Exists(request.Path + ".dstate"));
    }

    [Fact]
    public async Task A_server_that_ignores_ranges_still_gives_the_right_file()
    {
        var data = Payload(9 * MB);
        var server = new ScriptedServer(data) { SupportsRanges = false };
        using var downloader = new Downloader(server) { Connections = 4 };
        var request = Request(data, "noranges.msix");

        await downloader.DownloadAsync(request, null, CancellationToken.None);

        Assert.Equal(data, await File.ReadAllBytesAsync(request.Path));
    }

    [Fact]
    public void Stealing_splits_the_range_with_the_most_left_in_half()
    {
        var state = new DownloadState
        {
            Total = 30L * MB,
            Segments =
            [
                new SegmentState { Start = 0, End = 10L * MB - 1, Done = 10L * MB },
                new SegmentState { Start = 10L * MB, End = 20L * MB - 1, Done = 1L * MB },
                new SegmentState { Start = 20L * MB, End = 30L * MB - 1, Done = 6L * MB },
            ],
        };
        Assert.All(state.Segments, s => state.TakeNext());

        var stolen = state.Steal(Downloader.MinSteal);

        Assert.NotNull(stolen);
        // 9 MB were left in the middle range: it keeps 4.5 MB, the newcomer takes the rest.
        Assert.Equal(15L * MB + MB / 2, stolen.Start);
        Assert.Equal(20L * MB - 1, stolen.End);
        Assert.Equal(15L * MB + MB / 2 - 1, state.Segments[1].End);
        Assert.Equal(4, state.Segments.Count);
        Assert.Equal(30L * MB - 1, state.Segments.Max(s => s.End));
        // Every byte still belongs to exactly one range.
        var covered = state.Segments.OrderBy(s => s.Start).ToList();
        for (var i = 1; i < covered.Count; i++) Assert.Equal(covered[i - 1].End + 1, covered[i].Start);
    }

    [Fact]
    public void Ranges_too_small_to_halve_are_left_alone()
    {
        var state = new DownloadState
        {
            Total = 4L * MB,
            Segments = [new SegmentState { Start = 0, End = 4L * MB - 1, Done = 2L * MB + 1 }],
        };
        state.TakeNext();
        Assert.Null(state.Steal(Downloader.MinSteal));
    }

    [Fact]
    public void Bytes_already_being_written_are_not_taken_over_and_a_shortened_range_writes_only_its_part()
    {
        var segment = new SegmentState { Start = 0, End = 8L * MB - 1 };
        var state = new DownloadState { Total = 8L * MB, Segments = [segment] };
        state.TakeNext();

        // 128 KB arrive and are about to be written when another connection steals.
        Assert.Equal(128 * 1024, state.Claim(segment, 0, 128 * 1024));
        var stolen = state.Steal(Downloader.MinSteal)!;
        Assert.Equal(128 * 1024 + (8L * MB - 128 * 1024) / 2, stolen.Start);

        // Later reads past the new end are cut to what is still this range's.
        segment.Done = stolen.Start - 1000;
        Assert.Equal(1000, state.Claim(segment, stolen.Start - 1000, 64 * 1024));
        Assert.Equal(0, state.Claim(segment, stolen.Start, 64 * 1024));
    }

    [Fact]
    public async Task Progress_left_on_disk_is_counted_for_a_resumed_download()
    {
        var data = Payload(6 * MB);
        var server = new ScriptedServer(data) { DropAfterBytes = 2 * MB };
        using var downloader = new Downloader(server) { Connections = 1, Patience = TimeSpan.Zero };
        var request = Request(data, "resume.msix");

        await Assert.ThrowsAsync<DownloadFailedException>(() => downloader.DownloadAsync(request, null, CancellationToken.None));
        var kept = Downloader.ReceivedSoFar(request);
        Assert.InRange(kept, 1, data.Length - 1);

        server.DropAfterBytes = 0;
        var first = -1L;
        await downloader.DownloadAsync(request, new SyncProgress(p => { if (first < 0) first = p.Received; }), CancellationToken.None);
        Assert.Equal(data, await File.ReadAllBytesAsync(request.Path));
        Assert.True(first >= kept, $"progress restarted at {first}, {kept} were on disk");
        Assert.Equal(data.Length, Downloader.ReceivedSoFar(request));
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        var watch = Stopwatch.StartNew();
        while (!condition())
        {
            if (watch.Elapsed > TimeSpan.FromSeconds(30)) Assert.Fail("timed out waiting");
            await Task.Delay(10);
        }
    }

    private sealed class SyncProgress(Action<DownloadProgress> report) : IProgress<DownloadProgress>
    {
        public void Report(DownloadProgress value) => report(value);
    }

    /// <summary>A download server whose every request can be told to keep quiet, answer slowly or drop.</summary>
    internal sealed class ScriptedServer(byte[] data) : HttpMessageHandler
    {
        private int _requests, _cancelled;
        public bool SupportsRanges { get; init; } = true;
        /// <summary>Waits before the headers of request n (1-based) asking from a byte.</summary>
        public Func<int, long, CancellationToken, Task>? BeforeHeaders { get; init; }
        /// <summary>Delay before the first chunk of a body.</summary>
        public Func<int, long, TimeSpan>? FirstByteDelay { get; init; }
        /// <summary>Delay before every chunk of a body.</summary>
        public Func<int, long, TimeSpan>? ChunkDelay { get; init; }
        /// <summary>Waits before each chunk of request n asking from a byte, given how much it sent so far.</summary>
        public Func<int, long, long, CancellationToken, Task>? BeforeChunk { get; init; }
        /// <summary>An error status to answer request n with instead of the file.</summary>
        public Func<int, HttpStatusCode?>? Status { get; init; }
        /// <summary>How long request n waits before its <see cref="Status"/> answer (none: at once).</summary>
        public Func<int, TimeSpan>? StatusDelay { get; init; }
        /// <summary>Connections drop after this many bytes (0: never).</summary>
        public int DropAfterBytes { get; set; }
        /// <summary>While true, every request gets a Wi-Fi sign-in page instead of the file.</summary>
        public Func<bool>? SignInPage { get; set; }
        public ConcurrentQueue<(int N, long From, long To)> Log { get; } = new();
        public int Requests => _requests;
        public int Cancelled => Volatile.Read(ref _cancelled);

        private int _open, _mostOpen;
        /// <summary>The most answers being read at once (bodies handed out and not yet closed).</summary>
        public int MostOpenAtOnce => Volatile.Read(ref _mostOpen);

        private int Opened()
        {
            var open = Interlocked.Increment(ref _open);
            for (var most = Volatile.Read(ref _mostOpen); open > most; most = Volatile.Read(ref _mostOpen))
                if (Interlocked.CompareExchange(ref _mostOpen, open, most) == most) break;
            return open;
        }

        private void Closed() => Interlocked.Decrement(ref _open);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var n = Interlocked.Increment(ref _requests);
            long from = 0, to = data.Length - 1;
            var partial = false;
            if (request.Headers.Range?.Ranges.FirstOrDefault() is { } range)
            {
                from = range.From ?? 0;
                to = Math.Min(range.To ?? data.Length - 1, data.Length - 1);
                partial = SupportsRanges;
            }
            Log.Enqueue((n, from, to));
            if (Status?.Invoke(n) is { } status)
            {
                if (StatusDelay?.Invoke(n) is { } wait && wait > TimeSpan.Zero) await Task.Delay(wait, ct);
                return new HttpResponseMessage(status);
            }
            if (SignInPage?.Invoke() == true)
            {
                var page = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("<!DOCTYPE html><html><body>Sign in to Wi-Fi</body></html>") };
                page.Content.Headers.ContentType = new MediaTypeHeaderValue("text/html");
                return page;
            }
            if (!partial) (from, to) = (0, data.Length - 1);
            if (BeforeHeaders is not null)
            {
                try { await BeforeHeaders(n, from, ct); }
                catch (OperationCanceledException)
                {
                    Interlocked.Increment(ref _cancelled);
                    throw;
                }
            }
            Opened();
            var response = new HttpResponseMessage(partial ? HttpStatusCode.PartialContent : HttpStatusCode.OK)
            {
                Content = new StreamContent(new ChunkStream(this, n, from, to)),
            };
            response.Content.Headers.ContentLength = to - from + 1;
            if (partial) response.Content.Headers.ContentRange = new ContentRangeHeaderValue(from, to, data.Length);
            return response;
        }

        private sealed class ChunkStream(ScriptedServer server, int n, long from, long to) : Stream
        {
            private long _sent;
            private int _closed;

            protected override void Dispose(bool disposing)
            {
                if (Interlocked.Exchange(ref _closed, 1) == 0) server.Closed();
                base.Dispose(disposing);
            }

            public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
            {
                var delay = _sent == 0 && server.FirstByteDelay is not null ? server.FirstByteDelay(n, from) : server.ChunkDelay?.Invoke(n, from) ?? TimeSpan.Zero;
                try
                {
                    if (delay != TimeSpan.Zero) await Task.Delay(delay, ct);
                    if (server.BeforeChunk is { } wait) await wait(n, from, _sent, ct);
                }
                catch (OperationCanceledException)
                {
                    Interlocked.Increment(ref server._cancelled);
                    throw;
                }
                if (server.DropAfterBytes > 0 && _sent >= server.DropAfterBytes) throw new IOException("connection reset");
                var count = (int)Math.Min(Math.Min(buffer.Length, 64 * 1024), to - (from + _sent) + 1);
                if (count <= 0) return 0;
                server.Data.AsMemory((int)(from + _sent), count).CopyTo(buffer);
                _sent += count;
                return count;
            }

            public override int Read(byte[] buffer, int offset, int count) => ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();
            public override bool CanRead => true;
            public override bool CanSeek => false;
            public override bool CanWrite => false;
            public override long Length => throw new NotSupportedException();
            public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
            public override void Flush() { }
            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        }

        private byte[] Data => data;
    }
}
