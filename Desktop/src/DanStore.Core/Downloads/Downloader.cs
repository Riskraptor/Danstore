using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using DanStore.Core.Platform;
using DanStore.Core.Serialization;
using Microsoft.Win32.SafeHandles;

namespace DanStore.Core.Downloads;

public sealed record DownloadRequest(Uri Url, string Path)
{
    public long? ExpectedSize { get; init; }
    /// <summary>Lower-case hex SHA-256 the file must have.</summary>
    public string? Sha256 { get; init; }
    /// <summary>Base64 digest from Windows Update, with its algorithm ("SHA1"/"SHA256").</summary>
    public string? Digest { get; init; }
    public string? DigestAlgorithm { get; init; }
    /// <summary>Gets a fresh link when the signed one has expired.</summary>
    public Func<CancellationToken, Task<Uri>>? RefreshUrl { get; init; }
    /// <summary>
    /// Download only part of the remote file: the <see cref="ExpectedSize"/>
    /// bytes starting here (one package out of a bundle). The server must
    /// honour ranges; one that doesn't fails the download instead of sending
    /// the wrong bytes.
    /// </summary>
    public long? Offset { get; init; }

    /// <summary>
    /// Which download this file is part of (an app's files share one): when
    /// the drive is full, its own other files aren't "the other downloads".
    /// </summary>
    public string? Group { get; init; }

    internal bool IsSlice => Offset is not null;
}

public readonly record struct DownloadProgress(long Received, long Total, double BytesPerSecond)
{
    public double Fraction => Total > 0 ? Math.Clamp((double)Received / Total, 0, 1) : 0;

    /// <summary>Nothing is arriving because the network (or the server) is away; the download waits for it.</summary>
    public bool WaitingForNetwork { get; init; }

    /// <summary>Waiting because the PC has no internet: the download carries on when it's back, however long that takes.</summary>
    public bool Offline { get; init; }

    /// <summary>Waiting because the network answers with a web page (a Wi-Fi sign-in page) instead of the file: it carries on once the file comes through.</summary>
    public bool SignInNeeded { get; init; }
}

public class DownloadFailedException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// The drive hasn't room for a download, counting what the other downloads
/// on it will still write.
/// </summary>
public sealed class NotEnoughSpaceException(string drive, long shortfall, bool otherDownloads)
    : DownloadFailedException(Text(drive, "this download", shortfall, otherDownloads))
{
    /// <summary>"drive C:".</summary>
    public string Drive { get; } = drive;
    /// <summary>How much to free up.</summary>
    public long Shortfall { get; } = shortfall;
    /// <summary>Other downloads on the same drive count in what's needed.</summary>
    public bool OtherDownloads { get; } = otherDownloads;

    /// <summary>The message, naming the app: "There isn't enough free space on drive C:. Free up 1.2 GB for Spotify and the other downloads, then try again."</summary>
    public string For(string app) => Text(Drive, app, Shortfall, OtherDownloads);

    private static string Text(string drive, string what, long shortfall, bool others) =>
        $"There isn't enough free space on {drive}. Free up {Store.PackageNames.FormatSize(shortfall)} for {what}{(others ? " and the other downloads" : "")}, then try again.";
}

/// <summary>Another DanStore (the command line beside the window) is downloading the same file into the same folder.</summary>
public sealed class AlreadyDownloadingException() : DownloadFailedException("This file is already downloading in another DanStore window.")
{
    /// <summary>The message, naming the app.</summary>
    public static string For(string app) => $"{app} is downloading in another DanStore window. Try again when it finishes.";
}

/// <summary>
/// The network answered with a web page instead of the file: on hotel or
/// airport Wi-Fi before signing in, the sign-in page comes back for every
/// plain http link.
/// </summary>
public sealed class SignInPageException(string detail) : IOException(detail);

/// <summary>
/// Downloads big files fast and safely: several ranges in parallel, resume
/// after a dropped connection or an app restart, a fresh signed link when
/// one expires, a shared speed limit, and a checksum check before anything
/// is handed to Windows. A file that is already complete and verified is
/// reused, so reinstalling is instant.
/// <para>
/// When the size is known up front (Windows Update says it), the ranges are
/// asked for straight away, without first asking the server how big the
/// file is. A request that gets no first byte within <see cref="HedgeDelay"/>
/// gets a second one racing it, and whichever answers first is kept; one
/// that gets no answer at all within <see cref="HeaderTimeout"/> is dropped
/// and tried again. A connection that finishes its range takes over the back
/// half of the biggest range still left, so the end of a file never crawls
/// along on one slow connection.
/// </para>
/// <para>
/// When the network goes away the download waits for it, retrying with
/// growing pauses, for as long as <see cref="Patience"/> allows without a
/// single byte arriving. While the PC has no internet at all (see
/// <see cref="Internet"/>) it waits with no time limit and carries on where
/// it stopped once the internet is back. A file that arrives damaged is
/// fetched once more from scratch before the download is reported as failed.
/// </para>
/// </summary>
public sealed class Downloader : IDisposable
{
    private const long MinSegment = 4L * 1024 * 1024;
    /// <summary>The smallest piece a finished connection takes over from another.</summary>
    internal const long MinSteal = 1024 * 1024;
    private const int BufferSize = 128 * 1024;
    private const int MaxRefreshesInARow = 4;
    private static readonly TimeSpan StallTimeout = TimeSpan.FromSeconds(30);

    private readonly HttpClient _client;
    private readonly BandwidthLimiter _limiter = new();

    /// <summary>How long a download keeps retrying without receiving anything before it gives up. Any progress restarts the clock.</summary>
    public TimeSpan Patience { get; set; } = TimeSpan.FromMinutes(10);

    /// <summary>The longest pause between two retries.</summary>
    public TimeSpan MaxRetryDelay { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>Whether the PC is online. Time spent offline doesn't count against <see cref="Patience"/>.</summary>
    public InternetState Internet { get; init; } = new();

    /// <summary>How long a request may go without its first byte before it is dropped and tried again.</summary>
    internal TimeSpan HeaderTimeout { get; set; } = TimeSpan.FromSeconds(8);

    /// <summary>How long a request may go without its first byte before a second one races it.</summary>
    internal TimeSpan HedgeDelay { get; set; } = TimeSpan.FromSeconds(2.5);

    /// <summary>Free bytes on the drive that holds a path, or null when unknown. Replaceable for tests.</summary>
    internal Func<string, long?> FreeSpace { get; set; } = DiskSpace.FreeBytes;

    /// <summary>How long to wait before trying again a file another program has open (antivirus checking it).</summary>
    internal TimeSpan LockedFileRetry { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>How many times a step on a file another program has open is tried before giving up (about 10 s in all).</summary>
    internal const int LockedFileAttempts = 5;

    /// <summary>What the line says when the network sends a sign-in page and the download has stopped waiting for the file.</summary>
    public const string SignInPage = "This Wi-Fi wants you to sign in. It sent a sign-in page instead of the app. Open your browser, sign in, then try again.";

    /// <summary>A little room left on a drive so it isn't filled to the last byte.</summary>
    private const long Headroom = 64L * 1024 * 1024;

    public Downloader(HttpMessageHandler? handler = null)
    {
        _client = new HttpClient(handler ?? CreateHandler(), disposeHandler: true) { Timeout = Timeout.InfiniteTimeSpan };
        _client.DefaultRequestHeaders.UserAgent.ParseAdd($"DanStore/{AppInfo.Version}");
        _warmer = new Store.ConnectionWarmer(async (origin, ct) =>
        {
            using var request = new HttpRequestMessage(HttpMethod.Head, origin);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(Store.StoreHttp.ConnectTimeout);
            using var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
        });
    }

    private readonly Store.ConnectionWarmer _warmer;

    /// <summary>
    /// The shared handler, without its limit of 16 connections per server. That
    /// is as many as one download may use, and the Store's files all come from
    /// one server: a big download took them all, and the next one's requests
    /// waited in line until they timed out, for minutes. Downloads count their
    /// own connections instead (<see cref="TakeConnections"/>).
    /// </summary>
    private static SocketsHttpHandler CreateHandler()
    {
        var handler = Store.StoreHttp.CreateHandler();
        handler.MaxConnectionsPerServer = int.MaxValue;
        return handler;
    }

    /// <summary>How many connections all downloads together use, as far as <see cref="FewestConnections"/> allows.</summary>
    internal const int ConnectionsTogether = 32;

    /// <summary>What a download gets even when the others use everything, so that it moves.</summary>
    internal const int FewestConnections = 4;

    private int _connectionsInUse;

    /// <summary>A download's share of the connections, up to <paramref name="wanted"/>; given back with <see cref="ReturnConnections"/>.</summary>
    internal int TakeConnections(int wanted)
    {
        while (true)
        {
            var used = Volatile.Read(ref _connectionsInUse);
            var share = Math.Min(wanted, Math.Max(FewestConnections, ConnectionsTogether - used));
            if (Interlocked.CompareExchange(ref _connectionsInUse, used + share, used) == used) return share;
        }
    }

    internal void ReturnConnections(int count) => Interlocked.Add(ref _connectionsInUse, -count);

    /// <summary>
    /// Opens connections to the servers these links point at, once an app's
    /// files are known and before its download starts, so the first request
    /// doesn't also wait for a connect. Never throws.
    /// </summary>
    public Task PrewarmAsync(IEnumerable<Uri> links, CancellationToken ct) => _warmer.WarmAsync(links, ct);

    /// <summary>Parallel connections per file (1..16).</summary>
    public int Connections { get; set; } = 6;

    /// <summary>Total speed limit across every download, in bytes per second; 0 for none.</summary>
    public long SpeedLimit
    {
        get => _limiter.BytesPerSecond;
        set => _limiter.BytesPerSecond = Math.Max(0, value);
    }

    public async Task DownloadAsync(DownloadRequest request, IProgress<DownloadProgress>? progress, CancellationToken ct)
    {
        if (request.IsSlice && (request.Offset < 0 || request.ExpectedSize is not > 0))
            throw new ArgumentException("A partial download needs a starting point and a size.", nameof(request));
        var folder = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(request.Path))!;
        await OnDiskAsync(() => Directory.CreateDirectory(folder), request.Path, ct).ConfigureAwait(false);
        using var hold = await HoldAsync(request, ct).ConfigureAwait(false);
        var reused = await OnDiskAsync(async () =>
        {
            if (!File.Exists(request.Path)) return false;
            var length = new FileInfo(request.Path).Length;
            if ((request.ExpectedSize is null || request.ExpectedSize == length) && HasVerification(request) && await VerifyAsync(request, request.Path, ct).ConfigureAwait(false))
            {
                progress?.Report(new DownloadProgress(length, length, 0));
                return true;
            }
            File.Delete(request.Path);
            return false;
        }, request.Path, ct).ConfigureAwait(false);
        if (reused) return;

        // Windows Update gives each file's size, so the ranges can be asked for
        // without first asking the server how big the file is.
        var sizeKnown = request.ExpectedSize is > 0;
        var onePiece = false;
        for (var attempt = 1; ; attempt++)
        {
            var outcome = await DownloadOnceAsync(request, progress, sizeKnown, onePiece, ct).ConfigureAwait(false);
            if (outcome == Outcome.Done) return;
            DiscardPartial(request.Path);
            if (outcome == Outcome.NoRanges && !onePiece)
            {
                // The server sends the whole file whatever range is asked for: one connection, from the start.
                Log.Warn($"{System.IO.Path.GetFileName(request.Path)}: the server ignores byte ranges, downloading it in one piece");
                sizeKnown = false;
                onePiece = true;
                attempt--;
                continue;
            }
            // Damaged on the way, or the server's copy changed under a resumed
            // download: start over from nothing, once.
            if (attempt >= 2)
            {
                throw new DownloadFailedException(outcome == Outcome.Damaged
                    ? "The download came through damaged. Its checksum didn't match, twice. Check your connection, then try again."
                    : "The download server keeps sending a different file. Try again later.");
            }
            Log.Warn($"{System.IO.Path.GetFileName(request.Path)}: {(outcome == Outcome.Damaged ? "checksum mismatch" : "server copy changed")}, downloading it again");
        }
    }

    private enum Outcome { Done, Damaged, Restart, NoRanges }

    private sealed class RestartException : Exception;

    /// <summary>A part of the file was asked for and the whole file came back.</summary>
    private sealed class RangesIgnoredException : Exception;

    private async Task<Outcome> DownloadOnceAsync(DownloadRequest request, IProgress<DownloadProgress>? progress, bool sizeKnown, bool onePiece, CancellationToken ct)
    {
        var name = System.IO.Path.GetFileName(request.Path);
        var part = request.Path + ".part";
        var stateFile = request.Path + ".dstate";
        var url = request.Url;
        var started = Stopwatch.GetTimestamp();
        var retries = new RetryNotes(name);
        var state = LoadState(stateFile, part, request);
        if (state is not null)
            Log.Info($"{name}: resuming at {state.Received:N0} of {state.Total:N0} bytes");

        // A resumed file already has its full size on disk: it is on the drive's list, with nothing more to take.
        var claimed = 0L;
        if (state is null)
        {
            long total;
            bool ranges;
            // A slice's size is always known, and its server takes ranges (or the download fails): nothing to probe.
            if (sizeKnown || request.IsSlice)
            {
                total = request.ExpectedSize!.Value;
                ranges = true;
            }
            else
            {
                try
                {
                    (total, ranges, url) = await ProbeAsync(url, request, progress, retries, ct).ConfigureAwait(false);
                }
                finally
                {
                    // Its retries are said before the download goes on, or stops.
                    retries.Flush(now: true);
                }
                if (total <= 0 && request.ExpectedSize is > 0) total = request.ExpectedSize.Value;
            }
            state = new DownloadState
            {
                Total = total,
                Sha256 = request.Sha256,
                Digest = request.Digest,
                Offset = request.Offset,
                Segments = ranges && total > 0 && !onePiece ? Split(total, Math.Clamp(Connections, 1, 16)) : [new SegmentState { Start = 0, End = total > 0 ? total - 1 : -1 }],
            };
            await OnDiskAsync(() =>
            {
                if (!File.Exists(part)) return;
                // Windows won't delete a file another program has open. Elsewhere it
                // would, so a lock that program holds on it is asked about first.
                if (!OperatingSystem.IsWindows()) File.OpenHandle(part, FileMode.Open, FileAccess.ReadWrite, FileShare.None).Dispose();
                File.Delete(part);
            }, request.Path, ct).ConfigureAwait(false);
            claimed = total;
        }
        var claim = ClaimSpace(request, claimed);

        var watch = Stopwatch.StartNew();
        var speed = new SpeedMeter();
        var waiting = new StrongBox<int>(0);
        var signIn = new StrongBox<int>(0);
        using var reportCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var reporter = Task.Run(async () =>
        {
            var lastSave = 0L;
            while (!reportCts.IsCancellationRequested)
            {
                try { await Task.Delay(250, reportCts.Token).ConfigureAwait(false); }
                catch (OperationCanceledException) { break; }
                var received = state.Received;
                var rate = speed.Sample(received);
                var stalled = Volatile.Read(ref waiting.Value) > 0 && rate <= 0;
                var offline = stalled && !Internet.IsOnline;
                progress?.Report(new DownloadProgress(received, state.Total, rate)
                {
                    WaitingForNetwork = stalled,
                    Offline = offline,
                    SignInNeeded = stalled && !offline && Volatile.Read(ref signIn.Value) != 0,
                });
                if (watch.ElapsedMilliseconds - lastSave > 1500)
                {
                    lastSave = watch.ElapsedMilliseconds;
                    SaveState(stateFile, state);
                }
                retries.Flush();
            }
        }, CancellationToken.None);

        try
        {
            using (var handle = await OnDiskAsync(() => File.OpenHandle(part, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read, FileOptions.Asynchronous), request.Path, ct).ConfigureAwait(false))
            {
                // Setting the size takes the space on the drive: from here on the free space counts this file.
                if (state.Total > 0 && RandomAccess.GetLength(handle) != state.Total) RandomAccess.SetLength(handle, state.Total);
                Allocated(claim);
                var transfer = new Transfer(name, handle, new StrongBox<Uri>(url), new SemaphoreSlim(1, 1), request, waiting, signIn, state, started, sizeKnown, retries);
                using var workers = CancellationTokenSource.CreateLinkedTokenSource(ct);
                var connections = TakeConnections(WorkerCount(state, onePiece));
                try
                {
                    await Task.WhenAll(Enumerable.Range(0, connections).Select(_ => WorkerAsync(transfer, workers))).ConfigureAwait(false);
                }
                finally
                {
                    ReturnConnections(connections);
                }
                if (state.Total <= 0) state.Total = state.Segments.Sum(s => s.Done);
            }
        }
        catch (RestartException)
        {
            return Outcome.Restart;
        }
        catch (RangesIgnoredException)
        {
            return Outcome.NoRanges;
        }
        catch (Exception ex)
        {
            // Whatever stopped it, what arrived so far is kept for next time.
            SaveState(stateFile, state);
            if (ex is OperationCanceledException && ct.IsCancellationRequested) throw;
            if (ex is HttpRequestException or IOException or OperationCanceledException or UnauthorizedAccessException)
            {
                if (LocalFileProblem.IsLocal(ex)) Log.Warn($"{name}: {ex.GetType().Name} 0x{ex.HResult:X8}: {ex.Message}");
                throw new DownloadFailedException(Describe(ex, request.Path), ex);
            }
            throw;
        }
        finally
        {
            Release(claim);
            await reportCts.CancelAsync().ConfigureAwait(false);
            await reporter.ConfigureAwait(false);
            retries.Flush(now: true);
        }

        progress?.Report(new DownloadProgress(state.Total, state.Total, speed.Sample(state.Total)));
        if (!await OnDiskAsync(() => VerifyAsync(request, part, ct), request.Path, ct).ConfigureAwait(false)) return Outcome.Damaged;
        await OnDiskAsync(() => File.Move(part, request.Path, overwrite: true), request.Path, ct).ConfigureAwait(false);
        TryDelete(stateFile);
        return Outcome.Done;
    }

    // ---- Space on the drive ----

    /// <summary>
    /// A download running on a drive, and the space it still needs there.
    /// Until its file is set to its full size, that is the whole file; once it
    /// is, Windows counts the whole file as used, so the drive's free space
    /// already leaves room for the rest of it and nothing more is counted.
    /// </summary>
    private sealed class SpaceClaim(string drive, long bytes, string? group)
    {
        public string Drive { get; } = drive;
        public string? Group { get; } = group;
        /// <summary>Bytes still to be taken from the free space (0 once the file has its full size).</summary>
        public long Bytes { get; set; } = bytes;
    }

    private readonly List<SpaceClaim> _claims = [];

    /// <summary>
    /// Checks the drive has room for <paramref name="bytes"/> more, on top of
    /// what every other download starting on the same drive will still take
    /// (those that have set their file's size already count in the free
    /// space), and keeps that room for this one until its file is that size.
    /// The download stays on the list while it runs, so a download that can't
    /// fit knows whether other downloads are sharing the drive.
    /// </summary>
    private SpaceClaim ClaimSpace(DownloadRequest request, long bytes)
    {
        var drive = DriveKey(request.Path);
        lock (_claims)
        {
            if (bytes > 0 && FreeSpace(request.Path) is { } free)
            {
                var others = _claims.Where(c => c.Drive == drive).ToList();
                var needed = bytes + others.Sum(c => c.Bytes) + Headroom;
                if (free < needed)
                {
                    var otherDownloads = others.Any(c => c.Group is null || c.Group != request.Group);
                    Log.Warn($"{System.IO.Path.GetFileName(request.Path)}: {Store.PackageNames.FormatSize(needed)} needed on {drive} " +
                             $"({others.Count} other file(s) downloading there), {Store.PackageNames.FormatSize(free)} free");
                    throw new NotEnoughSpaceException(LocalFileProblem.DriveOf(request.Path), needed - free, otherDownloads);
                }
            }
            var claim = new SpaceClaim(drive, Math.Max(0, bytes), request.Group);
            _claims.Add(claim);
            return claim;
        }
    }

    /// <summary>The file has its full size on disk: the free space counts it from now on.</summary>
    private void Allocated(SpaceClaim claim)
    {
        lock (_claims) claim.Bytes = 0;
    }

    private void Release(SpaceClaim claim)
    {
        lock (_claims) _claims.Remove(claim);
    }

    private static string DriveKey(string path)
    {
        try
        {
            return (System.IO.Path.GetPathRoot(System.IO.Path.GetFullPath(path)) ?? "").TrimEnd('\\', '/').ToUpperInvariant();
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return "";
        }
    }

    // ---- Files on this PC ----

    /// <summary>
    /// A step on the files of a download: a file another program has open for
    /// a moment (antivirus checking a new file) is tried again for about ten
    /// seconds; anything else on this PC that stops it is said in plain words.
    /// </summary>
    private async Task<T> OnDiskAsync<T>(Func<Task<T>> step, string path, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await step().ConfigureAwait(false);
            }
            catch (Exception ex) when (LocalFileProblem.Classify(ex) is var kind && kind != LocalFileKind.None)
            {
                if (kind == LocalFileKind.Locked && attempt < LockedFileAttempts)
                {
                    Log.Info($"{System.IO.Path.GetFileName(path)}: another program has the file open ({ex.Message}); trying again in {LockedFileRetry.TotalSeconds:0.#} s");
                    await Task.Delay(LockedFileRetry, ct).ConfigureAwait(false);
                    continue;
                }
                Log.Warn($"{System.IO.Path.GetFileName(path)}: {ex.GetType().Name} 0x{ex.HResult:X8}: {ex.Message}");
                throw new DownloadFailedException(LocalFileProblem.Describe(ex, FolderOf(path))!, ex);
            }
        }
    }

    private Task<T> OnDiskAsync<T>(Func<T> step, string path, CancellationToken ct) => OnDiskAsync(() => Task.FromResult(step()), path, ct);

    private Task OnDiskAsync(Action step, string path, CancellationToken ct) => OnDiskAsync(() =>
    {
        step();
        return true;
    }, path, ct);

    private static string FolderOf(string path) => System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path)) ?? path;

    /// <summary>
    /// Holds a file next to the download's for as long as it runs, so a second
    /// DanStore (the command line beside the window) downloading the same file
    /// into the same folder is told so, instead of both writing into it.
    /// </summary>
    private async Task<IDisposable> HoldAsync(DownloadRequest request, CancellationToken ct)
    {
        var path = request.Path + ".lock";
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
            }
            catch (IOException ex) when (LocalFileProblem.Classify(ex) == LocalFileKind.Locked)
            {
                // Held for a whole download, not a moment: after a second look, another DanStore has it.
                if (attempt >= 3)
                {
                    Log.Warn($"{System.IO.Path.GetFileName(request.Path)}: another DanStore is downloading this file");
                    throw new AlreadyDownloadingException();
                }
                await Task.Delay(TimeSpan.FromMilliseconds(250), ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (LocalFileProblem.IsLocal(ex))
            {
                Log.Warn($"{System.IO.Path.GetFileName(request.Path)}: {ex.GetType().Name} 0x{ex.HResult:X8}: {ex.Message}");
                throw new DownloadFailedException(LocalFileProblem.Describe(ex, FolderOf(path))!, ex);
            }
        }
    }

    /// <summary>One download in progress: what every connection working on it shares.</summary>
    private sealed class Transfer(string name, SafeFileHandle handle, StrongBox<Uri> url, SemaphoreSlim urlLock, DownloadRequest request,
        StrongBox<int> waiting, StrongBox<int> signIn, DownloadState state, long started, bool sizeKnown, RetryNotes retries)
    {
        private int _firstBytes;
        private int _toldSignIn;
        public string Name { get; } = name;
        /// <summary>The second requests racing slow first ones; only a few at a time.</summary>
        public HedgeBudget Hedges { get; } = new(MaxHedges);
        /// <summary>Its retries, for the log.</summary>
        public RetryNotes Retries { get; } = retries;
        public SafeFileHandle Handle { get; } = handle;
        public StrongBox<Uri> Url { get; } = url;
        public SemaphoreSlim UrlLock { get; } = urlLock;
        public DownloadRequest Request { get; } = request;
        public StrongBox<int> Waiting { get; } = waiting;
        /// <summary>1 while the last answer was a web page instead of the file.</summary>
        public StrongBox<int> SignIn { get; } = signIn;
        public DownloadState State { get; } = state;

        /// <summary>Logs the first web page that came back instead of the file.</summary>
        public void NoteSignInPage(Exception ex)
        {
            Volatile.Write(ref SignIn.Value, 1);
            if (Interlocked.Exchange(ref _toldSignIn, 1) == 0)
                Log.Warn($"{Name}: the network answered with a web page instead of the file ({ex.Message}); a Wi-Fi sign-in page? Trying again.");
        }

        public void NoteFirstBytes()
        {
            if (Interlocked.Exchange(ref _firstBytes, 1) != 0) return;
            Log.Info($"{Name}: first bytes after {Stopwatch.GetElapsedTime(started).TotalMilliseconds:0} ms{(sizeKnown ? " (size known, no size check first)" : "")}");
        }
    }

    /// <summary>
    /// How many second requests one download may have racing at once. When
    /// every part is waiting, the network or the server is slow, not one
    /// connection: a second request per part only doubles the load at the worst
    /// moment, and queues behind the first ones for the server's connections.
    /// </summary>
    internal const int MaxHedges = 2;

    /// <summary>Second requests in flight for one download, up to a limit.</summary>
    private sealed class HedgeBudget(int limit)
    {
        private int _inFlight;

        public bool TryTake()
        {
            for (var now = Volatile.Read(ref _inFlight); now < limit; now = Volatile.Read(ref _inFlight))
            {
                if (Interlocked.CompareExchange(ref _inFlight, now + 1, now) == now) return true;
            }
            return false;
        }

        public void Release() => Interlocked.Decrement(ref _inFlight);
    }

    /// <summary>
    /// A download's retries in danstore.log, without flooding it. A retry after
    /// a quiet spell is said straight away; the ones that follow within a
    /// second (a network hiccup makes every part retry at once) are counted
    /// and said together, at most about once a second, and at the end.
    /// </summary>
    private sealed class RetryNotes(string name)
    {
        private static readonly TimeSpan Spacing = TimeSpan.FromSeconds(1);
        private readonly object _gate = new();
        private long _lastLine;
        private int _held;
        private string? _latest;

        /// <param name="what">What is tried again: "part 3", "the size check".</param>
        public void Note(string what, Exception ex)
        {
            var why = Log.Causes(ex);
            lock (_gate)
            {
                _held++;
                _latest = $"{what}, after {why}";
                if (_lastLine != 0 && Stopwatch.GetElapsedTime(_lastLine) < Spacing) return;
                if (_held == 1) Say($"trying {what} again after {why}");
                else SayHeld();
            }
        }

        /// <summary>Says the retries held back, once a second has passed since the last line, or straight away when <paramref name="now"/>.</summary>
        public void Flush(bool now = false)
        {
            lock (_gate)
            {
                if (_held == 0 || !now && Stopwatch.GetElapsedTime(_lastLine) < Spacing) return;
                SayHeld();
            }
        }

        private void SayHeld() => Say($"tried again {_held} more {(_held == 1 ? "time" : "times")}; the latest, {_latest}");

        private void Say(string what)
        {
            Log.Info($"{name}: {what}");
            _held = 0;
            _latest = null;
            _lastLine = Stopwatch.GetTimestamp();
        }
    }

    /// <summary>
    /// How many connections to open: one per range still to fetch, or more
    /// when a few big ranges are left (after a resume), never more than
    /// <see cref="Connections"/>. The extra ones take over half of a big range
    /// straight away; with more ranges left than connections (a resume after
    /// steals), each connection takes the next range when it finishes one.
    /// </summary>
    internal int WorkerCount(DownloadState state, bool onePiece)
    {
        var pending = state.Segments.Where(s => !s.IsComplete).ToList();
        if (pending.Count == 0) return 0;
        if (onePiece || pending.Any(s => s.End < 0)) return 1;
        var left = pending.Sum(s => s.End - (s.Start + s.Done) + 1);
        var wanted = Math.Max(pending.Count, (int)Math.Min(int.MaxValue, left / MinSegment));
        // Never more than the setting says; TakeConnections then shares them out between downloads.
        return Math.Clamp(wanted, 1, Math.Clamp(Connections, 1, 16));
    }

    /// <summary>One connection: fetches ranges until none is left, then takes over the back half of the biggest one still running.</summary>
    private async Task WorkerAsync(Transfer transfer, CancellationTokenSource workers)
    {
        try
        {
            while ((transfer.State.TakeNext() ?? transfer.State.Steal(MinSteal)) is { } segment)
            {
                await RunSegmentAsync(segment, transfer, workers.Token).ConfigureAwait(false);
            }
        }
        catch
        {
            // One connection failing for good stops the others; what they fetched is kept.
            try { await workers.CancelAsync().ConfigureAwait(false); }
            catch (ObjectDisposedException) { }
            throw;
        }
    }

    private async Task RunSegmentAsync(SegmentState segment, Transfer transfer, CancellationToken ct)
    {
        var request = transfer.Request;
        var failures = 0;
        var refreshes = 0;
        var lastProgress = Stopwatch.GetTimestamp();
        while (!segment.IsComplete)
        {
            ct.ThrowIfCancellationRequested();
            var current = transfer.Url.Value;
            try
            {
                var from = segment.Start + segment.Done;
                // The end asked for. Another connection may take over the back of this range
                // while the reply is on its way (segment.End then moves); the reply still
                // covers what was asked, and only what is left of the range is written.
                var end = segment.End;
                // Positions in the remote file are shifted for a slice; the local file starts at 0.
                // (A slice's size is known, so its segments always have an end.)
                var shift = request.Offset ?? 0;
                using var connection = await ConnectHedgedAsync(current, shift + from, end >= 0 ? shift + end : -1, request, ct, transfer.Hedges).ConfigureAwait(false);
                var response = connection.Response;

                if (IsExpiredLink(response.StatusCode) && request.RefreshUrl is not null && refreshes < MaxRefreshesInARow)
                {
                    // Signed links expire, on long downloads more than once; get one new link for everyone.
                    await transfer.UrlLock.WaitAsync(ct).ConfigureAwait(false);
                    try
                    {
                        if (transfer.Url.Value == current) transfer.Url.Value = await request.RefreshUrl(ct).ConfigureAwait(false);
                    }
                    finally
                    {
                        transfer.UrlLock.Release();
                    }
                    refreshes++;
                    continue;
                }
                if (response.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable) throw new RestartException();
                if (!response.IsSuccessStatusCode)
                    throw new HttpRequestException($"The download server answered HTTP {(int)response.StatusCode}.", null, response.StatusCode);
                if (request.IsSlice
                    && (response.StatusCode != HttpStatusCode.PartialContent || response.Content.Headers.ContentRange is not { } range
                        || range.From != shift + from || range.To != shift + end))
                {
                    // Anything but exactly the bytes asked for would be the wrong file.
                    throw new DownloadFailedException("The download server can't send part of a file.",
                        new NotSupportedException($"Asked for bytes {shift + from}-{shift + end}, got HTTP {(int)response.StatusCode} {response.Content.Headers.ContentRange}."));
                }
                if (from > 0 && response.StatusCode != HttpStatusCode.PartialContent)
                {
                    // The server ignored the range and sent the file from its first byte:
                    // fine for the first part (start it over), not for any other.
                    if (segment.Start > 0) throw new RangesIgnoredException();
                    segment.Done = 0;
                }

                var stream = connection.Stream!;
                var buffer = connection.Buffer;
                var read = connection.FirstRead;
                while (true)
                {
                    if (read == 0)
                    {
                        if (segment.End < 0) segment.End = segment.Start + segment.Done - 1;
                        break;
                    }
                    // Another connection may have taken over the end of this range meanwhile:
                    // only what is still this range's is written.
                    var position = segment.Start + segment.Done;
                    var keep = transfer.State.Claim(segment, position, read);
                    if (keep <= 0) break;
                    await _limiter.WaitAsync(keep, ct).ConfigureAwait(false);
                    await RandomAccess.WriteAsync(transfer.Handle, buffer.AsMemory(0, keep), position, ct).ConfigureAwait(false);
                    segment.Done += keep;
                    transfer.NoteFirstBytes();
                    Volatile.Write(ref transfer.SignIn.Value, 0);
                    failures = 0;
                    refreshes = 0;
                    lastProgress = Stopwatch.GetTimestamp();
                    if (segment.IsComplete) break;

                    var want = segment.End >= 0 ? (int)Math.Min(buffer.Length, segment.End - (segment.Start + segment.Done) + 1) : buffer.Length;
                    using var stall = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    stall.CancelAfter(StallTimeout);
                    try
                    {
                        read = await stream.ReadAsync(buffer.AsMemory(0, want), stall.Token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                    {
                        throw new IOException("The connection stalled.");
                    }
                    catch (ObjectDisposedException ex)
                    {
                        // A timer fired just as the last read's bytes arrived, and SocketsHttpHandler
                        // tore the connection down under the reply: a dropped connection, asked for again.
                        // A pause or cancel that tore it down stays a pause or cancel.
                        // (Only here, at the read: an ObjectDisposedException anywhere else is a real bug.)
                        ct.ThrowIfCancellationRequested();
                        throw new IOException("The connection was closed.", ex);
                    }
                }
                if (!segment.IsComplete) throw new IOException("The connection closed early.");
            }
            catch (Exception ex) when (IsRetryable(ex, ct))
            {
                // A sign-in page waits like a lost connection: once the user signs in, the file comes through.
                if (ex is SignInPageException) transfer.NoteSignInPage(ex);
                var offline = !Internet.IsOnline;
                if (!offline && Stopwatch.GetElapsedTime(lastProgress) > Patience)
                {
                    if (ex is OperationCanceledException) throw new IOException("The connection timed out.", ex);
                    throw;
                }
                transfer.Retries.Note($"part {transfer.State.NumberOf(segment)}", ex);
                Interlocked.Increment(ref transfer.Waiting.Value);
                try
                {
                    if (offline)
                    {
                        // No internet: nothing to give up on. Carry on the moment it's back,
                        // with the full patience again for whatever happens next.
                        await Internet.WaitAsync(MaxRetryDelay, ct).ConfigureAwait(false);
                        lastProgress = Stopwatch.GetTimestamp();
                        failures = 0;
                    }
                    else
                    {
                        await Task.Delay(RetryDelay(++failures), ct).ConfigureAwait(false);
                    }
                }
                finally
                {
                    Interlocked.Decrement(ref transfer.Waiting.Value);
                }
            }
        }
    }

    /// <summary>An answered request: its response and, when it succeeded, the first bytes of the body.</summary>
    private sealed class Connection(HttpResponseMessage response, Stream? stream = null, byte[]? buffer = null, int firstRead = 0) : IDisposable
    {
        public HttpResponseMessage Response { get; } = response;
        public Stream? Stream { get; } = stream;
        public byte[] Buffer { get; } = buffer ?? [];
        /// <summary>How many bytes of <see cref="Buffer"/> already hold the start of the range.</summary>
        public int FirstRead { get; } = firstRead;

        public void Dispose()
        {
            Stream?.Dispose();
            Response.Dispose();
        }
    }

    /// <summary>
    /// Asks for a range and waits for its first bytes. When they haven't come
    /// after <see cref="HedgeDelay"/> (a lost connection attempt, a slow
    /// server), a second request races the first, unless the download already
    /// has <see cref="MaxHedges"/> racing; the first good answer is kept and
    /// the other called off. An error answer doesn't win the race while the
    /// other request is still on its way.
    /// </summary>
    /// <param name="hedges">The download's second requests in flight, to keep them few; null for no limit.</param>
    private async Task<Connection> ConnectHedgedAsync(Uri url, long from, long end, DownloadRequest request, CancellationToken ct, HedgeBudget? hedges = null)
    {
        var name = System.IO.Path.GetFileName(request.Path);
        var firstCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var first = ConnectAsync(url, from, end, request, firstCts.Token);
        Task<Connection>? second = null;
        CancellationTokenSource? secondCts = null;
        Task<Connection>? kept = null;
        var hedged = false;
        try
        {
            using (var delay = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                if (await Task.WhenAny(first, Task.Delay(HedgeDelay, delay.Token)).ConfigureAwait(false) == first)
                {
                    await delay.CancelAsync().ConfigureAwait(false);
                    kept = first;
                    return await first.ConfigureAwait(false);
                }
            }
            ct.ThrowIfCancellationRequested();
            if (hedges is not null && !hedges.TryTake())
            {
                // Enough second requests are racing already: everything is slow, not this
                // connection. This one waits for its first request, which its header timeout bounds.
                kept = first;
                return await first.ConfigureAwait(false);
            }
            hedged = hedges is not null;
            Log.Info($"{name}: no answer after {HedgeDelay.TotalSeconds:0.#} s, racing a second request for the same bytes");
            secondCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            second = ConnectAsync(url, from, end, request, secondCts.Token);

            var winner = await Task.WhenAny(first, second).ConfigureAwait(false);
            if (!Succeeded(winner))
            {
                // The quicker one failed, or answered with an error (a 403, a 503): the other
                // may still come through, so it is waited for. When both fail, an error answer
                // (a link to refresh, a busy server) says more than an exception.
                var other = winner == first ? second : first;
                await ((Task)other).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                ct.ThrowIfCancellationRequested();
                if (Succeeded(other) || !winner.IsCompletedSuccessfully) winner = other;
            }
            kept = winner;
            var connection = await winner.ConfigureAwait(false);
            if (winner == second && Succeeded(second)) Log.Info($"{name}: the second request answered first");
            return connection;
        }
        finally
        {
            if (hedged) hedges!.Release();
            // Whichever lost is called off, and its answer, if one comes, thrown away.
            CallOff(first, firstCts, first == kept);
            if (second is not null) CallOff(second, secondCts!, second == kept);
        }

        static bool Succeeded(Task<Connection> attempt) => attempt.IsCompletedSuccessfully && attempt.Result.Response.IsSuccessStatusCode;

        static void CallOff(Task<Connection> attempt, CancellationTokenSource cts, bool kept)
        {
            if (kept && attempt.IsCompletedSuccessfully)
            {
                cts.Dispose();
                return;
            }
            cts.Cancel();
            _ = attempt.ContinueWith(t =>
            {
                if (t.IsCompletedSuccessfully) t.Result.Dispose();
                else _ = t.Exception;
                cts.Dispose();
            }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }
    }

    /// <summary>
    /// One request for a range, up to its first bytes. No answer within
    /// <see cref="HeaderTimeout"/> counts as a dropped connection, so it is
    /// retried instead of waiting on a connection that will never answer.
    /// A web page where the file should be (a Wi-Fi sign-in page) is turned
    /// away before a byte of it is written: see <see cref="SignInPageException"/>.
    /// </summary>
    private async Task<Connection> ConnectAsync(Uri url, long from, long end, DownloadRequest request, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(HeaderTimeout);
        HttpResponseMessage response;
        using (var message = new HttpRequestMessage(HttpMethod.Get, url))
        {
            if (end >= 0) message.Headers.Range = new RangeHeaderValue(from, end);
            else if (from > 0) message.Headers.Range = new RangeHeaderValue(from, null);
            try
            {
                response = await _client.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
            {
                throw new IOException("The download server didn't answer in time.", ex);
            }
        }
        if ((int)response.StatusCode == 511)
        {
            response.Dispose();
            throw new SignInPageException("The network asks to sign in (HTTP 511).");
        }
        if (!response.IsSuccessStatusCode) return new Connection(response);
        Stream? stream = null;
        try
        {
            if (NotTheFile(request, response) is { } why) throw new SignInPageException(why);
            stream = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
            var buffer = new byte[BufferSize];
            var want = Math.Max(1, end >= 0 ? (int)Math.Min(buffer.Length, end - from + 1) : buffer.Length);
            var read = await stream.ReadAsync(buffer.AsMemory(0, want), timeout.Token).ConfigureAwait(false);
            // The start of the file (or a whole file sent instead of a range): a web page can't be it.
            if ((from == 0 || response.StatusCode == HttpStatusCode.OK) && !ExpectsWebPage(request))
            {
                // Enough of it to tell, unless that's all there is. A whole answer to a range
                // (a sign-in page ignores ranges) can be read past the range: only the range is kept.
                var limit = response.StatusCode == HttpStatusCode.OK ? buffer.Length : want;
                while (read > 0 && read < Math.Min(PageSniff, limit))
                {
                    var more = await stream.ReadAsync(buffer.AsMemory(read, limit - read), timeout.Token).ConfigureAwait(false);
                    if (more == 0) break;
                    read += more;
                }
                if (StartsLikeWebPage(buffer.AsSpan(0, read))) throw new SignInPageException("The answer starts like a web page.");
            }
            // From here on, only the stall timeout applies.
            timeout.CancelAfter(Timeout.InfiniteTimeSpan);
            if (timeout.IsCancellationRequested)
            {
                // Cancelled during the last read, after its bytes came: the handler has torn this
                // connection down, so it isn't handed on to be read from. A pause or cancel
                // (the token this one is linked to) stays one; otherwise the header timeout fired.
                ct.ThrowIfCancellationRequested();
                throw new IOException("The download server stopped answering.");
            }
            return new Connection(response, stream, buffer, read);
        }
        catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
        {
            stream?.Dispose();
            response.Dispose();
            throw new IOException("The download server stopped answering.", ex);
        }
        catch (ObjectDisposedException ex)
        {
            // As in the read loop: the connection was torn down under a read of the reply.
            stream?.Dispose();
            response.Dispose();
            ct.ThrowIfCancellationRequested();
            throw new IOException("The connection was closed.", ex);
        }
        catch
        {
            stream?.Dispose();
            response.Dispose();
            throw;
        }
    }

    private async Task<(long Total, bool Ranges, Uri Url)> ProbeAsync(Uri url, DownloadRequest request, IProgress<DownloadProgress>? progress, RetryNotes retries, CancellationToken ct)
    {
        var started = Stopwatch.GetTimestamp();
        var refreshes = 0;
        for (var failures = 0; ;)
        {
            try
            {
                using var connection = await ConnectHedgedAsync(url, 0, 0, request, ct).ConfigureAwait(false);
                var response = connection.Response;
                if (response.StatusCode == HttpStatusCode.PartialContent && response.Content.Headers.ContentRange?.Length is { } length)
                    return (length, true, url);
                if (response.IsSuccessStatusCode) return (response.Content.Headers.ContentLength ?? 0, false, url);
                if (IsExpiredLink(response.StatusCode) && request.RefreshUrl is not null && refreshes < 2)
                {
                    url = await request.RefreshUrl(ct).ConfigureAwait(false);
                    refreshes++;
                    continue;
                }
                var error = new HttpRequestException($"The download server answered HTTP {(int)response.StatusCode}.", null, response.StatusCode);
                if (!IsRetryable(error, ct)) throw new DownloadFailedException(Describe(error, request.Path), error);
                throw error;
            }
            catch (Exception ex) when (IsRetryable(ex, ct) && (!Internet.IsOnline || Stopwatch.GetElapsedTime(started) < Patience))
            {
                retries.Note("the size check", ex);
                var offline = !Internet.IsOnline;
                if (ex is SignInPageException && failures == 0)
                    Log.Warn($"{System.IO.Path.GetFileName(request.Path)}: the network answered with a web page instead of the file ({ex.Message}); a Wi-Fi sign-in page? Trying again.");
                progress?.Report(new DownloadProgress(0, request.ExpectedSize ?? 0, 0) { WaitingForNetwork = true, Offline = offline, SignInNeeded = !offline && ex is SignInPageException });
                if (offline)
                {
                    // As for a download under way: no time limit while there's no internet.
                    await Internet.WaitAsync(MaxRetryDelay, ct).ConfigureAwait(false);
                    started = Stopwatch.GetTimestamp();
                    failures = 0;
                }
                else
                {
                    await Task.Delay(RetryDelay(++failures), ct).ConfigureAwait(false);
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException || ex is OperationCanceledException && !ct.IsCancellationRequested)
            {
                throw new DownloadFailedException(Describe(ex, request.Path), ex);
            }
        }
    }

    // ---- A web page instead of the file ----

    /// <summary>How many bytes of an answer are looked at to tell a web page from the file.</summary>
    private const int PageSniff = 64;

    /// <summary>Why an answer's headers show it isn't the file asked for (a sign-in page), or null.</summary>
    private static string? NotTheFile(DownloadRequest request, HttpResponseMessage response)
    {
        if (ExpectsWebPage(request)) return null;
        var type = response.Content.Headers.ContentType?.MediaType;
        if (type is not null && (type.Equals("text/html", StringComparison.OrdinalIgnoreCase) || type.Equals("application/xhtml+xml", StringComparison.OrdinalIgnoreCase)))
            return $"The answer is a web page ({type}).";
        // The whole file sent: it has the size Windows Update gave for it.
        if (response.StatusCode == HttpStatusCode.OK && !request.IsSlice && request.ExpectedSize is > 0 && response.Content.Headers.ContentLength is { } length && length != request.ExpectedSize)
            return $"The answer is {length:N0} bytes, not the {request.ExpectedSize:N0} bytes the file has.";
        return null;
    }

    /// <summary>The file asked for is itself a web page (DanStore never downloads one, but then a page is no surprise).</summary>
    private static bool ExpectsWebPage(DownloadRequest request) =>
        System.IO.Path.GetExtension(request.Path).ToLowerInvariant() is ".htm" or ".html" or ".xhtml";

    /// <summary>Starts with "&lt;!DOCTYPE" or "&lt;html", in any case, after a byte order mark or white space.</summary>
    internal static bool StartsLikeWebPage(ReadOnlySpan<byte> start)
    {
        if (start.StartsWith("﻿"u8)) start = start[3..];
        start = start.TrimStart(" \t\r\n"u8);
        return StartsWithIgnoringCase(start, "<!doctype"u8) || StartsWithIgnoringCase(start, "<html"u8);

        static bool StartsWithIgnoringCase(ReadOnlySpan<byte> text, ReadOnlySpan<byte> prefix) =>
            text.Length >= prefix.Length && System.Text.Ascii.EqualsIgnoreCase(text[..prefix.Length], prefix);
    }

    private static bool IsExpiredLink(HttpStatusCode code) =>
        code is HttpStatusCode.Forbidden or HttpStatusCode.Gone or HttpStatusCode.NotFound or HttpStatusCode.Unauthorized;

    /// <summary>
    /// Errors worth waiting out: no network, dropped or stalled connections,
    /// timeouts, busy servers, a sign-in page. Not a problem with files on this
    /// PC: trying again only repeats it.
    /// </summary>
    private static bool IsRetryable(Exception ex, CancellationToken ct) => !ct.IsCancellationRequested && !LocalFileProblem.IsLocal(ex) && ex switch
    {
        HttpRequestException { StatusCode: { } code } => (int)code >= 500 || code is HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests,
        HttpRequestException or IOException => true,
        // A timeout inside the HTTP stack, not the caller cancelling.
        OperationCanceledException => true,
        _ => false,
    };

    /// <summary>A random number from 0 to 1, for spreading retries out. Replaceable (or seeded) for tests.</summary>
    internal Func<double> NextRandom { get; set; } = Random.Shared.NextDouble;

    /// <summary>
    /// The pause before retry number <paramref name="failures"/>: half a
    /// second, doubling each time, give or take a quarter at random, and never
    /// more than <see cref="MaxRetryDelay"/>. The random part keeps the parts of
    /// a download that failed together (a network hiccup) from retrying in step.
    /// </summary>
    internal TimeSpan RetryDelay(int failures)
    {
        var max = MaxRetryDelay.TotalMilliseconds;
        var doubled = Math.Min(max, 500 * Math.Pow(2, Math.Min(failures, 16) - 1));
        var spread = doubled * (0.75 + 0.5 * Math.Clamp(NextRandom(), 0, 1));
        return TimeSpan.FromMilliseconds(Math.Min(max, spread));
    }

    private static List<SegmentState> Split(long total, int connections)
    {
        var count = (int)Math.Clamp(total / MinSegment, 1, connections);
        var size = total / count;
        var list = new List<SegmentState>(count);
        for (var i = 0; i < count; i++)
        {
            var start = i * size;
            var end = i == count - 1 ? total - 1 : start + size - 1;
            list.Add(new SegmentState { Start = start, End = end });
        }
        return list;
    }

    private static bool HasVerification(DownloadRequest r) => r.Sha256 is not null || r.Digest is not null;

    /// <summary>Checks every hash we know for the file; with none to check, only the size.</summary>
    public static async Task<bool> VerifyAsync(DownloadRequest request, string path, CancellationToken ct)
    {
        var length = new FileInfo(path).Length;
        if (request.ExpectedSize is > 0 && request.ExpectedSize != length) return false;

        var wantSha256 = request.Sha256?.ToLowerInvariant();
        string? wantDigestHex = null;
        var digestIsSha1 = false;
        if (request.Digest is not null)
        {
            wantDigestHex = Store.PackageNames.DigestToHex(request.Digest);
            digestIsSha1 = !string.Equals(request.DigestAlgorithm, "SHA256", StringComparison.OrdinalIgnoreCase);
            if (!digestIsSha1) wantSha256 ??= wantDigestHex;
        }
        if (wantSha256 is null && wantDigestHex is null) return true;

        using var sha256 = wantSha256 is null ? null : IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using var sha1 = digestIsSha1 && wantDigestHex is not null ? IncrementalHash.CreateHash(HashAlgorithmName.SHA1) : null;
        var buffer = new byte[1024 * 1024];
        await using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1, FileOptions.Asynchronous | FileOptions.SequentialScan))
        {
            int read;
            while ((read = await stream.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
            {
                sha256?.AppendData(buffer, 0, read);
                sha1?.AppendData(buffer, 0, read);
            }
        }
        if (sha256 is not null && Convert.ToHexString(sha256.GetHashAndReset()).ToLowerInvariant() != wantSha256) return false;
        if (sha1 is not null && Convert.ToHexString(sha1.GetHashAndReset()).ToLowerInvariant() != wantDigestHex) return false;
        return true;
    }

    private static DownloadState? LoadState(string stateFile, string part, DownloadRequest request)
    {
        try
        {
            if (!File.Exists(stateFile) || !File.Exists(part)) return null;
            var state = JsonSerializer.Deserialize(File.ReadAllText(stateFile), CoreJson.Default.DownloadState);
            if (state is null || state.Segments.Count == 0) return null;
            // Only resume the very same file.
            if (request.ExpectedSize is > 0 && state.Total != request.ExpectedSize) return null;
            if (request.Sha256 != state.Sha256 || request.Digest != state.Digest || request.Offset != state.Offset) return null;
            if (state.Total > 0 && new FileInfo(part).Length != state.Total) return null;
            return state;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static void SaveState(string stateFile, DownloadState state)
    {
        if (state.Total <= 0 || state.Segments.Count == 1 && state.Segments[0].End < 0) return;
        try
        {
            var tmp = stateFile + ".tmp";
            File.WriteAllText(tmp, state.ToJson());
            File.Move(tmp, stateFile, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Resume info is a bonus; the download itself goes on.
        }
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>
    /// How much of a file an earlier attempt already left on disk (a finished
    /// file of the right size counts whole), so a resumed download's progress
    /// starts where it stopped instead of at zero. Nothing here is trusted: the
    /// download still checks it as strictly as ever.
    /// </summary>
    public static long ReceivedSoFar(DownloadRequest request)
    {
        try
        {
            if (File.Exists(request.Path))
                return request.ExpectedSize is > 0 && new FileInfo(request.Path).Length == request.ExpectedSize ? request.ExpectedSize.Value : 0;
            return LoadState(request.Path + ".dstate", request.Path + ".part", request)?.Received ?? 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    /// <summary>Removes the partial-download leftovers of a file.</summary>
    public static void DiscardPartial(string path)
    {
        TryDelete(path + ".part");
        TryDelete(path + ".dstate");
    }

    /// <summary>What stopped a download, in plain words: a problem with files on this PC first, then the network's.</summary>
    private static string Describe(Exception ex, string path) => LocalFileProblem.Describe(ex, FolderOf(path)) ?? ex switch
    {
        SignInPageException => SignInPage,
        // The status stays on the exception inside, for the log and the Downloads list's own words.
        HttpRequestException { StatusCode: not null } => "The download server didn't send the file. Try again in a moment.",
        HttpRequestException => "Couldn't reach the download server. Check your internet connection, then try again.",
        IOException { InnerException: OperationCanceledException } => "The download server stopped answering. Try again to carry on where it stopped.",
        IOException => "The connection kept dropping. Try again to carry on where it stopped.",
        OperationCanceledException => "The download server stopped answering. Try again to carry on where it stopped.",
        _ => ex.Message,
    };

    public void Dispose() => _client.Dispose();

    private sealed class StrongBox<T>(T value)
    {
        public T Value = value;
    }

    private sealed class SpeedMeter
    {
        private readonly Queue<(long Ticks, long Bytes)> _samples = new();
        public double Sample(long bytes)
        {
            var now = Stopwatch.GetTimestamp();
            _samples.Enqueue((now, bytes));
            while (_samples.Count > 2 && Stopwatch.GetElapsedTime(_samples.Peek().Ticks, now) > TimeSpan.FromSeconds(4)) _samples.Dequeue();
            var (t0, b0) = _samples.Peek();
            var seconds = Stopwatch.GetElapsedTime(t0, now).TotalSeconds;
            return seconds > 0.2 ? Math.Max(0, (bytes - b0) / seconds) : 0;
        }
    }
}

public sealed class DownloadState
{
    /// <summary>Guards <see cref="Segments"/> (connections add ranges to it) and every range's end.</summary>
    internal readonly object Gate = new();

    public long Total { get; set; }
    public string? Sha256 { get; set; }
    public string? Digest { get; set; }
    /// <summary>Where a slice starts in the remote file; null for a whole file.</summary>
    public long? Offset { get; set; }
    public List<SegmentState> Segments { get; set; } = [];

    public long Received
    {
        get
        {
            lock (Gate) return Segments.Sum(s => Interlocked.Read(ref s.DoneField));
        }
    }

    /// <summary>A range's number, from 1, as the log calls it ("part 3").</summary>
    internal int NumberOf(SegmentState segment)
    {
        lock (Gate) return Segments.IndexOf(segment) + 1;
    }

    /// <summary>A range nobody is fetching yet, now this caller's.</summary>
    internal SegmentState? TakeNext()
    {
        lock (Gate)
        {
            var next = Segments.FirstOrDefault(s => !s.Taken && !s.IsComplete);
            if (next is not null) next.Taken = true;
            return next;
        }
    }

    /// <summary>
    /// Takes over the back half of the range with the most left to fetch, when
    /// both halves would be at least <paramref name="minPiece"/> bytes: the
    /// connection fetching it stops where its half ends.
    /// </summary>
    internal SegmentState? Steal(long minPiece)
    {
        lock (Gate)
        {
            SegmentState? victim = null;
            long best = 0;
            foreach (var s in Segments)
            {
                if (s.End < 0 || s.IsComplete) continue;
                var left = s.End - s.NextByte + 1;
                if (left > best)
                {
                    best = left;
                    victim = s;
                }
            }
            if (victim is null || best < 2 * minPiece) return null;
            var split = victim.NextByte + best / 2;
            var stolen = new SegmentState { Start = split, End = victim.End, Taken = true };
            victim.End = split - 1;
            Segments.Add(stolen);
            return stolen;
        }
    }

    /// <summary>
    /// How many of <paramref name="read"/> bytes arriving at <paramref name="position"/>
    /// still belong to <paramref name="segment"/> (another connection may have
    /// taken over its end); those are kept out of reach of <see cref="Steal"/> until written.
    /// </summary>
    internal int Claim(SegmentState segment, long position, int read)
    {
        lock (Gate)
        {
            if (segment.End < 0) return read;
            var keep = (int)Math.Max(0, Math.Min(read, segment.End - position + 1));
            segment.Writing = position + keep;
            return keep;
        }
    }

    /// <summary>Serializes a consistent copy while connections keep working.</summary>
    internal string ToJson()
    {
        lock (Gate) return JsonSerializer.Serialize(this, CoreJson.Default.DownloadState);
    }
}

public sealed class SegmentState
{
    internal long DoneField;
    public long Start { get; set; }
    /// <summary>Inclusive; -1 while the length is unknown.</summary>
    public long End { get; set; }
    public long Done
    {
        get => Interlocked.Read(ref DoneField);
        set => Interlocked.Exchange(ref DoneField, value);
    }

    /// <summary>A connection is fetching this range (not saved: after a restart nobody is).</summary>
    internal bool Taken { get; set; }

    /// <summary>Where the bytes being written right now end (exclusive).</summary>
    internal long Writing { get; set; }

    /// <summary>The first byte nobody has fetched or is writing yet.</summary>
    internal long NextByte => Math.Max(Start + Done, Writing);

    public bool IsComplete => End >= 0 && Start + Done > End;
}

/// <summary>A shared token bucket: every download together stays under the limit.</summary>
internal sealed class BandwidthLimiter
{
    private readonly object _gate = new();
    private double _tokens;
    private long _lastTicks = Stopwatch.GetTimestamp();
    public long BytesPerSecond { get; set; }

    public async ValueTask WaitAsync(int bytes, CancellationToken ct)
    {
        while (true)
        {
            var limit = BytesPerSecond;
            if (limit <= 0) return;
            TimeSpan wait;
            lock (_gate)
            {
                var now = Stopwatch.GetTimestamp();
                _tokens = Math.Min(limit, _tokens + Stopwatch.GetElapsedTime(_lastTicks, now).TotalSeconds * limit);
                _lastTicks = now;
                if (_tokens >= bytes || _tokens >= limit)
                {
                    _tokens -= bytes;
                    return;
                }
                wait = TimeSpan.FromSeconds((bytes - _tokens) / limit);
            }
            await Task.Delay(wait < TimeSpan.FromMilliseconds(10) ? TimeSpan.FromMilliseconds(10) : wait, ct).ConfigureAwait(false);
        }
    }
}
