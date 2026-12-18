using Microsoft.Extensions.Caching.Memory;

namespace StoreAPI.Catalog;

/// <summary>An answer the backend keeps in its cache until <see cref="Until"/>.</summary>
public sealed record KeptAnswer(object Answer, DateTimeOffset Until);

/// <summary>
/// How long answers are kept, and how long caches in between may share them.
/// Vercel's edge sits between visitors and this backend: an answer it keeps is
/// one request that never reaches the backend. It may keep an answer only as
/// long as the backend itself still would, so nobody is ever shown anything
/// older than the backend would have sent them.
/// </summary>
public static class SharedAnswers
{
    /// <summary>
    /// Cache entry options for an answer kept for <paramref name="ttl"/>: kept that whole
    /// time, however rarely it's asked for in between (a chart kept for six hours isn't
    /// dropped after fifteen quiet minutes and fetched from the Store again).
    /// </summary>
    public static MemoryCacheEntryOptions For(TimeSpan ttl) => new()
    {
        Size = 1,
        AbsoluteExpirationRelativeToNow = ttl,
    };

    /// <summary>
    /// The Cache-Control that lets shared caches keep an answer until <paramref name="until"/>,
    /// or null when less than a second is left (then nothing in between keeps it).
    /// </summary>
    public static string? CacheControl(DateTimeOffset until, DateTimeOffset now)
    {
        var seconds = (long)Math.Floor((until - now).TotalSeconds);
        return seconds >= 1 ? $"public, s-maxage={seconds}" : null;
    }
}

/// <summary>
/// Sends <paramref name="inner"/> with a Cache-Control that lets shared caches keep it
/// until <paramref name="until"/>, worked out when it's sent: answers shared by several
/// waiting requests each say how long is left for them.
/// </summary>
public sealed class SharedUntil(IResult inner, DateTimeOffset until, TimeProvider time) : IResult
{
    public DateTimeOffset Until => until;

    public Task ExecuteAsync(HttpContext httpContext)
    {
        if (SharedAnswers.CacheControl(until, time.GetUtcNow()) is { } cacheControl)
            httpContext.Response.Headers.CacheControl = cacheControl;
        return inner.ExecuteAsync(httpContext);
    }
}
