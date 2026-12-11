using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using DanStore.Core.Downloads;
using DanStore.Core.Store;

namespace DanStore.Tests;

/// <summary>
/// How DanStore opens and keeps connections: raced connects for networks
/// that lose packets, HTTP/2 for the Store's APIs, and opening connections
/// ahead of time. The race is tested with fake connects; the rest over the
/// loopback address, never the internet.
/// </summary>
public sealed class StoreHttpTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("danstore-http-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); }
        catch (IOException) { }
    }

    // ---- The race, with fake connects ----

    private sealed class FakeConnection(int index) : IDisposable
    {
        public int Index { get; } = index;
        public bool Disposed { get; private set; }
        public void Dispose() => Disposed = true;
    }

    private static TimeSpan Ms(int ms) => TimeSpan.FromMilliseconds(ms);

    private static async Task WaitUntil(Func<bool> condition, string what)
    {
        var clock = Stopwatch.StartNew();
        while (!condition())
        {
            if (clock.Elapsed > TimeSpan.FromSeconds(5)) Assert.Fail($"Still waiting for {what}.");
            await Task.Delay(10);
        }
    }

    [Fact]
    public async Task A_hung_connect_is_overtaken_by_the_next_attempt()
    {
        var tokens = new ConcurrentDictionary<int, CancellationToken>();
        var won = await ConnectionRace.RunAsync(3, [Ms(50), TimeSpan.FromSeconds(5)], async (i, ct) =>
        {
            tokens[i] = ct;
            if (i == 0) await Task.Delay(Timeout.Infinite, ct);
            return new FakeConnection(i);
        }, CancellationToken.None);

        Assert.Equal(1, won.Index);
        // The first attempt was called off, and the third never needed.
        Assert.True(tokens[0].IsCancellationRequested);
        Assert.False(tokens.ContainsKey(2));
    }

    [Fact]
    public async Task An_attempt_that_connects_after_losing_is_closed()
    {
        var late = new FakeConnection(0);
        var won = await ConnectionRace.RunAsync(2, [Ms(50)], async (i, _) =>
        {
            if (i == 0)
            {
                await Task.Delay(1000); // a slow connect that doesn't notice being called off
                return late;
            }
            return new FakeConnection(1);
        }, CancellationToken.None);

        Assert.Equal(1, won.Index);
        await WaitUntil(() => late.Disposed, "the late connection to be closed");
        Assert.False(won.Disposed);
    }

    [Fact]
    public async Task An_attempt_that_fails_outright_lets_the_next_start_at_once()
    {
        var started = new ConcurrentQueue<int>();
        var clock = Stopwatch.StartNew();
        var won = await ConnectionRace.RunAsync(3, [TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(20)], (i, _) =>
        {
            started.Enqueue(i);
            return i == 0
                ? Task.FromException<FakeConnection>(new SocketException((int)SocketError.NetworkUnreachable))
                : Task.FromResult(new FakeConnection(i));
        }, CancellationToken.None);

        Assert.Equal(1, won.Index);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5), $"took {clock.Elapsed}");
        Assert.Equal([0, 1], started);
    }

    [Fact]
    public async Task When_every_attempt_fails_the_errors_come_back_together()
    {
        var clock = Stopwatch.StartNew();
        var ex = await Assert.ThrowsAsync<AggregateException>(() => ConnectionRace.RunAsync<FakeConnection>(3, [TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(20)],
            (i, _) => Task.FromException<FakeConnection>(new SocketException((int)SocketError.ConnectionRefused)), CancellationToken.None));

        Assert.Equal(3, ex.InnerExceptions.Count);
        Assert.All(ex.InnerExceptions, e => Assert.Equal(SocketError.ConnectionRefused, Assert.IsType<SocketException>(e).SocketErrorCode));
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5), $"took {clock.Elapsed}");

        // One attempt's failure comes back as it is.
        await Assert.ThrowsAsync<SocketException>(() => ConnectionRace.RunAsync<FakeConnection>(1, [],
            (_, _) => throw new SocketException((int)SocketError.TimedOut), CancellationToken.None));
    }

    [Fact]
    public async Task Cancelling_calls_off_every_attempt()
    {
        using var cts = new CancellationTokenSource();
        var tokens = new ConcurrentQueue<CancellationToken>();
        cts.CancelAfter(Ms(1000)); // long enough for all three to start, even on a slow machine
        var clock = Stopwatch.StartNew();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ConnectionRace.RunAsync(3, [Ms(20), Ms(40)], async (_, ct) =>
        {
            tokens.Enqueue(ct);
            await Task.Delay(Timeout.Infinite, ct);
            return new FakeConnection(0);
        }, cts.Token));

        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5), $"took {clock.Elapsed}");
        Assert.Equal(3, tokens.Count);
        Assert.All(tokens, t => Assert.True(t.IsCancellationRequested));
    }

    [Fact]
    public void Addresses_alternate_between_ipv6_and_ipv4()
    {
        IPAddress A(string s) => IPAddress.Parse(s);
        Assert.Equal([A("::1"), A("10.0.0.1"), A("::2")], ConnectionRace.Interleave([A("::1"), A("::2"), A("10.0.0.1")]));
        Assert.Equal([A("10.0.0.1"), A("::1"), A("10.0.0.2"), A("::2")], ConnectionRace.Interleave([A("10.0.0.1"), A("10.0.0.2"), A("::1"), A("::2")]));
        Assert.Equal([A("10.0.0.1"), A("10.0.0.2")], ConnectionRace.Interleave([A("10.0.0.1"), A("10.0.0.2")]));
        Assert.Empty(ConnectionRace.Interleave([]));
    }

    // ---- The shared client ----

    private sealed class Recorder(Func<HttpRequestMessage, HttpResponseMessage>? answer = null) : HttpMessageHandler
    {
        public ConcurrentQueue<HttpRequestMessage> Requests { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Enqueue(request);
            return Task.FromResult(answer?.Invoke(request) ?? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}") });
        }
    }

    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task A_server_error_is_said_in_plain_words_and_its_status_kept_for_the_log(HttpStatusCode status)
    {
        using var http = new StoreHttp(new Recorder(_ => new HttpResponseMessage(status)));

        var store = await Assert.ThrowsAsync<StoreServiceException>(() => http.GetStringAsync("https://displaycatalog.mp.microsoft.com/v7.0/products?x=1", CancellationToken.None));
        Assert.Equal("The Store didn't answer. Try again in a moment.", store.Message);
        Assert.Equal((int)status, store.StatusCode);
        // What the server said stays for the log, never for the person.
        Assert.Equal($"displaycatalog.mp.microsoft.com answered HTTP {(int)status}.", store.Detail);
        Assert.Contains($"answered HTTP {(int)status}", DanStore.Core.Log.Causes(store));

        // DanStore's own website (its update) is named as that, not the Store.
        var website = await Assert.ThrowsAsync<StoreServiceException>(() => http.GetBytesAsync(DanStore.Core.AppInfo.UpdateManifestUrl, CancellationToken.None));
        Assert.Equal("DanStore's website didn't answer. Try again in a moment.", website.Message);
        Assert.DoesNotContain("HTTP", website.Message);
    }

    [Fact]
    public void The_shared_handler_races_connects_and_keeps_connections()
    {
        using var handler = StoreHttp.CreateHandler();
        Assert.NotNull(handler.ConnectCallback);
        Assert.Equal(TimeSpan.FromSeconds(30), handler.ConnectTimeout);
        Assert.Equal(StoreHttp.ConnectTimeout, handler.ConnectTimeout);
        Assert.True(handler.PooledConnectionIdleTimeout >= TimeSpan.FromMinutes(10));
        Assert.True(handler.PooledConnectionLifetime >= TimeSpan.FromMinutes(15));
        Assert.True(handler.EnableMultipleHttp2Connections);
    }

    [Fact]
    public async Task Store_requests_ask_for_http2_and_take_less()
    {
        var recorder = new Recorder();
        using var http = new StoreHttp(recorder);
        await http.GetStringAsync("https://displaycatalog.example.test/v7.0/products", CancellationToken.None);
        var request = Assert.Single(recorder.Requests);
        Assert.Equal(HttpVersion.Version20, request.Version);
        Assert.Equal(HttpVersionPolicy.RequestVersionOrLower, request.VersionPolicy);
        Assert.True(request.Headers.Contains("MS-CV"));
    }

    [Fact]
    public async Task Prewarming_opens_each_host_once_and_never_throws()
    {
        var recorder = new Recorder(r => r.RequestUri!.Host == "down.example.test"
            ? throw new HttpRequestException("No such host is known.")
            : new HttpResponseMessage(HttpStatusCode.NotFound));
        using var http = new StoreHttp(recorder);
        await http.PrewarmAsync(new Uri("https://up.example.test/v7.0/products?x=1"), new Uri("https://up.example.test/other"), new Uri("https://down.example.test/"));

        Assert.Equal(["https://down.example.test/", "https://up.example.test/"], recorder.Requests.Select(r => r.RequestUri!.ToString()).Order());
        Assert.All(recorder.Requests, r => Assert.Equal(HttpMethod.Head, r.Method));
        Assert.Contains(StoreHttp.StoreHosts, h => h.Host == "fe3cr.delivery.mp.microsoft.com");
    }

    // ---- Real connections over the loopback address ----

    /// <summary>A tiny HTTP/1.1 file server on 127.0.0.1, enough for real sockets to go through the racing connect.</summary>
    private sealed class LoopbackServer : IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource _stop = new();
        private readonly byte[] _content;
        private readonly TimeSpan _holdBeforeBody;
        private int _active;
        private int _maxActive;

        public LoopbackServer(byte[] content, TimeSpan holdBeforeBody = default)
        {
            _content = content;
            _holdBeforeBody = holdBeforeBody;
            _listener.Start();
            _ = AcceptAsync();
        }

        public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

        /// <summary>The most requests that were being served at the same time.</summary>
        public int MaxConcurrent => Volatile.Read(ref _maxActive);

        public ConcurrentQueue<string> RequestLines { get; } = new();

        private async Task AcceptAsync()
        {
            while (true)
            {
                TcpClient client;
                try
                {
                    client = await _listener.AcceptTcpClientAsync(_stop.Token);
                }
                catch (Exception)
                {
                    return; // stopped
                }
                _ = ServeAsync(client);
            }
        }

        private async Task ServeAsync(TcpClient client)
        {
            var active = Interlocked.Increment(ref _active);
            for (var seen = MaxConcurrent; active > seen; seen = MaxConcurrent)
            {
                if (Interlocked.CompareExchange(ref _maxActive, active, seen) == seen) break;
            }
            try
            {
                using (client)
                {
                    var stream = client.GetStream();
                    using var reader = new StreamReader(stream, Encoding.ASCII, false, 4096, leaveOpen: true);
                    var requestLine = await reader.ReadLineAsync(_stop.Token);
                    if (string.IsNullOrEmpty(requestLine)) return;
                    RequestLines.Enqueue(requestLine);
                    string? range = null;
                    for (string? line; !string.IsNullOrEmpty(line = await reader.ReadLineAsync(_stop.Token));)
                    {
                        if (line.StartsWith("Range:", StringComparison.OrdinalIgnoreCase)) range = line[6..].Trim();
                    }

                    long from = 0, to = _content.Length - 1;
                    if (range is not null)
                    {
                        var bounds = range["bytes=".Length..].Split('-');
                        from = long.Parse(bounds[0]);
                        if (bounds[1].Length > 0) to = Math.Min(long.Parse(bounds[1]), to);
                    }
                    var length = to - from + 1;
                    var headers = $"HTTP/1.1 {(range is null ? "200 OK" : "206 Partial Content")}\r\n" +
                                  $"Content-Length: {length}\r\nAccept-Ranges: bytes\r\n" +
                                  (range is null ? "" : $"Content-Range: bytes {from}-{to}/{_content.Length}\r\n") +
                                  "Content-Type: application/octet-stream\r\nConnection: close\r\n\r\n";
                    await stream.WriteAsync(Encoding.ASCII.GetBytes(headers), _stop.Token);
                    if (requestLine.StartsWith("HEAD ", StringComparison.Ordinal)) return;
                    // Holding each body a moment makes parts that run in parallel overlap visibly.
                    if (length > 1 && _holdBeforeBody > TimeSpan.Zero) await Task.Delay(_holdBeforeBody, _stop.Token);
                    await stream.WriteAsync(_content.AsMemory((int)from, (int)length), _stop.Token);
                }
            }
            catch (Exception)
            {
                // The client went away; nothing to do.
            }
            finally
            {
                Interlocked.Decrement(ref _active);
            }
        }

        public void Dispose()
        {
            _stop.Cancel();
            _listener.Stop();
        }
    }

    [Fact]
    public async Task Real_connections_go_through_the_race()
    {
        using var server = new LoopbackServer("ok"u8.ToArray());
        using var http = new StoreHttp();
        var clock = Stopwatch.StartNew();
        // "localhost" usually resolves to ::1 first, where nothing listens: that attempt fails and 127.0.0.1 gets through.
        var text = await http.GetStringAsync($"http://localhost:{server.Port}/hello", CancellationToken.None, "text/plain").WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal("ok", text);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(10), $"took {clock.Elapsed}");
        // Plain http can't negotiate HTTP/2, so it falls back to 1.1.
        Assert.EndsWith("HTTP/1.1", Assert.Single(server.RequestLines));
    }

    [Fact]
    public async Task Downloads_still_fetch_their_parts_in_parallel()
    {
        var data = RandomNumberGenerator.GetBytes(16 * 1024 * 1024);
        using var server = new LoopbackServer(data, holdBeforeBody: Ms(300));
        using var downloader = new Downloader { Connections = 4 };
        var path = Path.Combine(_dir, "big.bin");
        var request = new DownloadRequest(new Uri($"http://127.0.0.1:{server.Port}/big.bin"), path)
        {
            ExpectedSize = data.Length,
            Sha256 = Convert.ToHexStringLower(SHA256.HashData(data)),
        };
        await downloader.DownloadAsync(request, null, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(60));

        Assert.True(File.ReadAllBytes(path).AsSpan().SequenceEqual(data));
        // The size is known, so no probe: four parts at once, each on its own HTTP/1.1 connection.
        Assert.True(server.MaxConcurrent >= 2, $"at most {server.MaxConcurrent} at once");
        Assert.True(server.RequestLines.Count >= 4, $"{server.RequestLines.Count} requests");
        Assert.All(server.RequestLines, l => Assert.EndsWith("HTTP/1.1", l));
    }
}
