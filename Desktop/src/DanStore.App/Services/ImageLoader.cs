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
    private const int MemoryCapacity = 360;
    private const int IconCapacity = 600;
    private double _scale = 1;

    /// <summary>
    /// How long to wait before asking again for a picture whose request was
    /// dropped on the way or that the server couldn't serve just then: one
    /// wait per extra try. Without them one lost request left a screenshot
    /// blank for as long as the page was open.
    /// </summary>
    public IReadOnlyList<TimeSpan> Retries { get; set; } = [TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(4)];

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

    public Bitmap? TryGetCached(string source, int width)
    {
        lock (_lru)
        {
            if (!_memory.TryGetValue(Key(source, PixelWidth(width)), out var node)) return null;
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

    public Task<Bitmap?> LoadAsync(string source, int width)
    {
        var pixels = PixelWidth(width);
        var key = Key(source, pixels);
        lock (_lru)
        {
            if (_memory.TryGetValue(key, out var node)) return Task.FromResult<Bitmap?>(node.Value.Bitmap);
        }
        return _inFlight.GetOrAdd(key, _ => LoadCoreAsync(source, pixels, key));
    }

    private async Task<Bitmap?> LoadCoreAsync(string source, int pixels, string key)
    {
        try
        {
            for (var attempt = 0; ; attempt++)
            {
                try
                {
                    return await LoadOnceAsync(source, pixels, key).ConfigureAwait(false);
                }
                catch (Exception ex) when (attempt < Retries.Count && WorthAnotherTry(ex))
                {
                    // Waits without holding one of the eight places other pictures need.
                    await Task.Delay(Retries[attempt]).ConfigureAwait(false);
                }
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException or ArgumentException or InvalidOperationException or NotSupportedException)
        {
            return null;
        }
        catch (Exception ex)
        {
            // A corrupt image must never take the app down.
            Log.Warn($"Image {source} failed: {ex.Message}");
            return null;
        }
        finally
        {
            _inFlight.TryRemove(key, out _);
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

    private async Task<Bitmap?> LoadOnceAsync(string source, int pixels, string key)
    {
        // On this PC already (kept from an earlier visit, or a local file): no
        // download, so no waiting for one of the eight places downloads take.
        var bytes = await ReadSavedAsync(source, pixels).ConfigureAwait(false);
        if (bytes is null && IsWeb(source))
        {
            await _gate.WaitAsync().ConfigureAwait(false);
            try
            {
                bytes = await DownloadAsync(source, pixels).ConfigureAwait(false);
            }
            finally
            {
                _gate.Release();
            }
        }
        if (bytes is null) return null;
        var bitmap = await Task.Run(() =>
        {
            using var stream = new MemoryStream(bytes);
            return Bitmap.DecodeToWidth(stream, pixels, BitmapInterpolationMode.HighQuality);
        }).ConfigureAwait(false);
        lock (_lru)
        {
            var node = _lru.AddFirst((key, bitmap));
            _memory[key] = node;
            while (_lru.Count > MemoryCapacity)
            {
                var last = _lru.Last!;
                _lru.RemoveLast();
                _memory.Remove(last.Value.Key);
            }
        }
        return bitmap;
    }

    private static bool IsWeb(string source) => source.StartsWith("http", StringComparison.OrdinalIgnoreCase);

    /// <summary>The picture's bytes if they are on this PC: a local file, or kept on disk from an earlier download.</summary>
    private async Task<byte[]?> ReadSavedAsync(string source, int pixels)
    {
        if (!IsWeb(source))
        {
            var path = source.StartsWith("file:", StringComparison.OrdinalIgnoreCase) ? new Uri(source).LocalPath : source;
            return File.Exists(path) ? await File.ReadAllBytesAsync(path).ConfigureAwait(false) : null;
        }
        var file = CacheFile(Sized(source, pixels));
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

    private async Task<byte[]?> DownloadAsync(string source, int pixels)
    {
        // Saved while this one waited for its place (the same picture at another size).
        if (await ReadSavedAsync(source, pixels).ConfigureAwait(false) is { } saved) return saved;
        var url = Sized(source, pixels);
        var file = CacheFile(url);
        using var response = await _http.GetAsync(url).ConfigureAwait(false);
        if (IsBriefTrouble(response.StatusCode)) throw new HttpRequestException($"The picture server answered {(int)response.StatusCode}", null, response.StatusCode);
        if (!response.IsSuccessStatusCode) return null;
        var bytes = await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
        try
        {
            var tmp = file + "." + Environment.CurrentManagedThreadId + ".tmp";
            await File.WriteAllBytesAsync(tmp, bytes).ConfigureAwait(false);
            File.Move(tmp, file, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return bytes;
    }

    /// <summary>The Store's image server resizes on request: ask for the real pixels shown.</summary>
    public static string Sized(string url, int pixels)
    {
        if (!url.Contains("store-images.s-microsoft.com", StringComparison.OrdinalIgnoreCase) || url.Contains('?')) return url;
        return $"{url}?w={Math.Clamp(pixels, 32, 2400)}&mode=scale&q=90";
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
        var loader = AppServices.Current.Images;
        var product = GetIconOf(image);
        if ((loader.KnownIcon(product, width) ?? loader.TryGetCached(url, width)) is { } cached)
        {
            Show(image, cached, ImageState.Loaded, fade: false);
            return;
        }
        Show(image, null, ImageState.Loading, fade: false);
        var bitmap = await loader.LoadAsync(url, width);
        if (GetUrl(image) != url) return;
        if (bitmap is not null) loader.RememberIcon(product, width, bitmap);
        Show(image, bitmap, bitmap is null ? ImageState.Failed : ImageState.Loaded, fade: bitmap is not null);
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
