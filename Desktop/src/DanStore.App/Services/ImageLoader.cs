using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using DanStore.Core;

namespace DanStore.App.Services;

/// <summary>
/// Loads app icons, screenshots and banners: asks the Store's image server
/// for the size actually shown (a 64px icon doesn't download a 620px tile),
/// keeps them on disk for the next launch and decoded in memory for this
/// one, and never loads the same image twice at once.
/// </summary>
public sealed class ImageLoader
{
    private readonly string _cacheDir;
    private readonly HttpClient _http;
    private readonly SemaphoreSlim _gate = new(8);
    private readonly ConcurrentDictionary<string, Task<Bitmap?>> _inFlight = new();
    private readonly LinkedList<(string Key, Bitmap Bitmap)> _lru = new();
    private readonly Dictionary<string, LinkedListNode<(string Key, Bitmap Bitmap)>> _memory = new();
    private const int MemoryCapacity = 360;

    public ImageLoader(string cacheDir)
    {
        _cacheDir = cacheDir;
        Directory.CreateDirectory(cacheDir);
        _http = new HttpClient(Core.Store.StoreHttp.CreateHandler()) { Timeout = TimeSpan.FromSeconds(25) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd($"DanStore/{AppInfo.Version}");
    }

    public Bitmap? TryGetCached(string source, int width)
    {
        lock (_lru)
        {
            if (!_memory.TryGetValue(Key(source, width), out var node)) return null;
            _lru.Remove(node);
            _lru.AddFirst(node);
            return node.Value.Bitmap;
        }
    }

    public Task<Bitmap?> LoadAsync(string source, int width)
    {
        if (TryGetCached(source, width) is { } hit) return Task.FromResult<Bitmap?>(hit);
        var key = Key(source, width);
        return _inFlight.GetOrAdd(key, _ => LoadCoreAsync(source, width, key));
    }

    private async Task<Bitmap?> LoadCoreAsync(string source, int width, string key)
    {
        try
        {
            await _gate.WaitAsync().ConfigureAwait(false);
            try
            {
                var bytes = await ReadBytesAsync(source, width).ConfigureAwait(false);
                if (bytes is null) return null;
                var bitmap = await Task.Run(() =>
                {
                    using var stream = new MemoryStream(bytes);
                    return Bitmap.DecodeToWidth(stream, Math.Max(16, width * 2), BitmapInterpolationMode.HighQuality);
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
            finally
            {
                _gate.Release();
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

    private async Task<byte[]?> ReadBytesAsync(string source, int width)
    {
        if (!source.StartsWith("http", StringComparison.OrdinalIgnoreCase))
        {
            var path = source.StartsWith("file:", StringComparison.OrdinalIgnoreCase) ? new Uri(source).LocalPath : source;
            return File.Exists(path) ? await File.ReadAllBytesAsync(path).ConfigureAwait(false) : null;
        }

        var url = Sized(source, width);
        var file = Path.Combine(_cacheDir, Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(url)))[..24] + ".img");
        if (File.Exists(file))
        {
            try { return await File.ReadAllBytesAsync(file).ConfigureAwait(false); }
            catch (IOException) { }
        }
        using var response = await _http.GetAsync(url).ConfigureAwait(false);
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

    /// <summary>The Store's image server resizes on request; ask for twice the shown width (HiDPI).</summary>
    public static string Sized(string url, int width)
    {
        if (!url.Contains("store-images.s-microsoft.com", StringComparison.OrdinalIgnoreCase) || url.Contains('?')) return url;
        var w = Math.Clamp(width * 2, 32, 2400);
        return $"{url}?w={w}&mode=scale&q=90";
    }

    private static string Key(string source, int width) => width + "|" + source;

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

/// <summary>
/// <c>&lt;Image svc:Img.Url="{Binding IconUrl}" svc:Img.DecodeWidth="64" /&gt;</c>:
/// loads the image in the background and fades it in.
/// </summary>
public static class Img
{
    public static readonly AttachedProperty<string?> UrlProperty = AvaloniaProperty.RegisterAttached<Image, string?>("Url", typeof(Img));
    public static readonly AttachedProperty<int> DecodeWidthProperty = AvaloniaProperty.RegisterAttached<Image, int>("DecodeWidth", typeof(Img), 96);

    static Img()
    {
        UrlProperty.Changed.AddClassHandler<Image>((image, e) => _ = LoadAsync(image, e.NewValue as string));
    }

    public static string? GetUrl(Image image) => image.GetValue(UrlProperty);
    public static void SetUrl(Image image, string? value) => image.SetValue(UrlProperty, value);
    public static int GetDecodeWidth(Image image) => image.GetValue(DecodeWidthProperty);
    public static void SetDecodeWidth(Image image, int value) => image.SetValue(DecodeWidthProperty, value);

    private static async Task LoadAsync(Image image, string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            image.Source = null;
            return;
        }
        var width = GetDecodeWidth(image);
        var loader = AppServices.Current.Images;
        if (loader.TryGetCached(url, width) is { } cached)
        {
            image.Source = cached;
            image.Opacity = 1;
            return;
        }
        image.Source = null;
        image.Opacity = 0;
        var bitmap = await loader.LoadAsync(url, width);
        if (GetUrl(image) != url) return;
        image.Source = bitmap;
        image.Opacity = bitmap is null ? 0 : 1;
    }
}
