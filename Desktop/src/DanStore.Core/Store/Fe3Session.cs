using System.Text.Json.Serialization;
using DanStore.Core.Settings;

namespace DanStore.Core.Store;

/// <summary>
/// The Windows Update session cookie. Every SyncUpdates answer carries a new
/// one, which replaces the old, so a session stays fresh while it's used. It
/// is also saved to a file, so the first call after a restart can skip
/// GetCookie. Any failed call forgets it, file included.
/// <para>
/// The cookie's own Expiration can't be trusted: the service dates it from
/// the time the request claims, a fixed day in 2017, so it always reads
/// 2018. <see cref="MaxAge"/> stands in for it; a cookie the service no
/// longer takes gets a fault, which forgets it and starts a new session.
/// </para>
/// </summary>
internal sealed class Fe3Session(string? file, Func<DateTime> utcNow)
{
    /// <summary>How long after it was handed out a cookie is still used.</summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromHours(8);

    private readonly object _gate = new();
    private SavedFe3Session? _current;
    private bool _loaded;

    /// <summary>The cookie to send, or null when there's none young enough. The first ask reads the saved one.</summary>
    public string? Cookie
    {
        get
        {
            lock (_gate)
            {
                if (!_loaded)
                {
                    _loaded = true;
                    if (file is not null && File.Exists(file))
                        _current = JsonFile.Load(file, Fe3SessionJson.Default.SavedFe3Session, () => new SavedFe3Session());
                }
                if (_current is not { Cookie.Length: > 0 } session) return null;
                var age = utcNow() - session.ObtainedUtc;
                // A clock that went back makes the age meaningless; start over.
                if (age >= TimeSpan.Zero && age < MaxAge) return session.Cookie;
                _current = null;
                return null;
            }
        }
    }

    /// <summary>Takes a cookie the service just handed out, and saves it.</summary>
    public void Remember(string cookie)
    {
        lock (_gate)
        {
            _loaded = true;
            _current = new SavedFe3Session { Cookie = cookie, ObtainedUtc = utcNow() };
            if (file is not null) JsonFile.Save(file, _current, Fe3SessionJson.Default.SavedFe3Session);
        }
    }

    /// <summary>Forgets the cookie, saved copy included, so the next call starts a new session.</summary>
    public void Forget()
    {
        lock (_gate)
        {
            _loaded = true;
            if (_current is null && (file is null || !File.Exists(file))) return;
            _current = null;
            if (file is null) return;
            try
            {
                File.Delete(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Warn($"Couldn't delete {Path.GetFileName(file)}: {ex.Message}");
            }
        }
    }
}

/// <summary>A saved session cookie and when the service handed it out.</summary>
internal sealed class SavedFe3Session
{
    public string Cookie { get; set; } = "";
    public DateTime ObtainedUtc { get; set; }
}

/// <summary>Compile-time JSON for the saved session (no reflection, so it works ahead-of-time compiled).</summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(SavedFe3Session))]
internal sealed partial class Fe3SessionJson : JsonSerializerContext;
