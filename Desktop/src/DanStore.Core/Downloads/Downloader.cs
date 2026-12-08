using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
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
}

public readonly record struct DownloadProgress(long Received, long Total, double BytesPerSecond)
{
    public double Fraction => Total > 0 ? Math.Clamp((double)Received / Total, 0, 1) : 0;
}

public sealed class DownloadFailedException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Downloads big files fast and safely: several ranges in parallel, resume
/// after a dropped connection or an app restart, a fresh signed link when
/// one expires, a shared speed limit, and a checksum check before anything
/// is handed to Windows. A file that is already complete and verified is
/// reused, so reinstalling is instant.
/// </summary>
public sealed class Downloader : IDisposable
{
    private const long MinSegment = 4L * 1024 * 1024;
    private const int BufferSize = 128 * 1024;
    private static readonly TimeSpan StallTimeout = TimeSpan.FromSeconds(30);

    private readonly HttpClient _client;
    private readonly BandwidthLimiter _limiter = new();

    public Downloader(HttpMessageHandler? handler = null)
    {
        _client = new HttpClient(handler ?? Store.StoreHttp.CreateHandler(), disposeHandler: true) { Timeout = Timeout.InfiniteTimeSpan };
        _client.DefaultRequestHeaders.UserAgent.ParseAdd($"DanStore/{AppInfo.Version}");
    }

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
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(request.Path))!);
        if (File.Exists(request.Path))
        {
            var length = new FileInfo(request.Path).Length;
            if ((request.ExpectedSize is null || request.ExpectedSize == length) && HasVerification(request) && await VerifyAsync(request, request.Path, ct).ConfigureAwait(false))
            {
                progress?.Report(new DownloadProgress(length, length, 0));
                return;
            }
            File.Delete(request.Path);
        }

        var part = request.Path + ".part";
        var stateFile = request.Path + ".dstate";
        var url = request.Url;
        var state = LoadState(stateFile, part, request);

        if (state is null)
        {
            (var total, var ranges, url) = await ProbeAsync(url, request, ct).ConfigureAwait(false);
            if (total <= 0 && request.ExpectedSize is > 0) total = request.ExpectedSize.Value;
            state = new DownloadState
            {
                Total = total,
                Sha256 = request.Sha256,
                Digest = request.Digest,
                Segments = ranges && total > 0 ? Split(total, Math.Clamp(Connections, 1, 16)) : [new SegmentState { Start = 0, End = total > 0 ? total - 1 : -1 }],
            };
            if (File.Exists(part)) File.Delete(part);
        }

        var watch = Stopwatch.StartNew();
        var speed = new SpeedMeter();
        using var reportCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var reporter = Task.Run(async () =>
        {
            var lastSave = 0L;
            while (!reportCts.IsCancellationRequested)
            {
                try { await Task.Delay(250, reportCts.Token).ConfigureAwait(false); }
                catch (OperationCanceledException) { break; }
                var received = state.Received;
                progress?.Report(new DownloadProgress(received, state.Total, speed.Sample(received)));
                if (watch.ElapsedMilliseconds - lastSave > 1500)
                {
                    lastSave = watch.ElapsedMilliseconds;
                    SaveState(stateFile, state);
                }
            }
        }, CancellationToken.None);

        try
        {
            using (var handle = File.OpenHandle(part, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read, FileOptions.Asynchronous))
            {
                if (state.Total > 0 && RandomAccess.GetLength(handle) != state.Total) RandomAccess.SetLength(handle, state.Total);
                var urlLock = new SemaphoreSlim(1, 1);
                var urlBox = new StrongBox<Uri>(url);
                await Task.WhenAll(state.Segments.Where(s => !s.IsComplete).Select(s => RunSegmentAsync(s, state, handle, urlBox, urlLock, request, ct))).ConfigureAwait(false);
                if (state.Total <= 0) state.Total = state.Segments.Sum(s => s.Done);
            }
        }
        catch (OperationCanceledException)
        {
            SaveState(stateFile, state);
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException)
        {
            SaveState(stateFile, state);
            throw new DownloadFailedException(Describe(ex), ex);
        }
        finally
        {
            await reportCts.CancelAsync().ConfigureAwait(false);
            await reporter.ConfigureAwait(false);
        }

        progress?.Report(new DownloadProgress(state.Total, state.Total, speed.Sample(state.Total)));
        if (!await VerifyAsync(request, part, ct).ConfigureAwait(false))
        {
            TryDelete(part);
            TryDelete(stateFile);
            throw new DownloadFailedException("The download was damaged on the way (its checksum doesn't match). Try again.");
        }
        File.Move(part, request.Path, overwrite: true);
        TryDelete(stateFile);
    }

    private async Task RunSegmentAsync(SegmentState segment, DownloadState state, SafeFileHandle handle, StrongBox<Uri> url, SemaphoreSlim urlLock, DownloadRequest request, CancellationToken ct)
    {
        var failures = 0;
        var refreshed = false;
        var buffer = new byte[BufferSize];
        while (!segment.IsComplete)
        {
            ct.ThrowIfCancellationRequested();
            var current = url.Value;
            try
            {
                using var message = new HttpRequestMessage(HttpMethod.Get, current);
                var from = segment.Start + segment.Done;
                if (segment.End >= 0) message.Headers.Range = new RangeHeaderValue(from, segment.End);
                else if (from > 0) message.Headers.Range = new RangeHeaderValue(from, null);
                using var response = await _client.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);

                if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Gone or HttpStatusCode.NotFound or HttpStatusCode.Unauthorized
                    && request.RefreshUrl is not null && !refreshed)
                {
                    // Signed links expire; get one new link for everyone.
                    await urlLock.WaitAsync(ct).ConfigureAwait(false);
                    try
                    {
                        if (url.Value == current) url.Value = await request.RefreshUrl(ct).ConfigureAwait(false);
                    }
                    finally
                    {
                        urlLock.Release();
                    }
                    refreshed = true;
                    continue;
                }
                if (!response.IsSuccessStatusCode)
                    throw new HttpRequestException($"The download server answered HTTP {(int)response.StatusCode}.", null, response.StatusCode);
                if (from > 0 && response.StatusCode != HttpStatusCode.PartialContent)
                {
                    // The server ignored the range: start this part over.
                    segment.Done = 0;
                    from = segment.Start;
                }

                await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                while (!segment.IsComplete)
                {
                    var want = segment.End >= 0 ? (int)Math.Min(buffer.Length, segment.End - (segment.Start + segment.Done) + 1) : buffer.Length;
                    using var stall = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    stall.CancelAfter(StallTimeout);
                    int read;
                    try
                    {
                        read = await stream.ReadAsync(buffer.AsMemory(0, want), stall.Token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                    {
                        throw new IOException("The connection stalled.");
                    }
                    if (read == 0)
                    {
                        if (segment.End < 0) segment.End = segment.Start + segment.Done - 1;
                        break;
                    }
                    await _limiter.WaitAsync(read, ct).ConfigureAwait(false);
                    await RandomAccess.WriteAsync(handle, buffer.AsMemory(0, read), segment.Start + segment.Done, ct).ConfigureAwait(false);
                    segment.Done += read;
                    failures = 0;
                }
                if (!segment.IsComplete) throw new IOException("The connection closed early.");
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException && !ct.IsCancellationRequested)
            {
                if (ex is HttpRequestException { StatusCode: { } code } && (int)code is >= 400 and < 500 && code != HttpStatusCode.RequestTimeout && code != HttpStatusCode.TooManyRequests)
                    throw;
                if (++failures > 6) throw;
                await Task.Delay(TimeSpan.FromMilliseconds(Math.Min(8000, 500 * Math.Pow(2, failures - 1))), ct).ConfigureAwait(false);
            }
        }
    }

    private async Task<(long Total, bool Ranges, Uri Url)> ProbeAsync(Uri url, DownloadRequest request, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                using var message = new HttpRequestMessage(HttpMethod.Get, url);
                message.Headers.Range = new RangeHeaderValue(0, 0);
                using var response = await _client.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                if (response.StatusCode == HttpStatusCode.PartialContent && response.Content.Headers.ContentRange?.Length is { } length)
                    return (length, true, url);
                if (response.IsSuccessStatusCode) return (response.Content.Headers.ContentLength ?? 0, false, url);
                if (request.RefreshUrl is not null && attempt == 1 && response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Gone or HttpStatusCode.NotFound)
                {
                    url = await request.RefreshUrl(ct).ConfigureAwait(false);
                    continue;
                }
                throw new DownloadFailedException($"The download server answered HTTP {(int)response.StatusCode}.");
            }
            catch (HttpRequestException ex) when (attempt < 3 && !ct.IsCancellationRequested)
            {
                _ = ex;
                await Task.Delay(700 * attempt, ct).ConfigureAwait(false);
            }
            catch (HttpRequestException ex)
            {
                throw new DownloadFailedException(Describe(ex), ex);
            }
        }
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
            if (request.Sha256 != state.Sha256 || request.Digest != state.Digest) return null;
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
            File.WriteAllText(tmp, JsonSerializer.Serialize(state, CoreJson.Default.DownloadState));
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

    /// <summary>Removes the partial-download leftovers of a file.</summary>
    public static void DiscardPartial(string path)
    {
        TryDelete(path + ".part");
        TryDelete(path + ".dstate");
    }

    private static string Describe(Exception ex) => ex switch
    {
        HttpRequestException { StatusCode: { } code } => $"The download server answered HTTP {(int)code}.",
        HttpRequestException => "Couldn't reach the download server. Check your internet connection.",
        IOException io when io.HResult == unchecked((int)0x80070070) || io.Message.Contains("space", StringComparison.OrdinalIgnoreCase)
            => "There isn't enough free disk space for this download.",
        IOException => "The connection kept dropping. Try again.",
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
    public long Total { get; set; }
    public string? Sha256 { get; set; }
    public string? Digest { get; set; }
    public List<SegmentState> Segments { get; set; } = [];

    public long Received => Segments.Sum(s => Interlocked.Read(ref s.DoneField));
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
