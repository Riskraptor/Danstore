using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using DanStore.Core.Downloads;
using DanStore.Core.Platform;

namespace DanStore.Tests;

public sealed class DownloaderTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "danstore-tests", Guid.NewGuid().ToString("N"));

    public DownloaderTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private static byte[] Payload(int size)
    {
        var data = new byte[size];
        new Random(42).NextBytes(data);
        return data;
    }

    private static string Sha256(byte[] data) => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();

    [Fact]
    public async Task Parallel_ranges_rebuild_the_exact_file()
    {
        var data = Payload(13 * 1024 * 1024 + 17);
        var server = new FakeServer(data);
        using var downloader = new Downloader(server) { Connections = 4 };
        var path = Path.Combine(_dir, "app.msix");
        await downloader.DownloadAsync(new DownloadRequest(new Uri("https://cdn.test/app"), path) { Sha256 = Sha256(data), ExpectedSize = data.Length }, null, CancellationToken.None);
        Assert.Equal(data, await File.ReadAllBytesAsync(path));
        Assert.True(server.RangeRequests >= 3, $"only {server.RangeRequests} range requests");
        Assert.False(File.Exists(path + ".part"));
        Assert.False(File.Exists(path + ".dstate"));
    }

    [Fact]
    public async Task Windows_update_sha1_digest_is_checked()
    {
        var data = Payload(100_000);
        using var downloader = new Downloader(new FakeServer(data));
        var path = Path.Combine(_dir, "dep.appx");
        var digest = Convert.ToBase64String(SHA1.HashData(data));
        await downloader.DownloadAsync(new DownloadRequest(new Uri("https://cdn.test/dep"), path) { Digest = digest, DigestAlgorithm = "SHA1" }, null, CancellationToken.None);
        Assert.True(File.Exists(path));
    }

    [Fact]
    public async Task Damaged_download_is_rejected_and_removed()
    {
        var data = Payload(200_000);
        using var downloader = new Downloader(new FakeServer(data));
        var path = Path.Combine(_dir, "bad.msix");
        var ex = await Assert.ThrowsAsync<DownloadFailedException>(() =>
            downloader.DownloadAsync(new DownloadRequest(new Uri("https://cdn.test/x"), path) { Sha256 = new string('0', 64) }, null, CancellationToken.None));
        Assert.Contains("checksum", ex.Message);
        Assert.False(File.Exists(path));
        Assert.False(File.Exists(path + ".part"));
    }

    [Fact]
    public async Task Damaged_once_is_downloaded_again()
    {
        var data = Payload(300_000);
        // The first pass (size check and the one range) arrives damaged.
        var server = new FakeServer(data) { CorruptRequests = 2 };
        using var downloader = new Downloader(server) { Connections = 1 };
        var path = Path.Combine(_dir, "retry.msix");
        await downloader.DownloadAsync(new DownloadRequest(new Uri("https://cdn.test/d"), path) { Sha256 = Sha256(data) }, null, CancellationToken.None);
        Assert.Equal(data, await File.ReadAllBytesAsync(path));
        Assert.True(server.Requests >= 4, $"{server.Requests} requests");
    }

    [Fact]
    public async Task A_long_network_outage_is_waited_out()
    {
        var data = Payload(600_000);
        // Twelve failed attempts: twice what used to be the limit.
        var server = new FakeServer(data) { FailCount = 12 };
        using var downloader = new Downloader(server) { MaxRetryDelay = TimeSpan.FromMilliseconds(20) };
        var path = Path.Combine(_dir, "outage.msix");
        var sawWaiting = false;
        await downloader.DownloadAsync(new DownloadRequest(new Uri("https://cdn.test/o"), path) { Sha256 = Sha256(data) },
            new Progress(p => sawWaiting |= p.WaitingForNetwork), CancellationToken.None);
        Assert.Equal(data, await File.ReadAllBytesAsync(path));
        Assert.True(sawWaiting, "never reported waiting for the network");
    }

    [Fact]
    public async Task An_outage_mid_download_resumes_instead_of_restarting()
    {
        var data = Payload(2 * 1024 * 1024);
        // Request 1 sizes the file, request 2 drops after 512 KB, then ten requests find no network.
        var server = new FakeServer(data) { DropAfterBytes = 512 * 1024, DropsLeft = 1, FailFrom = 3, FailCount = 10 };
        using var downloader = new Downloader(server) { Connections = 1, MaxRetryDelay = TimeSpan.FromMilliseconds(20) };
        var path = Path.Combine(_dir, "midway.msix");
        await downloader.DownloadAsync(new DownloadRequest(new Uri("https://cdn.test/m"), path) { Sha256 = Sha256(data), ExpectedSize = data.Length }, null, CancellationToken.None);
        Assert.Equal(data, await File.ReadAllBytesAsync(path));
        Assert.True(server.BytesServed < data.Length + 256 * 1024, $"served {server.BytesServed} for {data.Length}");
    }

    [Fact]
    public async Task Gives_up_when_the_network_stays_away()
    {
        var data = Payload(100_000);
        var server = new FakeServer(data) { FailCount = int.MaxValue };
        using var downloader = new Downloader(server) { Patience = TimeSpan.FromMilliseconds(300), MaxRetryDelay = TimeSpan.FromMilliseconds(50) };
        var path = Path.Combine(_dir, "offline.msix");
        var ex = await Assert.ThrowsAsync<DownloadFailedException>(() =>
            downloader.DownloadAsync(new DownloadRequest(new Uri("https://cdn.test/n"), path) { Sha256 = Sha256(data) }, null, CancellationToken.None));
        Assert.Contains("Couldn't reach", ex.Message);
    }

    [Fact]
    public async Task With_no_internet_a_download_waits_past_its_patience_until_it_is_back()
    {
        var data = Payload(100_000);
        var internet = new InternetState { IsOnline = false };
        var server = new FakeServer(data) { Offline = () => !internet.IsOnline };
        using var downloader = new Downloader(server) { Internet = internet, Patience = TimeSpan.FromMilliseconds(200), MaxRetryDelay = TimeSpan.FromMilliseconds(50) };
        var path = Path.Combine(_dir, "later.msix");
        var sawOffline = false;
        var download = downloader.DownloadAsync(new DownloadRequest(new Uri("https://cdn.test/l"), path) { Sha256 = Sha256(data) },
            new Progress(p => sawOffline |= p.Offline && p.WaitingForNetwork), CancellationToken.None);

        // Well past its patience, it's still waiting rather than failed.
        await Task.Delay(800);
        Assert.False(download.IsCompleted, download.Exception?.Message);
        Assert.True(sawOffline, "never said it was waiting for the internet");

        internet.IsOnline = true;
        await download.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(data, await File.ReadAllBytesAsync(path));
    }

    [Fact]
    public async Task Losing_the_internet_mid_download_resumes_where_it_stopped_once_it_is_back()
    {
        var data = Payload(2 * 1024 * 1024);
        var internet = new InternetState();
        var cutOnce = 0;
        FakeServer? server = null;
        server = new FakeServer(data)
        {
            DropAfterBytes = 512 * 1024,
            DropsLeft = 1,
            Offline = () => !internet.IsOnline,
            // When the dropped download asks to carry on, the internet is gone (for a second).
            BeforeRangeReply = (from, to) =>
            {
                if (from > 0 && Interlocked.Exchange(ref cutOnce, 1) == 0)
                {
                    internet.IsOnline = false;
                    Task.Delay(1000).ContinueWith(t => internet.IsOnline = true, TaskScheduler.Default);
                }
                return Task.CompletedTask;
            },
        };
        using var downloader = new Downloader(server) { Internet = internet, Connections = 1, Patience = TimeSpan.FromMilliseconds(200), MaxRetryDelay = TimeSpan.FromMilliseconds(50) };
        var path = Path.Combine(_dir, "resumed.msix");
        await downloader.DownloadAsync(new DownloadRequest(new Uri("https://cdn.test/r"), path) { Sha256 = Sha256(data), ExpectedSize = data.Length }, null, CancellationToken.None)
            .WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Equal(data, await File.ReadAllBytesAsync(path));
        Assert.Equal(1, cutOnce);
        // Carried on from where it stopped: nothing (much) downloaded twice.
        Assert.True(server.BytesServed < data.Length + 256 * 1024, $"served {server.BytesServed} for {data.Length}");
    }

    [Fact]
    public async Task A_stall_while_online_still_fails_with_a_clear_message()
    {
        var data = Payload(100_000);
        // Windows says it's online, yet nothing gets through: that's a real failure.
        var server = new FakeServer(data) { FailCount = int.MaxValue };
        using var downloader = new Downloader(server) { Internet = new InternetState { IsOnline = true }, Patience = TimeSpan.FromMilliseconds(300), MaxRetryDelay = TimeSpan.FromMilliseconds(50) };
        var ex = await Assert.ThrowsAsync<DownloadFailedException>(() =>
            downloader.DownloadAsync(new DownloadRequest(new Uri("https://cdn.test/s"), Path.Combine(_dir, "stall.msix")) { Sha256 = Sha256(data) }, null, CancellationToken.None));
        Assert.Contains("Couldn't reach", ex.Message);
    }

    [Fact]
    public async Task Waiting_for_the_internet_ends_when_it_is_back_or_after_the_recheck()
    {
        var internet = new InternetState();
        await internet.WaitAsync(TimeSpan.FromSeconds(30), CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(1));

        internet.IsOnline = false;
        var watch = Stopwatch.StartNew();
        await internet.WaitAsync(TimeSpan.FromMilliseconds(100), CancellationToken.None);
        Assert.True(watch.Elapsed >= TimeSpan.FromMilliseconds(80), $"took {watch.Elapsed}");

        var back = internet.WaitAsync(TimeSpan.FromSeconds(30), CancellationToken.None);
        Assert.False(back.IsCompleted);
        internet.IsOnline = true;
        await back.WaitAsync(TimeSpan.FromSeconds(1));

        internet.IsOnline = false;
        using var cancel = new CancellationTokenSource(50);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => internet.WaitAsync(TimeSpan.FromSeconds(30), cancel.Token));
    }

    [Fact]
    public async Task A_failure_just_as_the_internet_comes_back_still_counts_as_no_internet()
    {
        var internet = new InternetState();
        // Never offline: a failure is a failure.
        Assert.False(internet.OfflineWithin(TimeSpan.FromSeconds(30)));
        internet.IsOnline = false;
        Assert.True(internet.OfflineWithin(TimeSpan.Zero));
        internet.IsOnline = true;
        Assert.True(internet.OfflineWithin(TimeSpan.FromSeconds(30)));
        await Task.Delay(150);
        Assert.False(internet.OfflineWithin(TimeSpan.FromMilliseconds(100)));
    }

    [Fact]
    public async Task Timeouts_are_retried_not_taken_for_a_cancel()
    {
        var data = Payload(200_000);
        using var downloader = new Downloader(new FakeServer(data) { TimeoutRequests = 2 }) { MaxRetryDelay = TimeSpan.FromMilliseconds(20) };
        var path = Path.Combine(_dir, "timeout.msix");
        await downloader.DownloadAsync(new DownloadRequest(new Uri("https://cdn.test/t"), path) { Sha256 = Sha256(data) }, null, CancellationToken.None);
        Assert.Equal(data, await File.ReadAllBytesAsync(path));
    }

    [Fact]
    public async Task A_busy_server_is_retried()
    {
        var data = Payload(200_000);
        using var downloader = new Downloader(new FakeServer(data) { BusyRequests = 3 }) { MaxRetryDelay = TimeSpan.FromMilliseconds(20) };
        var path = Path.Combine(_dir, "busy.msix");
        await downloader.DownloadAsync(new DownloadRequest(new Uri("https://cdn.test/b"), path) { Sha256 = Sha256(data) }, null, CancellationToken.None);
        Assert.Equal(data, await File.ReadAllBytesAsync(path));
    }

    [Fact]
    public async Task A_changed_server_copy_starts_over()
    {
        var data = Payload(300_000);
        // The range request of the first pass is refused as out of bounds.
        using var downloader = new Downloader(new FakeServer(data) { RangeNotSatisfiableOn = 2 }) { Connections = 1 };
        var path = Path.Combine(_dir, "changed.msix");
        await downloader.DownloadAsync(new DownloadRequest(new Uri("https://cdn.test/c"), path) { Sha256 = Sha256(data) }, null, CancellationToken.None);
        Assert.Equal(data, await File.ReadAllBytesAsync(path));
    }

    [Fact]
    public async Task Not_enough_disk_space_is_explained_up_front()
    {
        var data = Payload(500_000);
        var server = new FakeServer(data);
        using var downloader = new Downloader(server) { FreeSpace = _ => 1000 };
        var path = Path.Combine(_dir, "full.msix");
        var ex = await Assert.ThrowsAsync<NotEnoughSpaceException>(() =>
            downloader.DownloadAsync(new DownloadRequest(new Uri("https://cdn.test/f"), path) { Sha256 = Sha256(data) }, null, CancellationToken.None));
        Assert.Contains("isn't enough free space", ex.Message);
        Assert.False(File.Exists(path + ".part"));
        Assert.Equal(1, server.Requests);
    }

    [Fact]
    public async Task Dropped_connections_are_retried()
    {
        var data = Payload(9 * 1024 * 1024);
        var server = new FakeServer(data) { DropAfterBytes = 300_000, DropsLeft = 3 };
        using var downloader = new Downloader(server) { Connections = 2 };
        var path = Path.Combine(_dir, "flaky.msix");
        await downloader.DownloadAsync(new DownloadRequest(new Uri("https://cdn.test/f"), path) { Sha256 = Sha256(data) }, null, CancellationToken.None);
        Assert.Equal(data, await File.ReadAllBytesAsync(path));
        Assert.Equal(0, server.DropsLeft);
    }

    [Fact]
    public async Task A_server_that_wont_send_the_file_is_said_in_plain_words_with_the_status_kept_for_the_log()
    {
        var data = Payload(300_000);
        using var downloader = new Downloader(new FakeServer(data) { ExpiredHost = "old.test" });
        var path = Path.Combine(_dir, "refused.msix");

        var ex = await Assert.ThrowsAsync<DownloadFailedException>(() =>
            downloader.DownloadAsync(new DownloadRequest(new Uri("https://old.test/a"), path) { Sha256 = Sha256(data) }, null, CancellationToken.None));
        Assert.Equal("The download server didn't send the file. Try again in a moment.", ex.Message);
        // The status is still there for the log and for the Downloads list's own words.
        Assert.Equal(HttpStatusCode.Forbidden, Assert.IsType<HttpRequestException>(ex.InnerException).StatusCode);
        Assert.Contains("answered HTTP 403", DanStore.Core.Log.Causes(ex));
    }

    [Fact]
    public async Task Expired_link_is_refreshed()
    {
        var data = Payload(300_000);
        var server = new FakeServer(data) { ExpiredHost = "old.test" };
        using var downloader = new Downloader(server);
        var path = Path.Combine(_dir, "expired.msix");
        var refreshed = 0;
        await downloader.DownloadAsync(new DownloadRequest(new Uri("https://old.test/a"), path)
        {
            Sha256 = Sha256(data),
            RefreshUrl = _ =>
            {
                refreshed++;
                return Task.FromResult(new Uri("https://new.test/a"));
            },
        }, null, CancellationToken.None);
        Assert.Equal(1, refreshed);
        Assert.Equal(data, await File.ReadAllBytesAsync(path));
    }

    [Fact]
    public async Task A_link_that_expires_again_is_refreshed_again()
    {
        var data = Payload(300_000);
        var server = new FakeServer(data) { ExpiredHosts = ["old.test", "new1.test"] };
        using var downloader = new Downloader(server);
        var path = Path.Combine(_dir, "expired-twice.msix");
        var refreshed = 0;
        await downloader.DownloadAsync(new DownloadRequest(new Uri("https://old.test/a"), path)
        {
            Sha256 = Sha256(data),
            RefreshUrl = _ => Task.FromResult(new Uri($"https://new{++refreshed}.test/a")),
        }, null, CancellationToken.None);
        Assert.Equal(2, refreshed);
        Assert.Equal(data, await File.ReadAllBytesAsync(path));
    }

    [Fact]
    public async Task Verified_file_is_reused_without_downloading()
    {
        var data = Payload(50_000);
        var path = Path.Combine(_dir, "cached.msix");
        await File.WriteAllBytesAsync(path, data);
        var server = new FakeServer(data);
        using var downloader = new Downloader(server);
        DownloadProgress? last = null;
        await downloader.DownloadAsync(new DownloadRequest(new Uri("https://cdn.test/c"), path) { Sha256 = Sha256(data) }, new Progress(p => last = p), CancellationToken.None);
        Assert.Equal(0, server.Requests);
        Assert.Equal(1.0, last?.Fraction);
    }

    [Fact]
    public async Task Paused_download_resumes_where_it_stopped()
    {
        var data = Payload(16 * 1024 * 1024);
        var server = new FakeServer(data) { DelayPerChunk = TimeSpan.FromMilliseconds(40) };
        using var downloader = new Downloader(server) { Connections = 4 };
        var path = Path.Combine(_dir, "resume.msix");
        var request = new DownloadRequest(new Uri("https://cdn.test/r"), path) { Sha256 = Sha256(data), ExpectedSize = data.Length };

        // Pause once part of the file has arrived, not after a fixed time: a
        // busy CI machine may not have served a byte within a second.
        using var cts = new CancellationTokenSource();
        var first = downloader.DownloadAsync(request, null, cts.Token);
        var waited = Stopwatch.StartNew();
        while (server.BytesServed < 1024 * 1024 && !first.IsCompleted && waited.Elapsed < TimeSpan.FromSeconds(30)) await Task.Delay(20);
        await cts.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        Assert.True(File.Exists(path + ".dstate"));
        var servedBefore = server.BytesServed;
        Assert.True(servedBefore > 0 && servedBefore < data.Length, $"served {servedBefore}");

        server.DelayPerChunk = TimeSpan.Zero;
        await downloader.DownloadAsync(request, null, CancellationToken.None);
        Assert.Equal(data, await File.ReadAllBytesAsync(path));
        // The second run only fetched what was missing (plus at most a few in-flight chunks).
        Assert.True(server.BytesServed - servedBefore < data.Length - servedBefore + 4 * 256 * 1024,
            $"refetched {server.BytesServed - servedBefore} of {data.Length - servedBefore} missing");
    }

    [Fact]
    public async Task Slice_downloads_only_its_bytes_in_parallel()
    {
        var data = Payload(20 * 1024 * 1024);
        const int offset = 3 * 1024 * 1024 + 5;
        const int size = 9 * 1024 * 1024 + 3;
        var server = new FakeServer(data);
        using var downloader = new Downloader(server) { Connections = 4 };
        var path = Path.Combine(_dir, "part.msix");
        await downloader.DownloadAsync(new DownloadRequest(new Uri("https://cdn.test/bundle"), path) { Offset = offset, ExpectedSize = size }, null, CancellationToken.None);

        Assert.Equal(data.AsSpan(offset, size).ToArray(), await File.ReadAllBytesAsync(path));
        Assert.True(server.RangeRequests >= 2, $"only {server.RangeRequests} range requests");
        // No probe of the whole file, and nothing outside the slice was asked for.
        Assert.All(server.RangesAsked, r => Assert.True(r.From >= offset && r.To <= offset + size - 1, $"asked {r.From}-{r.To}"));
        Assert.True(server.BytesServed <= size, $"served {server.BytesServed} for {size}");
        Assert.False(File.Exists(path + ".part"));
        Assert.False(File.Exists(path + ".dstate"));
    }

    [Fact]
    public async Task Paused_slice_resumes_where_it_stopped()
    {
        var data = Payload(24 * 1024 * 1024);
        const int offset = 5 * 1024 * 1024;
        const int size = 16 * 1024 * 1024;
        var server = new FakeServer(data) { DelayPerChunk = TimeSpan.FromMilliseconds(40) };
        using var downloader = new Downloader(server) { Connections = 4 };
        var path = Path.Combine(_dir, "part-resume.msix");
        var request = new DownloadRequest(new Uri("https://cdn.test/bundle"), path) { Offset = offset, ExpectedSize = size };

        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(1000));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => downloader.DownloadAsync(request, null, cts.Token));
        Assert.True(File.Exists(path + ".dstate"));
        var servedBefore = server.BytesServed;

        server.DelayPerChunk = TimeSpan.Zero;
        await downloader.DownloadAsync(request, null, CancellationToken.None);
        Assert.Equal(data.AsSpan(offset, size).ToArray(), await File.ReadAllBytesAsync(path));
        Assert.True(server.BytesServed - servedBefore < size - servedBefore + 4 * 256 * 1024,
            $"refetched {server.BytesServed - servedBefore} of {size - servedBefore} missing");
    }

    [Fact]
    public async Task A_slice_range_taken_over_while_its_reply_is_on_the_way_is_still_accepted()
    {
        // Two connections: the second finishes its half first and takes over the back of the
        // first half while the first half's reply is still on its way. That reply covers the
        // bytes asked for, not the shorter range left, and is right.
        var data = Payload(12 * 1024 * 1024);
        const int offset = 1024 * 1024 + 7;
        const int size = 8 * 1024 * 1024;
        var takenOver = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var server = new FakeServer(data)
        {
            BeforeRangeReply = async (from, _) =>
            {
                if (from > offset && from < offset + size / 2) takenOver.TrySetResult();
                else if (from == offset) await Task.WhenAny(takenOver.Task, Task.Delay(TimeSpan.FromSeconds(15)));
            },
        };
        using var downloader = new Downloader(server) { Connections = 2 };
        var path = Path.Combine(_dir, "part-taken-over.msix");
        await downloader.DownloadAsync(new DownloadRequest(new Uri("https://cdn.test/bundle"), path) { Offset = offset, ExpectedSize = size }, null, CancellationToken.None);

        Assert.True(takenOver.Task.IsCompleted, "the second connection never took over part of the first range");
        Assert.Equal(data.AsSpan(offset, size).ToArray(), await File.ReadAllBytesAsync(path));
        Assert.True(server.BytesServed <= size + size / 2, $"served {server.BytesServed} for {size}");
    }

    [Fact]
    public async Task A_slice_never_resumes_another_offset()
    {
        var data = Payload(12 * 1024 * 1024);
        var server = new FakeServer(data) { DelayPerChunk = TimeSpan.FromMilliseconds(40) };
        using var downloader = new Downloader(server) { Connections = 2 };
        var path = Path.Combine(_dir, "part-moved.msix");
        using (var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(600)))
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => downloader.DownloadAsync(
                new DownloadRequest(new Uri("https://cdn.test/bundle"), path) { Offset = 0, ExpectedSize = 6 * 1024 * 1024 }, null, cts.Token));
        }
        server.DelayPerChunk = TimeSpan.Zero;
        const int offset = 6 * 1024 * 1024;
        await downloader.DownloadAsync(new DownloadRequest(new Uri("https://cdn.test/bundle"), path) { Offset = offset, ExpectedSize = 6 * 1024 * 1024 }, null, CancellationToken.None);
        Assert.Equal(data.AsSpan(offset, 6 * 1024 * 1024).ToArray(), await File.ReadAllBytesAsync(path));
    }

    [Fact]
    public async Task A_slice_fails_when_the_server_ignores_ranges()
    {
        var data = Payload(3 * 1024 * 1024);
        using var downloader = new Downloader(new FakeServer(data) { SupportsRanges = false });
        var path = Path.Combine(_dir, "part-norange.msix");
        await Assert.ThrowsAsync<DownloadFailedException>(() => downloader.DownloadAsync(
            new DownloadRequest(new Uri("https://cdn.test/bundle"), path) { Offset = 1000, ExpectedSize = 500_000 }, null, CancellationToken.None));
        Assert.False(File.Exists(path));
    }

    [Fact]
    public async Task A_slice_fails_when_the_server_sends_other_bytes()
    {
        var data = Payload(3 * 1024 * 1024);
        using var downloader = new Downloader(new FakeServer(data) { MisplaceRanges = 7 });
        var path = Path.Combine(_dir, "part-misplaced.msix");
        await Assert.ThrowsAsync<DownloadFailedException>(() => downloader.DownloadAsync(
            new DownloadRequest(new Uri("https://cdn.test/bundle"), path) { Offset = 1000, ExpectedSize = 500_000 }, null, CancellationToken.None));
        Assert.False(File.Exists(path));
    }

    [Fact]
    public async Task Server_without_ranges_still_works()
    {
        var data = Payload(700_000);
        var server = new FakeServer(data) { SupportsRanges = false };
        using var downloader = new Downloader(server);
        var path = Path.Combine(_dir, "plain.exe");
        await downloader.DownloadAsync(new DownloadRequest(new Uri("https://cdn.test/p"), path) { Sha256 = Sha256(data) }, null, CancellationToken.None);
        Assert.Equal(data, await File.ReadAllBytesAsync(path));
    }

    [Fact]
    public async Task Speed_limit_is_respected()
    {
        var data = Payload(600_000);
        using var downloader = new Downloader(new FakeServer(data)) { SpeedLimit = 400_000 };
        var path = Path.Combine(_dir, "slow.bin");
        var watch = System.Diagnostics.Stopwatch.StartNew();
        await downloader.DownloadAsync(new DownloadRequest(new Uri("https://cdn.test/s"), path), null, CancellationToken.None);
        Assert.True(watch.Elapsed > TimeSpan.FromSeconds(0.4), $"took {watch.Elapsed}");
    }

    private sealed class Progress(Action<DownloadProgress> report) : IProgress<DownloadProgress>
    {
        public void Report(DownloadProgress value) => report(value);
    }

    /// <summary>An in-memory CDN: byte ranges, dropped connections, expiring links.</summary>
    private sealed class FakeServer(byte[] data) : HttpMessageHandler
    {
        private int _requests, _rangeRequests, _drops = -1;
        private long _served;
        public bool SupportsRanges { get; init; } = true;
        public int DropAfterBytes { get; init; }
        public int DropsLeft { get => _drops < 0 ? 0 : _drops; init => _drops = value; }
        public string? ExpiredHost { get; init; }
        public string[] ExpiredHosts { get; init; } = [];
        public TimeSpan DelayPerChunk { get; set; }
        /// <summary>Requests numbered from FailFrom (1-based) for FailCount requests find no network.</summary>
        public int FailFrom { get; init; } = 1;
        public int FailCount { get; init; }
        public int TimeoutRequests { get; init; }
        public int BusyRequests { get; init; }
        public int CorruptRequests { get; init; }
        public int RangeNotSatisfiableOn { get; init; }
        /// <summary>Serves (and reports) every range this many bytes later than asked.</summary>
        public int MisplaceRanges { get; init; }
        public System.Collections.Concurrent.ConcurrentQueue<(long From, long To)> RangesAsked { get; } = new();
        /// <summary>Awaited, with the range asked for, before a range request is answered.</summary>
        public Func<long, long, Task>? BeforeRangeReply { get; init; }
        /// <summary>While true, every request finds no network.</summary>
        public Func<bool>? Offline { get; init; }
        public int Requests => _requests;
        public int RangeRequests => _rangeRequests;
        public long BytesServed => Interlocked.Read(ref _served);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (BeforeRangeReply is { } hold && request.Headers.Range?.Ranges.FirstOrDefault() is { From: { } askedFrom } asked)
                await hold(askedFrom, asked.To ?? -1).ConfigureAwait(false);
            return Answer(request);
        }

        private HttpResponseMessage Answer(HttpRequestMessage request)
        {
            var n = Interlocked.Increment(ref _requests);
            if (Offline?.Invoke() == true) throw new HttpRequestException("No such host is known. (cdn.test:443)");
            if (n >= FailFrom && n < FailFrom + (long)FailCount) throw new HttpRequestException("No such host is known. (cdn.test:443)");
            if (n <= TimeoutRequests) throw new TaskCanceledException("The request was canceled due to the configured timeout.");
            if (n <= BusyRequests) return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
            if (n == RangeNotSatisfiableOn) return new HttpResponseMessage(HttpStatusCode.RequestedRangeNotSatisfiable);
            if (request.RequestUri!.Host == ExpiredHost || ExpiredHosts.Contains(request.RequestUri.Host)) return new HttpResponseMessage(HttpStatusCode.Forbidden);
            var corrupt = n <= CorruptRequests;
            long from = 0, to = data.Length - 1;
            var partial = false;
            if (SupportsRanges && request.Headers.Range?.Ranges.FirstOrDefault() is { } range)
            {
                from = range.From ?? 0;
                to = Math.Min(range.To ?? data.Length - 1, data.Length - 1);
                RangesAsked.Enqueue((from, to));
                from = Math.Min(from + MisplaceRanges, data.Length - 1);
                to = Math.Min(to + MisplaceRanges, data.Length - 1);
                partial = true;
                Interlocked.Increment(ref _rangeRequests);
            }
            var drop = false;
            if (DropAfterBytes > 0 && to - from + 1 > DropAfterBytes && Interlocked.Decrement(ref _drops) >= 0) drop = true;
            var stream = new SlowStream(this, data, from, to, drop ? DropAfterBytes : -1, corrupt);
            var response = new HttpResponseMessage(partial ? HttpStatusCode.PartialContent : HttpStatusCode.OK) { Content = new StreamContent(stream) };
            response.Content.Headers.ContentLength = to - from + 1;
            if (partial) response.Content.Headers.ContentRange = new ContentRangeHeaderValue(from, to, data.Length);
            return response;
        }

        private sealed class SlowStream(FakeServer server, byte[] data, long from, long to, int dropAfter, bool corrupt) : Stream
        {
            private long _position = from;
            private long _sent;
            public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
            {
                if (server.DelayPerChunk > TimeSpan.Zero) await Task.Delay(server.DelayPerChunk, ct);
                if (dropAfter >= 0 && _sent >= dropAfter) throw new IOException("connection reset");
                var count = (int)Math.Min(Math.Min(buffer.Length, 64 * 1024), to - _position + 1);
                if (count <= 0) return 0;
                data.AsMemory((int)_position, count).CopyTo(buffer);
                if (corrupt) buffer.Span[0] ^= 0xFF;
                _position += count;
                _sent += count;
                Interlocked.Add(ref server._served, count);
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
    }
}
