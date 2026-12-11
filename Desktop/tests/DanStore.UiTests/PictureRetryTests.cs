using System.Net;
using Avalonia.Headless.XUnit;
using DanStore.App.Services;

namespace DanStore.UiTests;

/// <summary>
/// A picture whose request was dropped is asked for again, so it doesn't stay
/// blank; and one already on this PC never waits behind downloads.
/// </summary>
public class PictureRetryTests
{
    // A 1 x 1 PNG.
    private static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==");

    private sealed class PictureServer(Func<int, HttpResponseMessage?> answer) : HttpMessageHandler
    {
        public int Requests;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var n = Interlocked.Increment(ref Requests);
            return answer(n) is { } response
                ? Task.FromResult(response)
                : Task.FromException<HttpResponseMessage>(new HttpRequestException("The connection dropped (test)"));
        }
    }

    private static HttpResponseMessage Picture() => new(HttpStatusCode.OK) { Content = new ByteArrayContent(Png) };

    private static ImageLoader Loader(PictureServer server, int retries = 2) =>
        new(BrowsingUiTests.TempRoot(), server) { Retries = Enumerable.Repeat(TimeSpan.FromMilliseconds(10), retries).ToArray() };

    [AvaloniaFact]
    public async Task A_dropped_request_is_asked_again_and_the_picture_shows()
    {
        var server = new PictureServer(n => n <= 2 ? null : Picture());

        var bitmap = await Loader(server).LoadAsync("https://example.test/a.png", 32);

        Assert.NotNull(bitmap);
        Assert.Equal(3, server.Requests);
    }

    [AvaloniaFact]
    public async Task A_busy_server_is_asked_again_too()
    {
        var server = new PictureServer(n => n == 1 ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) : Picture());

        Assert.NotNull(await Loader(server).LoadAsync("https://example.test/b.png", 32));
        Assert.Equal(2, server.Requests);
    }

    [AvaloniaFact]
    public async Task A_picture_that_isnt_there_isnt_asked_for_again()
    {
        var server = new PictureServer(_ => new HttpResponseMessage(HttpStatusCode.NotFound));

        Assert.Null(await Loader(server).LoadAsync("https://example.test/c.png", 32));
        Assert.Equal(1, server.Requests);
    }

    /// <summary>A server that takes every request and never answers.</summary>
    private sealed class StuckServer : HttpMessageHandler
    {
        public int Requests;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Interlocked.Increment(ref Requests);
            return Task.Delay(Timeout.Infinite, ct).ContinueWith<HttpResponseMessage>(_ => throw new TaskCanceledException(), TaskScheduler.Default);
        }
    }

    [AvaloniaFact]
    public async Task A_picture_on_disk_shows_at_once_while_every_download_is_stuck()
    {
        var server = new StuckServer();
        var loader = new ImageLoader(BrowsingUiTests.TempRoot(), server) { Retries = [] };

        // Eight downloads that never finish take every place there is for downloading.
        var stuck = Enumerable.Range(0, 8).Select(i => loader.LoadAsync($"https://example.test/stuck{i}.png", 32)).ToList();
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (Volatile.Read(ref server.Requests) < 8 && DateTime.UtcNow < deadline) await Task.Delay(10);
        Assert.Equal(8, server.Requests);

        // A picture saved on an earlier visit needs none of them.
        const string saved = "https://example.test/saved.png";
        await File.WriteAllBytesAsync(loader.CacheFile(saved), Png);
        var load = loader.LoadAsync(saved, 32);
        Assert.Same(load, await Task.WhenAny(load, Task.Delay(TimeSpan.FromSeconds(3))));
        Assert.NotNull(await load);
        Assert.Equal(8, server.Requests);
        Assert.All(stuck, task => Assert.False(task.IsCompleted));
    }

    [AvaloniaFact]
    public async Task It_gives_up_after_its_tries_and_shows_the_placeholder()
    {
        var server = new PictureServer(_ => null);

        Assert.Null(await Loader(server).LoadAsync("https://example.test/d.png", 32));
        Assert.Equal(3, server.Requests);
    }
}
