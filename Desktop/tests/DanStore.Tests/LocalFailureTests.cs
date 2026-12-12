using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using DanStore.Core.Downloads;
using DanStore.Core.Settings;

namespace DanStore.Tests;

/// <summary>
/// Failures on this PC (a file another program holds, a folder DanStore may
/// not write to, a drive taken out, a full drive) and a Wi-Fi sign-in page
/// are said as what they are, never as a network problem or in .NET's words.
/// </summary>
public sealed class LocalFailureTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "danstore-tests", Guid.NewGuid().ToString("N"));

    public LocalFailureTests() => Directory.CreateDirectory(_dir);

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

    private static IOException Win32Error(uint hresult) => new("Windows' own words") { HResult = unchecked((int)hresult) };

    // ---- What each problem is called ----

    [Theory]
    [InlineData(0x80070020u)]
    [InlineData(0x80070021u)]
    public void A_file_another_program_has_open_is_called_that(uint hresult)
    {
        var ex = new DownloadFailedException("wrapped", Win32Error(hresult));
        Assert.Equal(LocalFileKind.Locked, LocalFileProblem.Classify(ex));
        Assert.Equal("Another program is using the downloaded file. It's often antivirus checking it. Wait a moment, then try again.", LocalFileProblem.Describe(ex, @"D:\Apps"));
    }

    [Fact]
    public void A_folder_danstore_may_not_write_to_names_the_folder_and_the_setting()
    {
        const string expected = @"Can't save to the download folder. DanStore isn't allowed to save to D:\Apps. Choose another download folder in Settings, then try again.";
        Assert.Equal(expected, LocalFileProblem.Describe(new UnauthorizedAccessException("Access to the path is denied."), @"D:\Apps"));
        Assert.Equal(expected, LocalFileProblem.Describe(Win32Error(0x80070005), @"D:\Apps"));
        Assert.Contains("\"Download the app's files\" on the app's page", LocalFileProblem.Describe(new UnauthorizedAccessException(), @"D:\Apps", FolderChoice.AppPage));
    }

    [Fact]
    public void A_folder_or_drive_that_is_gone_says_to_reconnect_it_or_choose_another()
    {
        const string expected = @"The download folder is missing. DanStore can't find E:\DanStore. If it was on a drive that was removed, reconnect it or choose another folder in Settings.";
        Exception[] gone =
        [
            new DirectoryNotFoundException("Could not find a part of the path."),
            new DriveNotFoundException("Could not find the drive."),
            Win32Error(0x80070003), Win32Error(0x8007000F), Win32Error(0x80070015),
        ];
        foreach (var ex in gone) Assert.Equal(expected, LocalFileProblem.Describe(ex, @"E:\DanStore"));
    }

    [Fact]
    public void Network_failures_are_not_problems_with_files_on_this_pc()
    {
        Exception[] network =
        [
            new HttpRequestException("No such host is known."),
            new IOException("connection reset"),
            new SignInPageException("a web page"),
            new InvalidOperationException("a bug"),
        ];
        foreach (var ex in network)
        {
            Assert.False(LocalFileProblem.IsLocal(ex), ex.GetType().Name);
            Assert.Null(LocalFileProblem.Describe(ex, @"D:\Apps"));
        }
    }

    [Fact]
    public void An_installer_windows_wont_start_is_said_without_windows_words()
    {
        Assert.Equal("Windows Security blocked this installer as unsafe. DanStore didn't run it.", LocalFileProblem.InstallerWontStart(@"C:\x\setup.exe", 225));
        Assert.Equal("Windows couldn't find setup.exe to start it.", LocalFileProblem.InstallerWontStart(@"C:\x\setup.exe", 2));
        Assert.Equal("Windows wouldn't start setup.exe (error 193). Try again.", LocalFileProblem.InstallerWontStart(@"C:\x\setup.exe", 193));
        Assert.Equal("Windows couldn't find setup.exe to start it.", LocalFileProblem.InstallerWontStart("/x/setup.exe", 2));
        Assert.Equal("Windows couldn't find setup.exe to start it.", LocalFileProblem.InstallerWontStart("setup.exe", 2));
    }

    [Fact]
    public void A_file_another_program_has_locked_is_known_by_this_systems_own_error()
    {
        // Outside Windows, the same "being used by another process" comes back as EWOULDBLOCK.
        var elsewhere = new IOException("The process cannot access the file because it is being used by another process.", OperatingSystem.IsMacOS() ? 35 : 11);
        Assert.Equal(OperatingSystem.IsWindows() ? LocalFileKind.None : LocalFileKind.Locked, LocalFileProblem.Classify(elsewhere));
        Assert.Equal(LocalFileKind.Locked, LocalFileProblem.Classify(new IOException("held", unchecked((int)0x80070020))));
    }

    // ---- A file another program holds ----

    [Fact]
    public async Task A_file_another_program_holds_for_a_moment_is_waited_for()
    {
        var data = Payload(300_000);
        using var downloader = new Downloader(new PortalServer(data) { SignedIn = true }) { LockedFileRetry = TimeSpan.FromSeconds(1) };
        var path = Path.Combine(_dir, "held.msix");
        // Antivirus checking the half-downloaded file: it can't be cleared away until it lets go.
        var held = new FileStream(path + ".part", FileMode.Create, FileAccess.ReadWrite, FileShare.None);
        var download = downloader.DownloadAsync(new DownloadRequest(new Uri("https://cdn.test/f"), path) { Sha256 = Sha256(data) }, null, CancellationToken.None);
        await Task.Delay(300);
        Assert.False(download.IsCompleted);
        await held.DisposeAsync();

        await download.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal(data, await File.ReadAllBytesAsync(path));
    }

    [Fact]
    public async Task A_file_another_program_keeps_open_is_said_and_nothing_is_downloaded()
    {
        var data = Payload(300_000);
        var server = new PortalServer(data) { SignedIn = true };
        using var downloader = new Downloader(server) { LockedFileRetry = TimeSpan.FromMilliseconds(20) };
        var path = Path.Combine(_dir, "kept.msix");
        await using var held = new FileStream(path + ".part", FileMode.Create, FileAccess.ReadWrite, FileShare.None);

        var ex = await Assert.ThrowsAsync<DownloadFailedException>(() =>
            downloader.DownloadAsync(new DownloadRequest(new Uri("https://cdn.test/f"), path) { Sha256 = Sha256(data), ExpectedSize = data.Length }, null, CancellationToken.None));

        Assert.Equal(LocalFileProblem.Locked, ex.Message);
        Assert.Equal(0, server.Requests);
    }

    [Fact]
    public async Task A_place_danstore_may_not_write_to_is_named_not_blamed_on_the_connection()
    {
        var data = Payload(300_000);
        var server = new PortalServer(data) { SignedIn = true };
        using var downloader = new Downloader(server);
        var path = Path.Combine(_dir, "denied.msix");
        // Windows refuses to open it for writing (here: a folder is where the file goes).
        Directory.CreateDirectory(path + ".part");

        var ex = await Assert.ThrowsAsync<DownloadFailedException>(() =>
            downloader.DownloadAsync(new DownloadRequest(new Uri("https://cdn.test/f"), path) { Sha256 = Sha256(data), ExpectedSize = data.Length }, null, CancellationToken.None));

        Assert.Equal($"Can't save to the download folder. DanStore isn't allowed to save to {_dir}. Choose another download folder in Settings, then try again.", ex.Message);
        Assert.DoesNotContain("connection", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task The_same_file_downloading_in_another_danstore_is_left_alone()
    {
        var data = Payload(300_000);
        var server = new PortalServer(data) { SignedIn = true };
        using var downloader = new Downloader(server);
        var path = Path.Combine(_dir, "twice.msix");
        // The other DanStore holds the download while it runs.
        await using (new FileStream(path + ".lock", FileMode.Create, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose))
        {
            await Assert.ThrowsAsync<AlreadyDownloadingException>(() =>
                downloader.DownloadAsync(new DownloadRequest(new Uri("https://cdn.test/f"), path) { Sha256 = Sha256(data) }, null, CancellationToken.None));
            Assert.Equal(0, server.Requests);
            Assert.False(File.Exists(path + ".part"));
        }
        Assert.Equal("Contoso App is downloading in another DanStore window. Try again when it finishes.", AlreadyDownloadingException.For("Contoso App"));

        // Once it's done, this one goes ahead, and nothing is left beside the file.
        await downloader.DownloadAsync(new DownloadRequest(new Uri("https://cdn.test/f"), path) { Sha256 = Sha256(data) }, null, CancellationToken.None);
        Assert.Equal(data, await File.ReadAllBytesAsync(path));
        Assert.False(File.Exists(path + ".lock"));
    }

    // ---- A Wi-Fi sign-in page ----

    [Theory]
    [InlineData("<!DOCTYPE html><html><body>Sign in</body></html>", true)]
    [InlineData("<!doctype HTML>", true)]
    [InlineData("\r\n  <HTML lang=\"en\">", true)]
    [InlineData("\uFEFF<html>", true)]
    [InlineData("PK\u0003\u0004", false)]
    [InlineData("MZ\u0090\0", false)]
    [InlineData("<?xml version=\"1.0\"?>", false)]
    public void A_web_page_is_told_from_a_file_by_its_first_bytes(string start, bool page)
    {
        Assert.Equal(page, Downloader.StartsLikeWebPage(Encoding.UTF8.GetBytes(start)));
    }

    [Theory]
    [InlineData("type")]
    [InlineData("bytes")]
    [InlineData("size")]
    [InlineData("511")]
    public async Task A_sign_in_page_that_never_goes_away_is_said_and_never_written(string how)
    {
        var data = Payload(300_000);
        var server = new PortalServer(data) { Portal = how };
        using var downloader = new Downloader(server) { Patience = TimeSpan.FromMilliseconds(300), MaxRetryDelay = TimeSpan.FromMilliseconds(50) };
        var path = Path.Combine(_dir, $"portal-{how}.msix");

        var ex = await Assert.ThrowsAsync<DownloadFailedException>(() =>
            downloader.DownloadAsync(new DownloadRequest(new Uri("http://cdn.test/f"), path) { Sha256 = Sha256(data), ExpectedSize = data.Length }, null, CancellationToken.None));

        Assert.Equal("This Wi-Fi wants you to sign in. It sent a sign-in page instead of the app. Open your browser, sign in, then try again.", ex.Message);
        Assert.DoesNotContain("damaged", ex.Message);
        Assert.True(server.Requests > 1, "it kept trying while it waited");
        Assert.False(File.Exists(path));
        // Not one byte of the page went into the file.
        if (File.Exists(path + ".part")) Assert.True((await File.ReadAllBytesAsync(path + ".part")).All(b => b == 0));
    }

    [Fact]
    public async Task A_sign_in_page_found_while_asking_the_size_is_said_too()
    {
        var data = Payload(300_000);
        var server = new PortalServer(data) { Portal = "bytes" };
        using var downloader = new Downloader(server) { Patience = TimeSpan.FromMilliseconds(300), MaxRetryDelay = TimeSpan.FromMilliseconds(50) };
        var path = Path.Combine(_dir, "probe.msix");

        // No size given: the server is asked first, and that answer is the page.
        var signIn = false;
        var ex = await Assert.ThrowsAsync<DownloadFailedException>(() =>
            downloader.DownloadAsync(new DownloadRequest(new Uri("http://cdn.test/f"), path) { Sha256 = Sha256(data) },
                new SyncProgress(p => signIn |= p.SignInNeeded), CancellationToken.None));

        Assert.Equal(Downloader.SignInPage, ex.Message);
        Assert.True(signIn, "while it waited, it said it was waiting for a sign-in");
        Assert.False(File.Exists(path + ".part"));
    }

    [Fact]
    public async Task A_download_waiting_on_a_sign_in_page_carries_on_by_itself_once_signed_in()
    {
        var data = Payload(5 * 1024 * 1024);
        var server = new PortalServer(data) { Portal = "type" };
        using var downloader = new Downloader(server) { MaxRetryDelay = TimeSpan.FromMilliseconds(50) };
        var path = Path.Combine(_dir, "after.msix");
        var waiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var download = downloader.DownloadAsync(new DownloadRequest(new Uri("http://cdn.test/f"), path) { Sha256 = Sha256(data), ExpectedSize = data.Length },
            new SyncProgress(p =>
            {
                if (p.SignInNeeded) waiting.TrySetResult();
            }), CancellationToken.None);
        await waiting.Task.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.False(download.IsCompleted);

        server.SignedIn = true;
        await download.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal(data, await File.ReadAllBytesAsync(path));
    }

    // ---- Room on the drive ----

    [Fact]
    public async Task A_full_drive_counts_the_other_downloads_and_says_how_much_to_free()
    {
        var first = Payload(400_000);
        var second = Payload(300_000);
        var hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var server = new PortalServer(first) { SignedIn = true, Hold = hold.Task };
        // A drive with room for the first file and the margin DanStore keeps, and 1 KB short for the second.
        const long margin = 64L * 1024 * 1024;
        var capacity = margin + first.Length + second.Length - 1024;
        using var downloader = new Downloader(server)
        {
            // A file set to its full size takes that space at once.
            FreeSpace = _ => capacity - Directory.EnumerateFiles(_dir, "*.part").Sum(f => new FileInfo(f).Length),
        };
        var running = downloader.DownloadAsync(new DownloadRequest(new Uri("https://cdn.test/a"), Path.Combine(_dir, "a.msix"))
        {
            Sha256 = Sha256(first), ExpectedSize = first.Length, Group = "spotify",
        }, null, CancellationToken.None);
        await WaitUntil(() => server.Requests > 0);

        var ex = await Assert.ThrowsAsync<NotEnoughSpaceException>(() =>
            downloader.DownloadAsync(new DownloadRequest(new Uri("https://cdn.test/b"), Path.Combine(_dir, "b.msix"))
            {
                Sha256 = Sha256(second), ExpectedSize = second.Length, Group = "vlc",
            }, null, CancellationToken.None));

        Assert.True(ex.OtherDownloads);
        Assert.Equal(1024, ex.Shortfall);
        var drive = LocalFileProblem.DriveOf(_dir);
        if (OperatingSystem.IsWindows()) Assert.Matches("^drive [A-Z]:$", drive);
        Assert.Equal($"There isn't enough free space on {drive}. Free up {DanStore.Core.Store.PackageNames.FormatSize(1024)} for VLC and the other downloads, then try again.", ex.For("VLC"));

        hold.SetResult();
        await running.WaitAsync(TimeSpan.FromSeconds(30));
    }

    [Fact]
    public async Task An_apps_own_files_are_not_the_other_downloads()
    {
        var data = Payload(300_000);
        using var downloader = new Downloader(new PortalServer(data) { SignedIn = true }) { FreeSpace = _ => 1000 };
        var ex = await Assert.ThrowsAsync<NotEnoughSpaceException>(() =>
            downloader.DownloadAsync(new DownloadRequest(new Uri("https://cdn.test/f"), Path.Combine(_dir, "alone.msix"))
            {
                Sha256 = Sha256(data), ExpectedSize = data.Length, Group = "vlc",
            }, null, CancellationToken.None));
        Assert.False(ex.OtherDownloads);
        Assert.StartsWith($"There isn't enough free space on {LocalFileProblem.DriveOf(_dir)}. Free up ", ex.For("VLC"));
        Assert.EndsWith(" for VLC, then try again.", ex.For("VLC"));
    }

    // ---- What's left behind ----

    private string Folder(string name, int daysOld, params string[] files)
    {
        var dir = Path.Combine(_dir, "Downloads", name);
        Directory.CreateDirectory(dir);
        var when = DateTime.UtcNow.AddDays(-daysOld);
        foreach (var file in files)
        {
            var path = Path.Combine(dir, file);
            File.WriteAllBytes(path, new byte[1000]);
            File.SetLastWriteTimeUtc(path, when);
        }
        Directory.SetLastWriteTimeUtc(dir, when);
        return dir;
    }

    [Fact]
    public void Old_download_folders_no_line_refers_to_are_removed()
    {
        var gone = Folder("9NOLDOLDOLD1", 10, "app.msix", "app.msix.part");
        var queued = Folder("9NQUEUEDAPP1", 10, "app.msix.part");
        var saved = Folder("9NSAVEDFILE1", 10, "app.msix");
        var recent = Folder("9NRECENTAPP1", 2, "app.msix");
        var notOurs = Folder("My photos", 30, "photo.jpg");
        var mixed = Folder("9NMIXEDFILE1", 30, "app.msix", "notes.docx");

        var result = DownloadLeftovers.Clean(Path.Combine(_dir, "Downloads"), ["9NQUEUEDAPP1"], [saved], keepInstallers: false, DateTime.UtcNow);

        Assert.Equal(new[] { "9NOLDOLDOLD1" }, result.Removed);
        Assert.Equal(2000, result.Freed);
        Assert.False(Directory.Exists(gone));
        Assert.True(Directory.Exists(queued));
        Assert.True(Directory.Exists(saved));
        Assert.True(Directory.Exists(recent));
        Assert.True(Directory.Exists(notOurs));
        // Something DanStore never downloads is in it: someone else's files, left alone.
        Assert.True(File.Exists(Path.Combine(mixed, "notes.docx")));
    }

    [Fact]
    public void Kept_installer_files_stay_and_only_half_downloaded_ones_go()
    {
        var dir = Folder("9NKEEPKEEPK1", 10, "app.msix", "dep.msix.part", "dep.msix.dstate");

        var result = DownloadLeftovers.Clean(Path.Combine(_dir, "Downloads"), [], [], keepInstallers: true, DateTime.UtcNow);

        Assert.Equal(2000, result.Freed);
        Assert.Equal(new[] { "app.msix" }, Directory.GetFiles(dir).Select(f => Path.GetFileName(f)));
    }

    [Fact]
    public void Old_setups_of_danstore_go_and_a_new_one_stays()
    {
        var folder = Path.Combine(_dir, "DanStoreUpdate");
        Directory.CreateDirectory(folder);
        var old = Path.Combine(folder, "DanStore-1.0.0-setup.exe");
        var fresh = Path.Combine(folder, "DanStore-1.1.0-setup.exe");
        File.WriteAllBytes(old, new byte[500]);
        File.WriteAllBytes(fresh, new byte[500]);
        File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddDays(-3));

        Assert.Equal(500, DownloadLeftovers.CleanOldFiles(folder, DateTime.UtcNow, TimeSpan.FromHours(1)));
        Assert.False(File.Exists(old));
        Assert.True(File.Exists(fresh));
    }

    // ---- DanStore's own update ----

    [Fact]
    public void An_update_that_did_not_happen_is_told_once()
    {
        var note = Path.Combine(_dir, "update-attempt.txt");
        var now = DateTime.UtcNow;
        UpdateAttempt.Record(note, new Version(1, 0, 0), new Version(1, 1, 0), now);

        Assert.Equal(new Version(1, 1, 0), UpdateAttempt.TakeFailed(note, new Version(1, 0, 0), now.AddMinutes(3)));
        Assert.Null(UpdateAttempt.TakeFailed(note, new Version(1, 0, 0), now.AddMinutes(4)));
    }

    [Fact]
    public void An_update_that_worked_or_is_long_past_says_nothing()
    {
        var note = Path.Combine(_dir, "update-attempt.txt");
        var now = DateTime.UtcNow;
        UpdateAttempt.Record(note, new Version(1, 0, 0), new Version(1, 1, 0), now);
        Assert.Null(UpdateAttempt.TakeFailed(note, new Version(1, 1, 0), now.AddMinutes(1)));
        Assert.False(File.Exists(note));

        UpdateAttempt.Record(note, new Version(1, 0, 0), new Version(1, 1, 0), now);
        Assert.Null(UpdateAttempt.TakeFailed(note, new Version(1, 0, 0), now.AddDays(2)));
        Assert.False(File.Exists(note));
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (!condition())
        {
            if (watch.Elapsed > TimeSpan.FromSeconds(30)) Assert.Fail("timed out waiting");
            await Task.Delay(5);
        }
    }

    private sealed class SyncProgress(Action<DownloadProgress> report) : IProgress<DownloadProgress>
    {
        public void Report(DownloadProgress value) => report(value);
    }

    /// <summary>
    /// A download server behind hotel Wi-Fi: until <see cref="SignedIn"/>,
    /// every request gets the sign-in page, given away by <see cref="Portal"/>:
    /// its type ("type"), only its first bytes ("bytes"), only its size
    /// ("size"), or HTTP 511 ("511"). Then the file, with ranges.
    /// </summary>
    private sealed class PortalServer(byte[] data) : HttpMessageHandler
    {
        private int _requests;
        public string Portal { get; init; } = "type";
        public volatile bool SignedIn;
        /// <summary>Awaited before the file is sent.</summary>
        public Task? Hold { get; init; }
        public int Requests => Volatile.Read(ref _requests);

        private static readonly byte[] Page = Encoding.UTF8.GetBytes("<!DOCTYPE html><html><head><title>Sign in to Hotel Wi-Fi</title></head><body>Sign in</body></html>");

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Interlocked.Increment(ref _requests);
            if (!SignedIn)
            {
                if (Portal == "511") return new HttpResponseMessage((HttpStatusCode)511) { Content = new ByteArrayContent(Page) };
                var portal = new HttpResponseMessage(HttpStatusCode.OK);
                switch (Portal)
                {
                    case "type":
                        portal.Content = new ByteArrayContent(Page);
                        portal.Content.Headers.ContentType = new MediaTypeHeaderValue("text/html");
                        break;
                    case "bytes":
                        // Said to be a file, and the file's size: only its first bytes give it away.
                        portal.Content = new ByteArrayContent(Padded(Page, data.Length));
                        portal.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
                        break;
                    default:
                        // Nothing gives it away but its size.
                        portal.Content = new ByteArrayContent(Padded("{\"portal\":true}"u8.ToArray(), data.Length + 17));
                        break;
                }
                return portal;
            }
            if (Hold is { } hold) await hold.WaitAsync(ct);
            long from = 0, to = data.Length - 1;
            var partial = false;
            if (request.Headers.Range?.Ranges.FirstOrDefault() is { } range)
            {
                from = range.From ?? 0;
                to = Math.Min(range.To ?? data.Length - 1, data.Length - 1);
                partial = true;
            }
            var response = new HttpResponseMessage(partial ? HttpStatusCode.PartialContent : HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(data, (int)from, (int)(to - from + 1)),
            };
            if (partial) response.Content.Headers.ContentRange = new ContentRangeHeaderValue(from, to, data.Length);
            return response;
        }

        private static byte[] Padded(byte[] start, int size)
        {
            var padded = new byte[size];
            start.CopyTo(padded, 0);
            return padded;
        }
    }
}
