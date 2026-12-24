using System.Net;
using System.Net.Sockets;
using System.Text;
using DanStore.Core.Downloads;

namespace DanStore.Tests;

/// <summary>
/// Two downloads from one server, over real connections: a big one set to 16
/// connections no longer leaves the next one waiting in line. (Windows
/// Terminal's 23 MB took 11 minutes next to ChatGPT's 816 MB, its first byte
/// coming after 7.)
/// </summary>
[Collection(TimingCollection.Name)]
public sealed class DownloadsTogetherTests : IDisposable
{
    private const int MB = 1024 * 1024;
    private readonly string _dir = Directory.CreateTempSubdirectory("danstore-together-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); }
        catch (IOException) { }
    }

    [Fact]
    public async Task A_small_download_doesnt_wait_for_a_big_one_that_uses_every_connection()
    {
        using var server = new SlowBigFile(small: 2 * MB);
        using var downloader = new Downloader { Connections = 16 };
        using var stop = new CancellationTokenSource();
        var big = downloader.DownloadAsync(new DownloadRequest(new Uri($"http://127.0.0.1:{server.Port}/big"), Path.Combine(_dir, "big.bin")) { ExpectedSize = SlowBigFile.BigSize }, null, stop.Token);
        for (var i = 0; i < 200 && server.BigOpen < 16; i++) await Task.Delay(25);
        Assert.True(server.BigOpen >= 16, $"the big download has {server.BigOpen} connections");

        var small = Path.Combine(_dir, "small.bin");
        await downloader.DownloadAsync(new DownloadRequest(new Uri($"http://127.0.0.1:{server.Port}/small"), small) { ExpectedSize = 2 * MB }, null, CancellationToken.None)
            .WaitAsync(TimeSpan.FromSeconds(6));

        Assert.Equal(2 * MB, new FileInfo(small).Length);
        Assert.False(big.IsCompleted);
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => big);
    }

    [Fact]
    public void Connections_are_shared_out_and_every_download_gets_some()
    {
        using var downloader = new Downloader();
        Assert.Equal(16, downloader.TakeConnections(16));
        Assert.Equal(16, downloader.TakeConnections(16));
        // Everything is in use: enough to move, never none.
        Assert.Equal(Downloader.FewestConnections, downloader.TakeConnections(16));
        Assert.Equal(1, downloader.TakeConnections(1));
        downloader.ReturnConnections(16);
        Assert.Equal(11, downloader.TakeConnections(16));
        Assert.Equal(0, downloader.TakeConnections(0));
    }

    /// <summary>A server on 127.0.0.1 whose big file starts and then never gets on, and whose small one comes at once.</summary>
    private sealed class SlowBigFile : IDisposable
    {
        public const long BigSize = 400L * MB;
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource _stop = new();
        private readonly int _small;
        private int _bigOpen;

        public SlowBigFile(int small)
        {
            _small = small;
            _listener.Start();
            _ = AcceptAsync();
        }

        public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;
        public int BigOpen => Volatile.Read(ref _bigOpen);

        private async Task AcceptAsync()
        {
            try
            {
                while (true) _ = ServeAsync(await _listener.AcceptTcpClientAsync(_stop.Token));
            }
            catch (Exception ex) when (ex is OperationCanceledException or SocketException or ObjectDisposedException) { }
        }

        private async Task ServeAsync(TcpClient client)
        {
            using var _ = client;
            try
            {
                var stream = client.GetStream();
                using var reader = new StreamReader(stream, Encoding.ASCII, false, 4096, leaveOpen: true);
                while (await reader.ReadLineAsync(_stop.Token) is { Length: > 0 } request)
                {
                    var big = request.Contains("/big", StringComparison.Ordinal);
                    var size = big ? BigSize : _small;
                    long from = 0, to = size - 1;
                    var ranged = false;
                    while (await reader.ReadLineAsync(_stop.Token) is { Length: > 0 } line)
                    {
                        if (!line.StartsWith("Range: bytes=", StringComparison.OrdinalIgnoreCase)) continue;
                        var bounds = line["Range: bytes=".Length..].Split('-');
                        from = long.Parse(bounds[0]);
                        if (bounds[1].Length > 0) to = Math.Min(to, long.Parse(bounds[1]));
                        ranged = true;
                    }
                    var head = $"HTTP/1.1 {(ranged ? "206 Partial Content" : "200 OK")}\r\nContent-Length: {to - from + 1}\r\nAccept-Ranges: bytes\r\n"
                               + (ranged ? $"Content-Range: bytes {from}-{to}/{size}\r\n" : "") + "Content-Type: application/octet-stream\r\n\r\n";
                    await stream.WriteAsync(Encoding.ASCII.GetBytes(head), _stop.Token);
                    if (request.StartsWith("HEAD ", StringComparison.Ordinal)) continue;
                    if (!big || to - from < 1024)
                    {
                        await stream.WriteAsync(new byte[to - from + 1], _stop.Token);
                        continue;
                    }
                    await stream.WriteAsync(new byte[1024], _stop.Token);
                    Interlocked.Increment(ref _bigOpen);
                    await Task.Delay(Timeout.Infinite, _stop.Token);
                }
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException or SocketException or ObjectDisposedException) { }
        }

        public void Dispose()
        {
            _stop.Cancel();
            _listener.Stop();
        }
    }
}
