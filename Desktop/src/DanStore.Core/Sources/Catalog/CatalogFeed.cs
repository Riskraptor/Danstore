using System.Text.Json;
using DanStore.Core.Serialization;

namespace DanStore.Core.Sources.Catalog;

/// <summary>
/// Fetches the catalogue and its signature, and keeps the last good copy
/// so the apps still show when DanStore is offline. A copy whose signature
/// doesn't check out is never used, online or saved.
/// </summary>
public sealed class CatalogFeed(HttpClient http, string cacheFolder, IReadOnlyList<string> releaseKeys)
{
    public static Uri DefaultUrl { get; } = new("https://danstore.kavangi.co.ke/catalog/apps.json");

    public Uri Url { get; init; } = DefaultUrl;
    /// <summary>How long a fetched catalogue is used before asking again.</summary>
    public TimeSpan FreshFor { get; init; } = TimeSpan.FromHours(6);
    /// <summary>After a failed fetch (offline, site down), how long before trying again.</summary>
    public TimeSpan RetryAfter { get; init; } = TimeSpan.FromMinutes(3);

    private CatalogDocument? _current;
    private DateTimeOffset _fetched;
    private DateTimeOffset _failed = DateTimeOffset.MinValue;

    /// <summary>The catalogue already at hand, without asking the site: for searches, which never wait on it.</summary>
    public CatalogDocument? Current => _current;
    private readonly SemaphoreSlim _gate = new(1, 1);

    private string DataFile => Path.Combine(cacheFolder, "apps.json");
    private string SignatureFile => DataFile + ".sig";

    /// <summary>The catalogue: fresh when possible, else the last good copy, else empty.</summary>
    public async Task<CatalogDocument> GetAsync(CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_current is { } fresh && DateTimeOffset.UtcNow - _fetched < FreshFor) return fresh;
            // Just failed: the saved copy for a while, instead of a minute's wait on every look.
            if (DateTimeOffset.UtcNow - _failed < RetryAfter) return _current ??= LoadSaved() ?? new CatalogDocument();
            var fetched = await FetchAsync(ct).ConfigureAwait(false);
            if (fetched is not null)
            {
                (_current, _fetched) = (fetched, DateTimeOffset.UtcNow);
                return fetched;
            }
            _failed = DateTimeOffset.UtcNow;
            return _current ??= LoadSaved() ?? new CatalogDocument();
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<CatalogDocument?> FetchAsync(CancellationToken ct)
    {
        try
        {
            var data = await http.GetByteArrayAsync(Url, ct).ConfigureAwait(false);
            var signature = await http.GetStringAsync(new Uri(Url + ".sig"), ct).ConfigureAwait(false);
            if (Read(data, signature, releaseKeys) is not { } document)
            {
                Log.Warn("The app catalogue's signature didn't check out, so it wasn't used.");
                return null;
            }
            Save(data, signature);
            return document;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            Log.Info($"Couldn't fetch the app catalogue: {Log.Causes(ex)}");
            return null;
        }
    }

    /// <summary>The catalogue in these bytes, if the signature is the release key's and it is a catalogue.</summary>
    public static CatalogDocument? Read(byte[] data, string? signature, IReadOnlyList<string> keys)
    {
        if (!SelfUpdate.IsSigned(data, signature, keys)) return null;
        try
        {
            var document = JsonSerializer.Deserialize(data, CoreJson.Default.CatalogDocument);
            return document is { Kind: CatalogDocument.ExpectedKind } ? document.Normalized() : null;
        }
        catch (JsonException ex)
        {
            Log.Warn($"The app catalogue couldn't be read: {Log.Causes(ex)}");
            return null;
        }
    }

    private CatalogDocument? LoadSaved()
    {
        try
        {
            if (!File.Exists(DataFile) || !File.Exists(SignatureFile)) return null;
            // Checked again: the saved copy is only as good as its signature.
            return Read(File.ReadAllBytes(DataFile), File.ReadAllText(SignatureFile), releaseKeys);
        }
        catch (IOException)
        {
            return null;
        }
    }

    private void Save(byte[] data, string signature)
    {
        try
        {
            Directory.CreateDirectory(cacheFolder);
            File.WriteAllBytes(DataFile, data);
            File.WriteAllText(SignatureFile, signature);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"Couldn't keep a copy of the app catalogue: {Log.Causes(ex)}");
        }
    }
}
