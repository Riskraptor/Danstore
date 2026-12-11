using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace DanStore.Core.Store;

/// <summary>A saved answer, when it was saved, and whether it is recent enough to trust without asking again.</summary>
public sealed record Cached<T>(T Value, DateTime SavedUtc, bool IsFresh);

/// <summary>
/// Store answers kept on disk (%LOCALAPPDATA%\DanStore\Cache\Store), one JSON
/// file per request, so the next start shows Home and the charts at once and
/// refreshes them afterwards. Values are written with source-generated
/// serializers (no reflection, so it works ahead-of-time compiled).
/// <para>
/// An entry younger than <see cref="FreshFor"/> is fresh. Older ones are still
/// returned, marked stale, until <see cref="KeepFor"/>: offline, a stale Home
/// beats an empty one. The folder stays under <see cref="MaxBytes"/> by dropping
/// the oldest entries. A file that can't be read is deleted and reads as missing.
/// </para>
/// </summary>
public sealed class ResponseCache
{
    private const string Extension = ".json";
    private readonly Func<DateTime> _utcNow;
    private int _writesSinceTrim;

    public ResponseCache(string folder, TimeSpan? freshFor = null, TimeSpan? keepFor = null, long maxBytes = 12 * 1024 * 1024, Func<DateTime>? utcNow = null)
    {
        Folder = folder;
        FreshFor = freshFor ?? TimeSpan.FromHours(3);
        KeepFor = keepFor ?? TimeSpan.FromDays(21);
        MaxBytes = maxBytes;
        _utcNow = utcNow ?? (() => DateTime.UtcNow);
    }

    public string Folder { get; }
    public TimeSpan FreshFor { get; }
    public TimeSpan KeepFor { get; }
    public long MaxBytes { get; }

    /// <summary>The time by this cache's clock.</summary>
    internal DateTime UtcNow => _utcNow();

    /// <summary>The saved answer for <paramref name="key"/>, or null when there is none worth showing.</summary>
    public Cached<T>? Read<T>(string key, JsonTypeInfo<T> type)
    {
        var path = PathFor(key);
        byte[] bytes;
        try
        {
            if (!File.Exists(path)) return null;
            bytes = File.ReadAllBytes(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }

        try
        {
            if (!TryParse(bytes, type, out var storedKey, out var savedUtc, out var value) || storedKey != key || value is null)
            {
                Delete(path);
                return null;
            }
            var age = _utcNow() - savedUtc;
            if (age > KeepFor)
            {
                Delete(path);
                return null;
            }
            // A clock that went backwards makes the age negative: show it, but refresh.
            return new Cached<T>(value, savedUtc, age >= TimeSpan.Zero && age < FreshFor);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or InvalidOperationException or FormatException or ArgumentException)
        {
            Log.Warn($"Dropped an unreadable cache entry ({key}): {ex.Message}");
            Delete(path);
            return null;
        }
    }

    /// <summary>Reads on a worker thread: parsing never holds up the window.</summary>
    public Task<Cached<T>?> ReadAsync<T>(string key, JsonTypeInfo<T> type) => Task.Run(() => Read(key, type));

    /// <summary>Saves <paramref name="value"/> as the answer for <paramref name="key"/>. Never throws.</summary>
    public void Write<T>(string key, T value, JsonTypeInfo<T> type)
    {
        var path = PathFor(key);
        var tmp = $"{path}.{Guid.NewGuid():N}.tmp";
        var savedUtc = DateTime.SpecifyKind(_utcNow(), DateTimeKind.Utc);
        try
        {
            Directory.CreateDirectory(Folder);
            using (var stream = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 16 * 1024))
            using (var writer = new Utf8JsonWriter(stream))
            {
                writer.WriteStartObject();
                writer.WriteString("key", key);
                writer.WriteString("savedUtc", savedUtc);
                writer.WritePropertyName("value");
                JsonSerializer.Serialize(writer, value, type);
                writer.WriteEndObject();
            }
            File.Move(tmp, path, overwrite: true);
            // Trim goes by file times: keep them on the same clock as the entries.
            File.SetLastWriteTimeUtc(path, savedUtc);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            Log.Warn($"Couldn't save a cache entry ({key}): {ex.Message}");
            Delete(tmp);
            return;
        }
        if (Interlocked.Increment(ref _writesSinceTrim) >= 25)
        {
            Interlocked.Exchange(ref _writesSinceTrim, 0);
            Trim();
        }
    }

    public Task WriteAsync<T>(string key, T value, JsonTypeInfo<T> type) => Task.Run(() => Write(key, value, type));

    public void Remove(string key) => Delete(PathFor(key));

    /// <summary>Deletes every entry; returns the bytes freed.</summary>
    public long Clear()
    {
        long freed = 0;
        foreach (var file in Files())
        {
            try
            {
                var size = file.Length;
                file.Delete();
                freed += size;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return freed;
    }

    /// <summary>Drops expired entries, then the oldest ones until the folder fits <see cref="MaxBytes"/>.</summary>
    public void Trim()
    {
        var now = _utcNow();
        var keep = new List<FileInfo>();
        foreach (var file in Files())
        {
            try
            {
                var leftover = file.Name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase) && now - file.LastWriteTimeUtc > TimeSpan.FromHours(1);
                if (leftover || now - file.LastWriteTimeUtc > KeepFor) file.Delete();
                else if (file.Extension == Extension) keep.Add(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        var total = keep.Sum(f => f.Length);
        foreach (var file in keep.OrderBy(f => f.LastWriteTimeUtc))
        {
            if (total <= MaxBytes) break;
            try
            {
                total -= file.Length;
                file.Delete();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>Where an entry lives: a hash of the key, so any key makes a valid file name.</summary>
    public string PathFor(string key) =>
        Path.Combine(Folder, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..32].ToLowerInvariant() + Extension);

    private IEnumerable<FileInfo> Files()
    {
        try
        {
            var dir = new DirectoryInfo(Folder);
            return dir.Exists ? dir.GetFiles() : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static bool TryParse<T>(byte[] bytes, JsonTypeInfo<T> type, out string? key, out DateTime savedUtc, out T? value)
    {
        key = null;
        savedUtc = default;
        value = default;
        var hasValue = false;
        var reader = new Utf8JsonReader(bytes);
        if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject) return false;
        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            var name = reader.GetString();
            if (!reader.Read()) return false;
            switch (name)
            {
                case "key":
                    key = reader.GetString();
                    break;
                case "savedUtc":
                    savedUtc = reader.GetDateTime().ToUniversalTime();
                    break;
                case "value":
                    value = JsonSerializer.Deserialize(ref reader, type);
                    hasValue = true;
                    break;
                default:
                    reader.Skip();
                    break;
            }
        }
        return hasValue && key is not null && savedUtc != default;
    }

    private static void Delete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
