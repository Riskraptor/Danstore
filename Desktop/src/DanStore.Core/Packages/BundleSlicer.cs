using System.Collections.Concurrent;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;

namespace DanStore.Core.Packages;

/// <summary>A bundle's table of contents, read with a few range requests and checked against Microsoft's signature.</summary>
/// <param name="Size">The bundle file's size.</param>
/// <param name="Entries">The bundle's zip entries, by name (checked through the signed central directory digest).</param>
public sealed record VerifiedBundle(BundleManifest Manifest, long Size, IReadOnlyDictionary<string, ZipEntry> Entries, int Requests, long BytesRead);

/// <summary>One package to download out of a bundle.</summary>
/// <param name="FileName">A safe local file name for it.</param>
public sealed record BundlePart(BundlePackage Package, string FileName);

/// <summary>The packages of one bundle this PC needs, ready to download by byte range.</summary>
public sealed record BundleSlice(VerifiedBundle Bundle, BundlePart Application, IReadOnlyList<BundlePart> Resources)
{
    public IEnumerable<BundlePart> Parts => Resources.Prepend(Application);
    public long Size => Parts.Sum(p => p.Package.Size);
    public string Publisher => Bundle.Manifest.Identity.Publisher;
}

/// <summary>
/// Downloads only the parts of a multi-architecture bundle this PC needs.
/// <para>
/// A Store bundle holds an application package per processor, a resource
/// package per language and display scale, and stubs; an x64 PC with one
/// language needs about a third of it. The bundle's last bytes hold its zip
/// directory, its signature (AppxSignature.p7x), its block map and its
/// manifest, which lists where each inner package starts and how big it is.
/// </para>
/// <para>
/// Nothing is trusted before it is checked: the signature must be Microsoft's
/// (see <see cref="PackageSignatureVerifier"/>), the central directory and the
/// block map must match the digests it signs, and the manifest must match the
/// block map. Each inner package is itself a complete signed MSIX; after
/// download every byte of it is checked against its own signature (AXPC,
/// AXCD), its block map and the bundle's manifest. Anything that doesn't
/// check out means downloading the whole bundle instead, verified by its
/// SHA-256 as before.
/// </para>
/// </summary>
public sealed class BundleSlicer : IDisposable
{
    private const int TailSize = 64 * 1024;
    private const string SignatureName = "AppxSignature.p7x";
    private const string BlockMapName = "AppxBlockMap.xml";
    private const string ContentTypesName = "[Content_Types].xml";
    private const string BundleManifestName = "AppxMetadata/AppxBundleManifest.xml";
    private const string CodeIntegrityName = "AppxMetadata/CodeIntegrity.cat";

    private readonly HttpClient _client;
    private readonly ConcurrentDictionary<string, VerifiedBundle> _cache = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, Lazy<Task<VerifiedBundle>>> _reading = new(StringComparer.Ordinal);

    public BundleSlicer(HttpMessageHandler? handler = null, PackageSignatureVerifier? verifier = null)
    {
        _client = new HttpClient(handler ?? Store.StoreHttp.CreateHandler(), disposeHandler: true) { Timeout = TimeSpan.FromSeconds(60) };
        _client.DefaultRequestHeaders.UserAgent.ParseAdd($"DanStore/{AppInfo.Version}");
        Verifier = verifier ?? PackageSignatureVerifier.Microsoft;
    }

    public PackageSignatureVerifier Verifier { get; }

    /// <summary>
    /// How long a read of the bundle's table of contents may go unanswered
    /// before a second request races it (as the downloader does for files).
    /// </summary>
    internal TimeSpan HedgeDelay { get; init; } = TimeSpan.FromSeconds(2.5);

    /// <summary>
    /// Reads and checks a remote bundle's table of contents. The result is
    /// kept under <paramref name="cacheKey"/> (the bundle's own digest), so
    /// the app page and the install that follows read it once; a read still
    /// on its way is shared too, and goes on when one caller gives up on it.
    /// </summary>
    /// <param name="identity">Name and version Windows Update gave for this bundle; the signed manifest must say the same.</param>
    public async Task<VerifiedBundle> ReadAsync(Uri url, long size, string? cacheKey, (string Name, Version Version)? identity, CancellationToken ct)
    {
        if (cacheKey is null) return await ReadCheckedAsync(url, size, identity, ct).ConfigureAwait(false);
        if (_cache.TryGetValue(cacheKey, out var cached)) return cached;
        var reading = _reading.GetOrAdd(cacheKey, key => new Lazy<Task<VerifiedBundle>>(() => ReadAndKeepAsync(key, url, size, identity)));
        var task = reading.Value;
        _ = task.ContinueWith(_ => _reading.TryRemove(new KeyValuePair<string, Lazy<Task<VerifiedBundle>>>(cacheKey, reading)),
            CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        return await task.WaitAsync(ct).ConfigureAwait(false);
    }

    private async Task<VerifiedBundle> ReadAndKeepAsync(string cacheKey, Uri url, long size, (string Name, Version Version)? identity)
    {
        // Someone may still be waiting for it, so one caller giving up doesn't call it off.
        var bundle = await ReadCheckedAsync(url, size, identity, CancellationToken.None).ConfigureAwait(false);
        if (_cache.Count > 32) _cache.Clear();
        _cache[cacheKey] = bundle;
        return bundle;
    }

    private async Task<VerifiedBundle> ReadCheckedAsync(Uri url, long size, (string Name, Version Version)? identity, CancellationToken ct)
    {
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        var remote = new RemoteFile(_client, url, size, HedgeDelay);
        var bundle = await ReadAsync(remote, ct).ConfigureAwait(false);
        if (identity is { } expected
            && (!string.Equals(bundle.Manifest.Identity.Name, expected.Name, StringComparison.OrdinalIgnoreCase) || bundle.Manifest.Identity.Version != expected.Version))
        {
            throw new PackageVerificationException(
                $"The bundle is {bundle.Manifest.Identity.Name} {bundle.Manifest.Identity.Version}, not the {expected.Name} {expected.Version} Windows Update offered.");
        }
        Log.Info($"Checked the table of contents of {bundle.Manifest.Identity.Name} {bundle.Manifest.Identity.Version} in {System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds:0} ms ({bundle.Requests} request{(bundle.Requests == 1 ? "" : "s")}, {bundle.BytesRead / 1024:N0} KB)");
        return bundle;
    }

    private async Task<VerifiedBundle> ReadAsync(RemoteFile remote, CancellationToken ct)
    {
        var size = remote.Length;
        if (size < 22) throw new PackageVerificationException("The bundle is too small to be one.");
        var tailStart = Math.Max(0, size - TailSize);
        var tail = await remote.ReadAsync(tailStart, (int)(size - tailStart), ct).ConfigureAwait(false);
        var end = ZipDirectory.ReadEnd(tail, tailStart, size);
        if (end.CentralDirectorySize > 16 * 1024 * 1024) throw new PackageVerificationException("The bundle's directory is unreasonably large.");
        var directory = await remote.ReadAsync(end.CentralDirectoryOffset, (int)end.CentralDirectorySize, ct).ConfigureAwait(false);
        var endRecords = await remote.ReadAsync(end.EndRecordsOffset, (int)(size - end.EndRecordsOffset), ct).ConfigureAwait(false);
        var entries = ZipDirectory.ReadEntries(directory, end).ToDictionary(e => e.Name, StringComparer.Ordinal);

        ZipEntry Entry(string name) => entries.TryGetValue(name, out var e) ? e : throw new PackageVerificationException($"The bundle has no {name}.");
        var signatureEntry = Entry(SignatureName);
        var signature = await ReadEntryAsync(remote, signatureEntry, ct).ConfigureAwait(false);
        var blockMapBytes = await ReadEntryAsync(remote, Entry(BlockMapName), ct).ConfigureAwait(false);
        var contentTypes = await ReadEntryAsync(remote, Entry(ContentTypesName), ct).ConfigureAwait(false);
        var manifestBytes = await ReadEntryAsync(remote, Entry(BundleManifestName), ct).ConfigureAwait(false);

        // The manifest names the publisher the signature must be issued to;
        // it is itself only trusted once it matches the signed block map below.
        var manifest = BundleManifest.Parse(manifestBytes);
        var digests = Verifier.Verify(signature, manifest.Identity.Publisher);
        if (!digests.Matches("AXBM", SHA256.HashData(blockMapBytes))) throw new PackageVerificationException("The bundle's block map doesn't match its signature.");
        if (!digests.Matches("AXCT", SHA256.HashData(contentTypes))) throw new PackageVerificationException("The bundle's [Content_Types].xml doesn't match its signature.");
        if (!digests.Matches("AXCD", ZipDirectory.CentralDirectoryDigest(directory, endRecords, end, signatureEntry)))
            throw new PackageVerificationException("The bundle's directory doesn't match its signature.");
        var blockMap = BlockMap.Parse(blockMapBytes);
        if (!blockMap.Files.TryGetValue(BlockMap.NameOf(BundleManifestName), out var manifestBlocks))
            throw new PackageVerificationException("The bundle's block map doesn't cover its manifest.");
        BlockMap.Verify(manifestBlocks, new MemoryStream(manifestBytes));

        return new VerifiedBundle(manifest, size, entries, remote.Requests, remote.BytesRead);
    }

    /// <summary>The packages this PC needs, or null when the whole bundle should be downloaded instead.</summary>
    public static BundleSlice? Plan(VerifiedBundle bundle, DeviceProfile device)
    {
        var selection = PackageApplicability.Select(bundle.Manifest, device);
        if (selection is null) return null;
        // The manifest writes "ChatGPT Classic_x64.msix" and the zip "ChatGPT%20Classic_x64.msix":
        // they are matched the way the block map's names are.
        var entries = new Dictionary<string, ZipEntry>(StringComparer.Ordinal);
        foreach (var e in bundle.Entries.Values)
        {
            if (!entries.TryAdd(BlockMap.NameOf(e.Name), e)) throw new PackageVerificationException($"The bundle has two files called {BlockMap.NameOf(e.Name)}.");
        }
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var parts = new List<BundlePart>();
        foreach (var package in selection.All)
        {
            // The signed manifest says where each package is; the (also signed)
            // zip directory must agree, as a stored file of exactly that size.
            var name = package.FileName.Replace('/', '\\');
            if (!entries.TryGetValue(name, out var entry)
                || entry.Method != ZipEntry.Stored || entry.Size != package.Size || package.Size <= 0
                || package.Offset <= entry.LocalHeaderOffset || package.Offset > entry.LocalHeaderOffset + 30 + 2 * 0xFFFF
                || package.Offset + package.Size > bundle.Size)
            {
                throw new PackageVerificationException($"The bundle's manifest and directory disagree about {package.FileName}.");
            }
            var fileName = name[(name.LastIndexOf('\\') + 1)..];
            if (fileName.Length == 0 || fileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || !names.Add(fileName))
                throw new PackageVerificationException($"{package.FileName} isn't a usable file name.");
            parts.Add(new BundlePart(package, fileName));
        }
        return new BundleSlice(bundle, parts[0], parts.Skip(1).ToList());
    }

    /// <summary>
    /// Checks a downloaded inner package completely: Microsoft's signature,
    /// every byte before it (AXPC), its directory (AXCD), its block map, content
    /// types and code integrity catalog against the digests the signature
    /// covers, every file against the block map with nothing left out, and its
    /// identity against the bundle's manifest. Throws <see cref="PackageVerificationException"/>.
    /// </summary>
    public void VerifyPackage(string path, BundlePackage expected, PackageIdentity bundle, CancellationToken ct = default)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1, FileOptions.RandomAccess);
        var length = file.Length;
        if (length != expected.Size) throw new PackageVerificationException($"{expected.FileName} is {length:N0} bytes instead of {expected.Size:N0}.");

        var tailStart = Math.Max(0, length - TailSize);
        var end = ZipDirectory.ReadEnd(ReadAt(file, tailStart, (int)(length - tailStart)), tailStart, length);
        var directory = ReadAt(file, end.CentralDirectoryOffset, checked((int)end.CentralDirectorySize));
        var endRecords = ReadAt(file, end.EndRecordsOffset, (int)(length - end.EndRecordsOffset));
        var entries = ZipDirectory.ReadEntries(directory, end);
        var byName = entries.ToDictionary(e => e.Name, StringComparer.Ordinal);

        ZipEntry Entry(string name) => byName.TryGetValue(name, out var e) ? e : throw new PackageVerificationException($"{expected.FileName} has no {name}.");
        var signatureEntry = Entry(SignatureName);
        // The signature is the last file, right before the directory: the AXPC
        // digest covers everything before it.
        var signatureHeader = ZipDirectory.LocalHeaderLength(
            ReadAt(file, signatureEntry.LocalHeaderOffset, (int)Math.Min(30 + 512, length - signatureEntry.LocalHeaderOffset)), signatureEntry, checkName: false);
        if (signatureEntry.LocalHeaderOffset + signatureHeader + signatureEntry.CompressedSize != end.CentralDirectoryOffset
            || entries.Any(e => e.LocalHeaderOffset > signatureEntry.LocalHeaderOffset))
        {
            throw new PackageVerificationException($"{expected.FileName} doesn't end with its signature.");
        }

        var digests = Verifier.Verify(ReadEntry(file, signatureEntry), bundle.Publisher);
        ct.ThrowIfCancellationRequested();
        if (!digests.Matches("AXCD", ZipDirectory.CentralDirectoryDigest(directory, endRecords, end, signatureEntry)))
            throw new PackageVerificationException($"{expected.FileName}'s directory doesn't match its signature.");
        if (!digests.Matches("AXPC", HashRange(file, 0, signatureEntry.LocalHeaderOffset, ct)))
            throw new PackageVerificationException($"{expected.FileName}'s contents don't match its signature.");
        var blockMapBytes = ReadEntry(file, Entry(BlockMapName));
        if (!digests.Matches("AXBM", SHA256.HashData(blockMapBytes))) throw new PackageVerificationException($"{expected.FileName}'s block map doesn't match its signature.");
        if (!digests.Matches("AXCT", SHA256.HashData(ReadEntry(file, Entry(ContentTypesName))))) throw new PackageVerificationException($"{expected.FileName}'s [Content_Types].xml doesn't match its signature.");
        if (byName.TryGetValue(CodeIntegrityName, out var codeIntegrity))
        {
            if (!digests.Matches("AXCI", SHA256.HashData(ReadEntry(file, codeIntegrity)))) throw new PackageVerificationException($"{expected.FileName}'s code integrity catalog doesn't match its signature.");
        }
        else if (digests["AXCI"] is not null)
        {
            throw new PackageVerificationException($"{expected.FileName} has lost its code integrity catalog.");
        }

        // Every file is in the block map and matches it, and the block map lists nothing more.
        var blockMap = BlockMap.Parse(blockMapBytes);
        var footprint = new HashSet<string>(StringComparer.Ordinal) { SignatureName, BlockMapName, ContentTypesName, CodeIntegrityName };
        var covered = 0;
        byte[]? appxManifest = null;
        foreach (var entry in entries)
        {
            ct.ThrowIfCancellationRequested();
            if (footprint.Contains(entry.Name)) continue;
            if (!blockMap.Files.TryGetValue(BlockMap.NameOf(entry.Name), out var blocks)) throw new PackageVerificationException($"{expected.FileName} has {entry.Name}, which its block map doesn't list.");
            if (blocks.Size != entry.Size) throw new PackageVerificationException($"{entry.Name} has another size than its block map says.");
            var header = ReadAt(file, entry.LocalHeaderOffset, (int)Math.Min(30 + 0xFFFF, length - entry.LocalHeaderOffset));
            var headerLength = ZipDirectory.LocalHeaderLength(header, entry, checkName: true);
            if (headerLength != blocks.LocalHeaderSize) throw new PackageVerificationException($"{entry.Name}'s local header isn't the size its block map says.");
            using (var content = OpenEntry(file, entry, entry.LocalHeaderOffset + headerLength))
            {
                BlockMap.Verify(blocks, content);
            }
            if (entry.Name == "AppxManifest.xml") appxManifest = ReadEntry(file, entry);
            covered++;
        }
        if (covered != blockMap.Files.Count) throw new PackageVerificationException($"{expected.FileName}'s block map lists files that aren't there.");

        // And it is the package the bundle's manifest promised for this slot.
        var identity = PackageXml.ReadPackageIdentity(appxManifest ?? throw new PackageVerificationException($"{expected.FileName} has no AppxManifest.xml."));
        if (!string.Equals(identity.Name, bundle.Name, StringComparison.Ordinal)
            || !string.Equals(identity.Publisher, bundle.Publisher, StringComparison.Ordinal)
            || identity.Version != expected.Version
            || !string.Equals(identity.Architecture, expected.Architecture, StringComparison.OrdinalIgnoreCase)
            || expected.ResourceId is not null && !string.Equals(identity.ResourceId, expected.ResourceId, StringComparison.OrdinalIgnoreCase))
        {
            throw new PackageVerificationException(
                $"{expected.FileName} is {identity.Name} {identity.Version} {identity.Architecture} {identity.ResourceId}, not what the bundle lists.");
        }
    }

    private static async Task<byte[]> ReadEntryAsync(RemoteFile remote, ZipEntry entry, CancellationToken ct)
    {
        if (entry.CompressedSize > 16 * 1024 * 1024 || entry.Size > 64 * 1024 * 1024) throw new PackageVerificationException($"The bundle's {entry.Name} is unreasonably large.");
        // Most of the time the header and data are already in the tail that was read.
        var guess = await remote.ReadAsync(entry.LocalHeaderOffset, (int)Math.Min(30 + entry.Name.Length + 256, remote.Length - entry.LocalHeaderOffset), ct).ConfigureAwait(false);
        var headerLength = ZipDirectory.LocalHeaderLength(guess, entry, checkName: true);
        var raw = await remote.ReadAsync(entry.LocalHeaderOffset + headerLength, (int)entry.CompressedSize, ct).ConfigureAwait(false);
        return Inflate(raw, entry);
    }

    private static byte[] ReadEntry(FileStream file, ZipEntry entry)
    {
        if (entry.Size > 64 * 1024 * 1024) throw new PackageVerificationException($"{entry.Name} is unreasonably large.");
        var header = ReadAt(file, entry.LocalHeaderOffset, (int)Math.Min(30 + 0xFFFF * 2, file.Length - entry.LocalHeaderOffset));
        var headerLength = ZipDirectory.LocalHeaderLength(header, entry, checkName: true);
        return Inflate(ReadAt(file, entry.LocalHeaderOffset + headerLength, checked((int)entry.CompressedSize)), entry);
    }

    private static byte[] Inflate(byte[] raw, ZipEntry entry)
    {
        if (entry.Method == ZipEntry.Stored) return raw;
        using var inflater = new DeflateStream(new MemoryStream(raw), CompressionMode.Decompress);
        var output = new MemoryStream((int)Math.Min(entry.Size, 64 * 1024 * 1024));
        var buffer = new byte[81920];
        int read;
        while ((read = inflater.Read(buffer, 0, buffer.Length)) > 0)
        {
            if (output.Length + read > entry.Size) throw new PackageVerificationException($"{entry.Name} inflates to more than its size.");
            output.Write(buffer, 0, read);
        }
        if (output.Length != entry.Size) throw new PackageVerificationException($"{entry.Name} has the wrong size.");
        return output.ToArray();
    }

    /// <summary>An entry's uncompressed content, read straight from the file.</summary>
    private static Stream OpenEntry(FileStream file, ZipEntry entry, long dataStart)
    {
        if (dataStart + entry.CompressedSize > file.Length) throw new PackageVerificationException($"{entry.Name} runs past the end of the package.");
        var slice = new SliceStream(file, dataStart, entry.CompressedSize);
        return entry.Method == ZipEntry.Stored ? slice : new DeflateStream(slice, CompressionMode.Decompress);
    }

    private static byte[] ReadAt(FileStream file, long offset, int count)
    {
        if (offset < 0 || count < 0 || offset + count > file.Length) throw new PackageVerificationException("The package is cut short.");
        var buffer = new byte[count];
        RandomAccess.Read(file.SafeFileHandle, buffer, offset);
        return buffer;
    }

    private static byte[] HashRange(FileStream file, long offset, long count, CancellationToken ct)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[1024 * 1024];
        while (count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var read = RandomAccess.Read(file.SafeFileHandle, buffer.AsSpan(0, (int)Math.Min(buffer.Length, count)), offset);
            if (read <= 0) throw new PackageVerificationException("The package is cut short.");
            hash.AppendData(buffer, 0, read);
            offset += read;
            count -= read;
        }
        return hash.GetHashAndReset();
    }

    public void Dispose() => _client.Dispose();

    /// <summary>A read-only window onto part of a file.</summary>
    private sealed class SliceStream(FileStream file, long start, long length) : Stream
    {
        private long _position;
        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
        public override int Read(Span<byte> buffer)
        {
            var want = (int)Math.Min(buffer.Length, length - _position);
            if (want <= 0) return 0;
            var read = RandomAccess.Read(file.SafeFileHandle, buffer[..want], start + _position);
            _position += read;
            return read;
        }
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => length;
        public override long Position { get => _position; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    /// <summary>A remote file read by byte ranges, keeping what it already fetched.</summary>
    private sealed class RemoteFile(HttpClient client, Uri url, long length, TimeSpan hedgeDelay)
    {
        private readonly List<(long Offset, byte[] Data)> _chunks = [];
        public long Length => length;
        public int Requests { get; private set; }
        public long BytesRead { get; private set; }

        public async Task<byte[]> ReadAsync(long offset, int count, CancellationToken ct)
        {
            if (offset < 0 || count < 0 || offset + count > length) throw new PackageVerificationException("The bundle's directory points outside the file.");
            if (count == 0) return [];
            foreach (var (start, data) in _chunks)
            {
                if (offset >= start && offset + count <= start + data.Length) return data.AsSpan((int)(offset - start), count).ToArray();
            }
            var fetched = await FetchAsync(offset, count, ct).ConfigureAwait(false);
            _chunks.Add((offset, fetched));
            return fetched;
        }

        private async Task<byte[]> FetchAsync(long offset, int count, CancellationToken ct)
        {
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    var data = await FetchHedgedAsync(offset, count, ct).ConfigureAwait(false);
                    Requests++;
                    BytesRead += count;
                    return data;
                }
                catch (Exception ex) when (attempt < 3 && !ct.IsCancellationRequested && ex is HttpRequestException or IOException or TaskCanceledException)
                {
                    await Task.Delay(300 * attempt, ct).ConfigureAwait(false);
                }
            }
        }

        /// <summary>
        /// One range, read whole. When it hasn't come after the hedge delay (a
        /// slow server, a lost connection attempt), a second request races it;
        /// the first complete, correct answer is kept and the other called off.
        /// </summary>
        private async Task<byte[]> FetchHedgedAsync(long offset, int count, CancellationToken ct)
        {
            using var race = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var attempts = new List<Task<byte[]>> { FetchOnceAsync(offset, count, race.Token) };
            try
            {
                using (var wait = CancellationTokenSource.CreateLinkedTokenSource(ct))
                {
                    if (await Task.WhenAny(attempts[0], Task.Delay(hedgeDelay, wait.Token)).ConfigureAwait(false) != attempts[0])
                    {
                        ct.ThrowIfCancellationRequested();
                        Log.Info($"Bundle table of contents: no answer after {hedgeDelay.TotalSeconds:0.#} s, racing a second request for the same bytes");
                        attempts.Add(FetchOnceAsync(offset, count, race.Token));
                    }
                    await wait.CancelAsync().ConfigureAwait(false);
                }
                while (true)
                {
                    var done = await Task.WhenAny(attempts).ConfigureAwait(false);
                    // The quicker one failed: the other may still come through.
                    if (done.IsCompletedSuccessfully || attempts.Count == 1) return await done.ConfigureAwait(false);
                    attempts.Remove(done);
                    _ = done.Exception;
                }
            }
            finally
            {
                await race.CancelAsync().ConfigureAwait(false);
                foreach (var attempt in attempts)
                    _ = attempt.ContinueWith(static t => _ = t.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
            }
        }

        private async Task<byte[]> FetchOnceAsync(long offset, int count, CancellationToken ct)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Range = new RangeHeaderValue(offset, offset + count - 1);
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (response.StatusCode != HttpStatusCode.PartialContent)
                throw new NotSupportedException($"The download server answered a range request with HTTP {(int)response.StatusCode}.");
            var range = response.Content.Headers.ContentRange;
            if (range?.From != offset || range.To != offset + count - 1 || range.Length is { } total && total != length)
                throw new PackageVerificationException("The download server sent another part of the file than asked, or another file.");
            var data = new byte[count];
            try
            {
                await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                await stream.ReadExactlyAsync(data, ct).ConfigureAwait(false);
                if (stream.ReadByte() >= 0) throw new PackageVerificationException("The download server sent more than asked.");
            }
            catch (ObjectDisposedException ex)
            {
                // SocketsHttpHandler tore the connection down under the read (a timeout firing
                // just as the bytes came): a dropped connection, which FetchAsync asks for again.
                // Torn down because the caller gave up, it stays a cancellation.
                ct.ThrowIfCancellationRequested();
                throw new IOException("The connection was closed.", ex);
            }
            return data;
        }
    }
}
