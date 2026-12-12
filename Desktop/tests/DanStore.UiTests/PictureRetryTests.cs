using System.Collections.Concurrent;
using System.Net;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using DanStore.App.Controls;
using DanStore.App.Services;
using DanStore.App.ViewModels;
using DanStore.App.Views;
using DanStore.Core.Jobs;
using DanStore.Core.Library;
using DanStore.Core.Platform;
using static DanStore.UiTests.AccessibilityTests;

namespace DanStore.UiTests;

/// <summary>
/// A picture whose request was dropped is asked for again, so it doesn't stay
/// blank; and one already on this PC never waits behind downloads. An icon
/// that didn't come is asked for again when it shows again, or when the PC
/// is back online, and the log says once why it didn't come.
/// </summary>
public class PictureRetryTests
{
    // A 1 x 1 PNG.
    private static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==");

    private sealed class PictureServer(Func<int, HttpResponseMessage?> answer) : HttpMessageHandler
    {
        public int Requests;
        public readonly ConcurrentQueue<string> Asked = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Asked.Enqueue(request.RequestUri?.ToString() ?? "");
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

    [AvaloniaFact]
    public async Task A_picture_that_failed_straight_away_is_asked_for_again_next_time()
    {
        var online = false;
        var server = new PictureServer(_ => Volatile.Read(ref online) ? Picture() : null);
        var loader = Loader(server, retries: 0);

        Assert.Null(await loader.LoadAsync("https://example.test/e.png", 32));
        Volatile.Write(ref online, true);

        Assert.NotNull(await loader.LoadAsync("https://example.test/e.png", 32));
        Assert.Equal(2, server.Requests);
    }

    // ---- Icons come back ----

    /// <summary>An icon in a window by itself, with the app's pictures from <paramref name="server"/>.</summary>
    private static (AppServices Services, Window Window, Border Holder, AppIcon Icon) Shown(PictureServer server, string url)
    {
        var services = BrowsingUiTests.Services(BrowsingUiTests.TempRoot(), new BrowsingUiTests.FakeStore { Online = false });
        services.Images = Loader(server, retries: 0);
        var icon = new AppIcon { Width = 40, Height = 40, Title = "Paint", Source = url };
        var holder = new Border { Child = icon };
        var window = new Window { Width = 120, Height = 120, Content = holder };
        window.Show();
        return (services, window, holder, icon);
    }

    [AvaloniaFact]
    public async Task An_icon_that_didnt_come_is_asked_for_again_when_it_shows_again()
    {
        var online = false;
        var server = new PictureServer(_ => Volatile.Read(ref online) ? Picture() : null);
        var (services, window, holder, icon) = Shown(server, "https://example.test/paint.png");
        using (services)
        {
            await Until(() => icon.State == ImageState.Failed);
            Assert.True(icon.ShowsGlyph);
            Assert.Equal(1, server.Requests);

            // Scrolled away and back, with the connection back: asked for again, and shown.
            Volatile.Write(ref online, true);
            holder.Child = null;
            holder.Child = icon;
            await Until(() => icon.State == ImageState.Loaded);
            Assert.Equal(2, server.Requests);
            Assert.False(icon.ShowsGlyph);
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task Back_online_an_icon_that_didnt_come_is_asked_for_again()
    {
        var online = false;
        var server = new PictureServer(_ => Volatile.Read(ref online) ? Picture() : null);
        var (services, window, _, icon) = Shown(server, "https://example.test/paint.png");
        using (services)
        {
            await Until(() => icon.State == ImageState.Failed);

            Volatile.Write(ref online, true);
            services.Connectivity.Restore();
            await Until(() => icon.State == ImageState.Loaded);
            Assert.Equal(2, server.Requests);

            // One that is showing isn't asked for again.
            services.Connectivity.Restore();
            await Settle(200);
            Assert.Equal(2, server.Requests);
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task An_icon_the_server_doesnt_have_isnt_asked_for_again_when_it_shows_again()
    {
        var server = new PictureServer(_ => new HttpResponseMessage(HttpStatusCode.NotFound));
        var (services, window, holder, icon) = Shown(server, "https://example.test/none.png");
        using (services)
        {
            await Until(() => icon.State == ImageState.Failed);
            holder.Child = null;
            holder.Child = icon;
            services.Connectivity.Restore();
            await Settle(300);
            Assert.Equal(ImageState.Failed, icon.State);
            Assert.Equal(1, server.Requests);
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task A_picture_that_didnt_load_is_said_once_in_the_log_with_its_server_and_why()
    {
        var notes = new ConcurrentQueue<string>();
        var dropped = Loader(new PictureServer(_ => null), retries: 0);
        dropped.Note = notes.Enqueue;
        Assert.Null(await dropped.LoadAsync("https://pictures.example.test/a.png", 32));
        Assert.Null(await dropped.LoadAsync("https://pictures.example.test/a.png", 32));
        Assert.Null(await dropped.LoadAsync("https://pictures.example.test/a.png", 64));
        var line = Assert.Single(notes);
        Assert.StartsWith("A picture from pictures.example.test didn't load: HttpRequestException", line);
        Assert.Contains("The connection dropped (test)", line);
        Assert.DoesNotContain("a.png", line);

        // Each picture has its line, saying why in words.
        var busy = Loader(new PictureServer(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)), retries: 0);
        busy.Note = notes.Enqueue;
        Assert.Null(await busy.LoadAsync("https://busy.example.test/b.png", 32));
        var missing = Loader(new PictureServer(_ => new HttpResponseMessage(HttpStatusCode.NotFound)), retries: 0);
        missing.Note = notes.Enqueue;
        Assert.Null(await missing.LoadAsync("https://cdn.example.test/c.png", 32));
        Assert.Null(await missing.LoadAsync(Path.Combine(BrowsingUiTests.TempRoot(), "logo.png"), 32));
        Assert.Equal(
        [
            line,
            "A picture from busy.example.test didn't load: the server answered 503",
            "A picture from cdn.example.test didn't load: the server has no such picture",
            "A picture from this PC didn't load: the file isn't there",
        ], notes);
    }

    [AvaloniaFact]
    public async Task An_icon_seen_on_a_tile_shows_at_once_on_a_download_line()
    {
        var root = BrowsingUiTests.TempRoot();
        Directory.CreateDirectory(root);
        File.WriteAllText(Path.Combine(root, "jobs.json"), """
            {
              "jobs": [
                {
                  "request": { "productId": "9NT1R1C2HH7J", "title": "Claude", "kind": "Update", "iconUrl": "https://store-images.s-microsoft.com/image/apps.claude" },
                  "state": "Failed", "queuedAt": "2026-12-11T19:46:19", "finishedAt": "2026-12-11T19:52:39", "error": "The installer was cancelled."
                }
              ]
            }
            """);
        var services = BrowsingUiTests.Services(root, new BrowsingUiTests.FakeStore { Online = false });
        services.Installs.EnablePersistence(services.Paths.QueueFile);
        var server = new PictureServer(_ => null);
        services.Images = Loader(server, retries: 0);
        // Seen on a tile earlier in this run, at the tiles' size.
        using (var picture = new MemoryStream(Png)) services.Images.RememberIcon("9NT1R1C2HH7J", SearchViewModel.TileIconWidth, new Bitmap(picture));
        var vm = new MainViewModel(services);
        var window = new MainWindow { DataContext = vm, Width = 1100, Height = 560 };
        window.Show();
        using var s = new Session(window, vm, services, root);
        s.Vm.Navigate(NavItem.Downloads);
        var job = services.Installs.Jobs.Single();
        AppIcon? icon = null;
        await Until(() => (icon = ViewOf(s).GetVisualDescendants().OfType<AppIcon>().FirstOrDefault(i => i.DataContext == job && i.IsEffectivelyVisible)) is not null);

        Assert.Equal(SearchViewModel.TileIconWidth, icon!.DecodeWidth);
        Assert.Equal("9NT1R1C2HH7J", icon.ProductId);
        Assert.Equal(ImageState.Loaded, icon.State);
        // Other pages may ask for their own pictures meanwhile; this icon isn't asked for.
        Assert.DoesNotContain(server.Asked, u => u.Contains("apps.claude", StringComparison.Ordinal));
    }

    [AvaloniaFact]
    public async Task A_file_on_this_PC_that_cant_be_read_is_logged_without_its_path()
    {
        var notes = new ConcurrentQueue<string>();
        var loader = Loader(new PictureServer(_ => null), retries: 0);
        loader.Note = notes.Enqueue;
        loader.Warn = notes.Enqueue;
        // A folder named after its person, as C:\Users\<name> is.
        var folder = Path.Combine(BrowsingUiTests.TempRoot(), "Jane Private");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "logo.png");
        await File.WriteAllBytesAsync(path, Png);

        IOException locked;
        using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            // The code this system gives a file another program holds: 0x80070020 on Windows.
            locked = Assert.ThrowsAny<IOException>(() => File.ReadAllBytes(path));
            Assert.Null(await loader.LoadAsync(path, 32));
        }

        // What kind of error and its code: enough to tell a locked file from a missing one.
        var line = Assert.Single(notes);
        Assert.Equal($"A picture from this PC didn't load: IOException (0x{locked.HResult:X8})", line);
        if (OperatingSystem.IsWindows()) Assert.Equal(unchecked((int)0x80070020), locked.HResult);
        Assert.DoesNotContain("Jane", line, StringComparison.Ordinal);
        Assert.DoesNotContain("logo", line, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task A_jobs_picture_from_the_web_gives_way_to_the_installed_apps_own_logo()
    {
        var root = BrowsingUiTests.TempRoot();
        Directory.CreateDirectory(root);
        var logo = Path.Combine(root, "sample-logo.png");
        await File.WriteAllBytesAsync(logo, Png);
        File.WriteAllText(Path.Combine(root, "jobs.json"), """
            {
              "jobs": [
                {
                  "request": { "productId": "XPSAMPLEAPP01", "title": "Sample", "kind": "Install", "iconUrl": "https://example.invalid/sample.png" },
                  "state": "Completed", "queuedAt": "2026-12-11T19:46:19", "finishedAt": "2026-12-11T19:48:02", "statusText": "Installed"
                },
                {
                  "request": { "productId": "XPOTHERAPP001", "title": "Other", "kind": "Install", "iconUrl": "https://example.invalid/other.png" },
                  "state": "Failed", "queuedAt": "2026-12-11T19:46:20", "finishedAt": "2026-12-11T19:48:03", "error": "The installer was cancelled."
                }
              ]
            }
            """);
        var services = BrowsingUiTests.Services(root, new BrowsingUiTests.FakeStore { Online = false });
        services.Installs.EnablePersistence(services.Paths.QueueFile);
        services.Images = Loader(new PictureServer(_ => null), retries: 0);
        var vm = new MainViewModel(services);
        var window = new MainWindow { DataContext = vm, Width = 1100, Height = 560 };
        window.Show();
        using var s = new Session(window, vm, services, root);
        var sample = services.Installs.Jobs.Single(j => j.Title == "Sample");
        var other = services.Installs.Jobs.Single(j => j.Title == "Other");

        // Sample is installed, with its own logo on this PC; Other isn't.
        services.Library.Record(new LibraryEntry { ProductId = "XPSAMPLEAPP01", Title = "Sample", IsWin32 = true });
        services.State.Apps = [new InstalledApp { Id = "Sample", Name = "Sample", Kind = InstalledKind.Program, LogoPath = logo }];
        services.State.RecountUpdates();

        await Until(() => sample.IconUrl == logo);
        Assert.Equal("https://example.invalid/other.png", other.IconUrl);
    }
}
