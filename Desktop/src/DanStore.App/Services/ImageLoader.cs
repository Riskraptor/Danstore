using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using DanStore.Core;

namespace DanStore.App.Services;

/// <summary>
/// Loads app icons, screenshots and banners: asks the Store's image server
/// for the size actually shown, in real pixels at the window's scaling (a
/// 64px icon on a 150% screen downloads and decodes 96 pixels, not a 620px
/// tile), keeps them on disk for the next launch and decoded in memory for
/// this one, and never loads the same image twice at once. Reading,
/// downloading and decoding all happen off the UI thread.
/// </summary>
public sealed class ImageLoader
{
    private readonly string _cacheDir;
    private readonly HttpClient _http;
    private readonly SemaphoreSlim _gate = new(8);
    private readonly ConcurrentDictionary<string, Task<Bitmap?>> _inFlight = new();
    private readonly LinkedList<(string Key, Bitmap Bitmap)> _lru = new();
    private readonly Dictionary<string, LinkedListNode<(string Key, Bitmap Bitmap)>> _memory = new();
    private readonly ConcurrentDictionary<string, Bitmap> _icons = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, byte> _gone = new();
    private readonly ConcurrentDictionary<string, byte> _noted = new();
    private long _memoryBytes;
    private const int IconCapacity = 600;
    private double _scale = 1;

    /// <summary>
    /// How long to wait before asking again for a picture whose request was
    /// dropped on the way or that the server couldn't serve just then: one
    /// wait per extra try. Without them one lost request left a screenshot
    /// blank for as long as the page was open.
    /// </summary>
    public IReadOnlyList<TimeSpan> Retries { get; set; } = [TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(4)];

    /// <summary>
    /// How much memory the decoded pictures kept for this run may take, in bytes (four per
    /// pixel): about 150 MB. Counted by size, not number, so a few big pictures can't take
    /// hundreds of MB; the least recently shown go first.
    /// </summary>
    public long MemoryLimit { get; set; } = 150L * 1024 * 1024;

    /// <summary>The bytes the decoded pictures kept for this run take now.</summary>
    public long MemoryUsed
    {
        get
        {
            lock (_lru) return _memoryBytes;
        }
    }

    /// <param name="handler">For tests: a pretend server. Otherwise DanStore's own connections.</param>
    public ImageLoader(string cacheDir, HttpMessageHandler? handler = null)
    {
        _cacheDir = cacheDir;
        Directory.CreateDirectory(cacheDir);
        _http = new HttpClient(handler ?? Core.Store.StoreHttp.CreateHandler()) { Timeout = TimeSpan.FromSeconds(25) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd($"DanStore/{AppInfo.Version}");
    }

    /// <summary>
    /// The window's render scaling (1.5 on a 150% screen), rounded up to a
    /// quarter step, so moving between screens doesn't refetch everything
    /// for a few percent.
    /// </summary>
    public double Scale
    {
        get => _scale;
        set => _scale = QuantizeScale(value);
    }

    public static double QuantizeScale(double scale) =>
        double.IsFinite(scale) && scale > 0 ? Math.Clamp(Math.Ceiling(scale * 4 - 0.01) / 4, 1, 3) : 1;

    /// <summary>Follows <paramref name="window"/>'s scaling, including moves between screens.</summary>
    public void Follow(TopLevel window)
    {
        Scale = window.RenderScaling;
        window.ScalingChanged += (_, _) => Scale = window.RenderScaling;
    }

    /// <summary>Real pixels for <paramref name="width"/> layout pixels at the current scaling.</summary>
    public int PixelWidth(int width) => PixelWidth(width, Scale);

    public static int PixelWidth(int width, double scale) => Math.Clamp((int)Math.Ceiling(Math.Max(1, width) * scale), 16, 2400);

    /// <summary>
    /// Real pixels for <paramref name="width"/> layout pixels, and never more than the picture
    /// has (<paramref name="listedWidth"/>, the width the Store lists for it; 0 when unknown):
    /// a picture shown bigger than it is gets enlarged on screen, not decoded bigger.
    /// </summary>
    public int PixelsFor(int width, int listedWidth) => listedWidth > 0 ? Math.Min(PixelWidth(width), Math.Max(listedWidth, 1)) : PixelWidth(width);

    public Bitmap? TryGetCached(string source, int width, int listedWidth = 0)
    {
        lock (_lru)
        {
            if (!_memory.TryGetValue(Key(source, PixelsFor(width, listedWidth)), out var node)) return null;
            _lru.Remove(node);
            _lru.AddFirst(node);
            return node.Value.Bitmap;
        }
    }

    /// <summary>A product's icon already shown at this size, whichever address it came from.</summary>
    public Bitmap? KnownIcon(string? productId, int width) =>
        productId is { Length: > 0 } && _icons.TryGetValue(IconKey(productId, PixelWidth(width)), out var bitmap) ? bitmap : null;

    public void RememberIcon(string? productId, int width, Bitmap bitmap)
    {
        if (productId is not { Length: > 0 }) return;
        if (_icons.Count >= IconCapacity) _icons.Clear();
        _icons[IconKey(productId, PixelWidth(width))] = bitmap;
    }

    /// <param name="listedWidth">The picture's own width as the Store lists it (0 when unknown): it is never asked for, nor decoded, wider.</param>
    public Task<Bitmap?> LoadAsync(string source, int width, int listedWidth = 0)
    {
        var pixels = PixelsFor(width, listedWidth);
        var key = Key(source, pixels);
        lock (_lru)
        {
            if (_memory.TryGetValue(key, out var node)) return Task.FromResult<Bitmap?>(node.Value.Bitmap);
        }
        var load = _inFlight.GetOrAdd(key, _ => LoadCoreAsync(source, pixels, listedWidth, key));
        // One that was over at once (read from disk, or failed straight away) finished before
        // it was added, so its own clean-up missed it: it mustn't stay "in flight", or the
        // picture is never asked for again this run.
        if (load.IsCompleted) _inFlight.TryRemove(new KeyValuePair<string, Task<Bitmap?>>(key, load));
        return load;
    }

    private async Task<Bitmap?> LoadCoreAsync(string source, int pixels, int listedWidth, string key)
    {
        try
        {
            return await WithRetriesAsync(source, () => LoadOnceAsync(source, pixels, listedWidth, key)).ConfigureAwait(false);
        }
        finally
        {
            _inFlight.TryRemove(key, out _);
        }
    }

    /// <summary>
    /// The picture decoded to fit a box of <paramref name="boxWidth"/> by <paramref name="boxHeight"/>
    /// layout pixels at the current scaling, and never bigger than the picture is: for the picture
    /// viewer, which shows one picture large. It's the caller's: it isn't kept with the others, so
    /// the caller lets it go (disposes it) when it's no longer shown.
    /// </summary>
    /// <param name="listedWidth">The picture's size as the Store lists it (0 when it doesn't): with it, the server makes just that size.</param>
    public Task<Bitmap?> LoadToFitAsync(string source, double boxWidth, double boxHeight, int listedWidth = 0, int listedHeight = 0)
    {
        var maxWidth = PixelWidth((int)Math.Ceiling(boxWidth));
        var maxHeight = Math.Clamp((int)Math.Ceiling(Math.Max(1, boxHeight) * Scale), 16, 4800);
        var asked = listedWidth > 0 && listedHeight > 0 ? FitWidth(listedWidth, listedHeight, maxWidth, maxHeight) : maxWidth;
        return WithRetriesAsync(source, async () =>
        {
            var bytes = await FetchAsync(source, asked, listedWidth).ConfigureAwait(false);
            return bytes is null ? null : await Task.Run(() => DecodeToFit(bytes, asked, maxWidth, maxHeight)).ConfigureAwait(false);
        });
    }

    /// <summary>The width a picture of <paramref name="width"/> by <paramref name="height"/> is shown at in a box, never above its own.</summary>
    internal static int FitWidth(int width, int height, int boxWidth, int boxHeight) =>
        Math.Max(1, Math.Min(width, (int)Math.Floor(width * Math.Min((double)boxWidth / width, (double)boxHeight / height))));

    /// <summary>
    /// Whether the last try for this picture got a definite "no": the server has no such
    /// picture (a 4xx, after the original address too), the file isn't there, or it isn't a
    /// picture. Not when the connection failed: that may work later.
    /// </summary>
    public bool IsGone(string source) => _gone.ContainsKey(source);

    /// <summary>
    /// Where a picture that didn't load is said, once a run for each (<see cref="NoteFailure"/>):
    /// the log. Tests listen here instead.
    /// </summary>
    internal Action<string> Note { get; set; } = Log.Info;

    /// <summary>Where a picture that failed in a way nobody expected is said, once a run for each: the log, as a warning.</summary>
    internal Action<string> Warn { get; set; } = Log.Warn;

    /// <summary>
    /// Says that a picture didn't load and why, with the server it came from: enough to tell a
    /// blocked or failing picture server from a dropped connection. Once a run for each
    /// picture, so an icon that scrolls past a hundred times is one line.
    /// </summary>
    private void NoteFailure(string source, string why)
    {
        if (_noted.TryAdd(source, 0)) Note($"A picture from {Origin(source)} didn't load: {why}");
    }

    /// <summary>The server a picture comes from ("store-images.s-microsoft.com"), or "this PC" for a file on it.</summary>
    internal static string Origin(string source) =>
        IsWeb(source) && Uri.TryCreate(source, UriKind.Absolute, out var uri) ? uri.Host : "this PC";

    private static string Why(string source, Exception ex) => ex switch
    {
        HttpRequestException { StatusCode: { } status } => $"the server answered {(int)status}",
        TaskCanceledException => "no answer in time",
        // A file's error names its path, which can name the person (C:\Users\…): its kind and code only.
        _ when !IsWeb(source) => $"{ex.GetType().Name} (0x{ex.HResult:X8})",
        _ => Log.Causes(ex),
    };

    /// <summary>One try, and more after a dropped request or a busy server (<see cref="Retries"/>).</summary>
    private async Task<Bitmap?> WithRetriesAsync(string source, Func<Task<Bitmap?>> load)
    {
        try
        {
            for (var attempt = 0; ; attempt++)
            {
                try
                {
                    var bitmap = await load().ConfigureAwait(false);
                    if (bitmap is null)
                    {
                        _gone[source] = 0;
                        NoteFailure(source, IsWeb(source) ? "the server has no such picture" : "the file isn't there");
                    }
                    else _gone.TryRemove(source, out _);
                    return bitmap;
                }
                catch (Exception ex) when (attempt < Retries.Count && WorthAnotherTry(ex))
                {
                    // Waits without holding one of the eight places other pictures need.
                    await Task.Delay(Retries[attempt]).ConfigureAwait(false);
                }
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException)
        {
            // No answer, or not just now: it may work later.
            NoteFailure(source, Why(source, ex));
            return null;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or NotSupportedException)
        {
            _gone[source] = 0;
            NoteFailure(source, $"it isn't a picture DanStore can show ({ex.GetType().Name})");
            return null;
        }
        catch (Exception ex)
        {
            // A corrupt image must never take the app down.
            if (_noted.TryAdd(source, 0)) Warn($"A picture from {Origin(source)} didn't load: {Why(source, ex)}");
            _gone[source] = 0;
            return null;
        }
    }

    /// <summary>
    /// A request that got no answer (dropped, or no answer in time), or an
    /// answer that says "not just now": busy, or a server error.
    /// </summary>
    internal static bool WorthAnotherTry(Exception ex) => ex switch
    {
        HttpRequestException { StatusCode: null } => true,
        HttpRequestException { StatusCode: { } status } => IsBriefTrouble(status),
        TaskCanceledException => true, // the 25-second limit: nothing else cancels a picture
        _ => false,
    };

    private static bool IsBriefTrouble(System.Net.HttpStatusCode status) =>
        status is System.Net.HttpStatusCode.RequestTimeout or System.Net.HttpStatusCode.TooManyRequests || (int)status >= 500;

    private async Task<Bitmap?> LoadOnceAsync(string source, int pixels, int listedWidth, string key)
    {
        var bytes = await FetchAsync(source, pixels, listedWidth).ConfigureAwait(false);
        if (bytes is null) return null;
        var bitmap = await Task.Run(() => Decode(bytes, pixels)).ConfigureAwait(false);
        lock (_lru)
        {
            if (_memory.Remove(key, out var old))
            {
                _lru.Remove(old);
                _memoryBytes -= SizeOf(old.Value.Bitmap);
            }
            _memory[key] = _lru.AddFirst((key, bitmap));
            _memoryBytes += SizeOf(bitmap);
            // The least recently shown go first, but never the one just decoded.
            while (_memoryBytes > MemoryLimit && _lru.Count > 1)
            {
                var last = _lru.Last!;
                _lru.RemoveLast();
                _memory.Remove(last.Value.Key);
                _memoryBytes -= SizeOf(last.Value.Bitmap);
            }
        }
        return bitmap;
    }

    private static long SizeOf(Bitmap bitmap) => (long)bitmap.PixelSize.Width * bitmap.PixelSize.Height * 4;

    /// <summary>The picture's bytes: on this PC already, or downloaded (and kept on disk for the next launch).</summary>
    private async Task<byte[]?> FetchAsync(string source, int pixels, int listedWidth)
    {
        // On this PC already (kept from an earlier visit, or a local file): no
        // download, so no waiting for one of the eight places downloads take.
        var bytes = await ReadSavedAsync(source, pixels, listedWidth).ConfigureAwait(false);
        if (bytes is not null || !IsWeb(source)) return bytes;
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            return await DownloadAsync(source, pixels, listedWidth).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Decodes to <paramref name="pixels"/> wide, or the picture's own width if that's less: never enlarged in memory.</summary>
    private static Bitmap Decode(byte[] bytes, int pixels)
    {
        if (OwnSize(bytes).Width is > 0 and var own && own < pixels) pixels = own;
        using var stream = new MemoryStream(bytes);
        return Bitmap.DecodeToWidth(stream, pixels, BitmapInterpolationMode.HighQuality);
    }

    /// <summary>Decodes to fit <paramref name="maxWidth"/> by <paramref name="maxHeight"/> real pixels, never above the picture's own size.</summary>
    private static Bitmap DecodeToFit(byte[] bytes, int asked, int maxWidth, int maxHeight)
    {
        var (width, height) = OwnSize(bytes);
        var pixels = width > 0 && height > 0 ? FitWidth(width, height, maxWidth, maxHeight) : asked;
        using var stream = new MemoryStream(bytes);
        return Bitmap.DecodeToWidth(stream, pixels, BitmapInterpolationMode.HighQuality);
    }

    /// <summary>The size a PNG or JPEG says it has in its header; (0, 0) for anything else.</summary>
    internal static (int Width, int Height) OwnSize(ReadOnlySpan<byte> bytes)
    {
        // PNG: the signature, then the IHDR chunk with the width and height first.
        if (bytes.Length >= 24 && bytes[0] == 0x89 && bytes[1] == (byte)'P' && bytes[2] == (byte)'N' && bytes[3] == (byte)'G')
            return (System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(bytes[16..]), System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(bytes[20..]));
        // JPEG: the segments, up to the frame header (SOF0 to SOF15, but not DHT, JPG or DAC).
        if (bytes.Length < 4 || bytes[0] != 0xFF || bytes[1] != 0xD8) return (0, 0);
        for (var i = 2; i + 9 < bytes.Length;)
        {
            if (bytes[i] != 0xFF) return (0, 0);
            var marker = bytes[i + 1];
            if (marker == 0xFF)
            {
                i++;
                continue;
            }
            if (marker is >= 0xC0 and <= 0xCF and not 0xC4 and not 0xC8 and not 0xCC)
                return (System.Buffers.Binary.BinaryPrimitives.ReadUInt16BigEndian(bytes[(i + 7)..]), System.Buffers.Binary.BinaryPrimitives.ReadUInt16BigEndian(bytes[(i + 5)..]));
            if (marker is 0x01 or (>= 0xD0 and <= 0xD9))
            {
                i += 2;
                continue;
            }
            i += 2 + System.Buffers.Binary.BinaryPrimitives.ReadUInt16BigEndian(bytes[(i + 2)..]);
        }
        return (0, 0);
    }

    internal static bool IsWeb(string source) => source.StartsWith("http", StringComparison.OrdinalIgnoreCase);

    /// <summary>The picture's bytes if they are on this PC: a local file, or kept on disk from an earlier download.</summary>
    private async Task<byte[]?> ReadSavedAsync(string source, int pixels, int listedWidth)
    {
        if (!IsWeb(source))
        {
            var path = source.StartsWith("file:", StringComparison.OrdinalIgnoreCase) ? new Uri(source).LocalPath : source;
            return File.Exists(path) ? await File.ReadAllBytesAsync(path).ConfigureAwait(false) : null;
        }
        var file = CacheFile(Sized(source, pixels, listedWidth));
        if (!File.Exists(file)) return null;
        try
        {
            return await File.ReadAllBytesAsync(file).ConfigureAwait(false);
        }
        catch (IOException)
        {
            return null;
        }
    }

    private async Task<byte[]?> DownloadAsync(string source, int pixels, int listedWidth)
    {
        // Saved while this one waited for its place (the same picture at another size).
        if (await ReadSavedAsync(source, pixels, listedWidth).ConfigureAwait(false) is { } saved) return saved;
        var url = Sized(source, pixels, listedWidth);
        var file = CacheFile(url);
        var bytes = await GetAsync(url).ConfigureAwait(false);
        // The server wouldn't make that size (it refuses to enlarge a small picture much):
        // the picture as it is, which the screen then scales.
        if (bytes is null && url != source) bytes = await GetAsync(source).ConfigureAwait(false);
        if (bytes is null) return null;
        try
        {
            var tmp = file + "." + Environment.CurrentManagedThreadId + ".tmp";
            await File.WriteAllBytesAsync(tmp, bytes).ConfigureAwait(false);
            File.Move(tmp, file, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return bytes;
    }

    /// <summary>The bytes at <paramref name="url"/>; null when the server says it has none to give (a 4xx).</summary>
    private async Task<byte[]?> GetAsync(string url)
    {
        using var response = await _http.GetAsync(url).ConfigureAwait(false);
        if (IsBriefTrouble(response.StatusCode)) throw new HttpRequestException($"The picture server answered {(int)response.StatusCode}", null, response.StatusCode);
        if (!response.IsSuccessStatusCode) return null;
        return await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// The Store's image server resizes on request: ask for the real pixels shown. Never
    /// wider than the picture itself (<paramref name="listedWidth"/>, when the listing gives
    /// it): then the picture as it is. The server refuses to enlarge past about eight
    /// times, and enlarging only makes the download bigger.
    /// </summary>
    public static string Sized(string url, int pixels, int listedWidth = 0)
    {
        if (!url.Contains("store-images.s-microsoft.com", StringComparison.OrdinalIgnoreCase) || url.Contains('?')) return url;
        var asked = Math.Clamp(pixels, 32, 2400);
        if (listedWidth > 0 && asked >= listedWidth) return url;
        return $"{url}?w={asked}&mode=scale&q=90";
    }

    /// <summary>Where the image at <paramref name="url"/> is kept on disk between launches.</summary>
    internal string CacheFile(string url) => Path.Combine(_cacheDir, Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(url)))[..24] + ".img");

    private static string Key(string source, int pixels) => pixels + "|" + source;

    private static string IconKey(string productId, int pixels) => pixels + "|" + productId;

    /// <summary>Deletes every cached image file; returns the bytes freed.</summary>
    public long ClearDiskCache()
    {
        long freed = 0;
        try
        {
            foreach (var file in Directory.EnumerateFiles(_cacheDir, "*.img"))
            {
                try
                {
                    var size = new FileInfo(file).Length;
                    File.Delete(file);
                    freed += size;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return freed;
    }

    /// <summary>Removes cached images older than a month.</summary>
    public void Trim()
    {
        try
        {
            var cutoff = DateTime.UtcNow.AddDays(-30);
            foreach (var file in Directory.EnumerateFiles(_cacheDir, "*.img"))
            {
                if (File.GetLastAccessTimeUtc(file) < cutoff && File.GetLastWriteTimeUtc(file) < cutoff) File.Delete(file);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}

/// <summary>Where an <see cref="Img"/> image is: nothing to show, on its way, shown, or failed.</summary>
public enum ImageState { Empty, Loading, Loaded, Failed }

/// <summary>
/// <c>&lt;Image svc:Img.Url="{Binding IconUrl}" svc:Img.DecodeWidth="64" /&gt;</c>:
/// loads the image in the background and fades it in (150 ms; at once when
/// it was already in memory, or when Windows asks for less motion).
/// <see cref="StateProperty"/> says where it is, so a placeholder can stand in.
/// </summary>
public static class Img
{
    public static readonly AttachedProperty<string?> UrlProperty = AvaloniaProperty.RegisterAttached<Image, string?>("Url", typeof(Img));
    public static readonly AttachedProperty<int> DecodeWidthProperty = AvaloniaProperty.RegisterAttached<Image, int>("DecodeWidth", typeof(Img), 96);

    /// <summary>The picture's own width as the Store lists it (0 when unknown): never asked for, nor decoded, wider.</summary>
    public static readonly AttachedProperty<int> ListedWidthProperty = AvaloniaProperty.RegisterAttached<Image, int>("ListedWidth", typeof(Img));

    /// <summary>The product the image is the icon of: its icon, once seen, shows at once everywhere.</summary>
    public static readonly AttachedProperty<string?> IconOfProperty = AvaloniaProperty.RegisterAttached<Image, string?>("IconOf", typeof(Img));

    public static readonly AttachedProperty<ImageState> StateProperty = AvaloniaProperty.RegisterAttached<Image, ImageState>("State", typeof(Img));

    public static readonly TimeSpan FadeDuration = TimeSpan.FromMilliseconds(150);

    static Img()
    {
        UrlProperty.Changed.AddClassHandler<Image>((image, e) => _ = LoadAsync(image, e.NewValue as string));
    }

    public static string? GetUrl(Image image) => image.GetValue(UrlProperty);
    public static void SetUrl(Image image, string? value) => image.SetValue(UrlProperty, value);
    public static int GetDecodeWidth(Image image) => image.GetValue(DecodeWidthProperty);
    public static void SetDecodeWidth(Image image, int value) => image.SetValue(DecodeWidthProperty, value);
    public static int GetListedWidth(Image image) => image.GetValue(ListedWidthProperty);
    public static void SetListedWidth(Image image, int value) => image.SetValue(ListedWidthProperty, value);
    public static string? GetIconOf(Image image) => image.GetValue(IconOfProperty);
    public static void SetIconOf(Image image, string? value) => image.SetValue(IconOfProperty, value);
    public static ImageState GetState(Image image) => image.GetValue(StateProperty);

    private static async Task LoadAsync(Image image, string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            Show(image, null, ImageState.Empty, fade: false);
            return;
        }
        var width = GetDecodeWidth(image);
        var listed = GetListedWidth(image);
        var loader = AppServices.Current.Images;
        var product = GetIconOf(image);
        if ((loader.KnownIcon(product, width) ?? loader.TryGetCached(url, width, listed)) is { } cached)
        {
            Show(image, cached, ImageState.Loaded, fade: false);
            return;
        }
        Show(image, null, ImageState.Loading, fade: false);
        var bitmap = await loader.LoadAsync(url, width, listed);
        if (GetUrl(image) != url) return;
        // The Store's picture is the product's icon everywhere; an installed app's own logo
        // file, shown where there's one, stays where it was asked for.
        if (bitmap is not null && ImageLoader.IsWeb(url)) loader.RememberIcon(product, width, bitmap);
        Show(image, bitmap, bitmap is null ? ImageState.Failed : ImageState.Loaded, fade: bitmap is not null);
    }

    /// <summary>
    /// Asks again for a picture that didn't come (no connection just then): setting the same
    /// address again does nothing by itself. Not for one the server said it doesn't have, nor
    /// one that is loading or showing.
    /// </summary>
    public static void Reload(Image image)
    {
        if (GetState(image) != ImageState.Failed || GetUrl(image) is not { } url || AppServices.Current.Images.IsGone(url)) return;
        _ = LoadAsync(image, url);
    }

    private static void Show(Image image, Bitmap? bitmap, ImageState state, bool fade)
    {
        // Hiding, or showing something already in memory, happens at once; only a new arrival fades in.
        image.Transitions = fade && !Motion.IsReduced
            ? [new DoubleTransition { Property = Visual.OpacityProperty, Duration = FadeDuration }]
            : null;
        image.Source = bitmap;
        image.Opacity = bitmap is null ? 0 : 1;
        image.SetValue(StateProperty, state);
    }
}
