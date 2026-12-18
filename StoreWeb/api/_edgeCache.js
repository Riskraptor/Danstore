// What Vercel's edge may keep of a backend answer. Every answer the edge keeps
// is one request that never reaches the backend (nor runs a function), so this
// decides most of how often the backend is called.
//
// Two sources, in order:
//  1. EDGE_CACHE_RULES below, for answers that are the same for everyone in a
//     region and change slowly: the edge keeps them a fixed time and refreshes
//     them in the background.
//  2. Otherwise the backend's own Cache-Control, passed through. The backend
//     marks app details, add-ons, ID conversions and download lists
//     "public, s-maxage=N", N being how much longer it keeps that answer itself,
//     so the edge never shows anyone an answer older than the backend would.
//
// Never kept: reports, server errors, anything but a 200 to a GET or HEAD, and
// any answer the backend marks no-store or private (an app's details sent
// before its trailers were found, for one).

// Public, config-shaped GET endpoints get CDN caching so users are served
// instantly from the edge even while the Render backend is cold-starting.
export const EDGE_CACHE_RULES = [
    { pattern: /^\/api\/donate\/?$/, cacheControl: 'public, s-maxage=300, stale-while-revalidate=86400' },
    // The donate page polls this to detect a Ko-fi confirmation, so keep the
    // edge TTL tiny: it only exists to absorb bursts, not to delay thanks.
    { pattern: /^\/api\/donate\/supporters\/?$/, cacheControl: 'public, s-maxage=5, stale-while-revalidate=30' },
    // The Store's charts (home page, app pages) change over hours, and the
    // backend caches them for six; the query string keys region and chart.
    { pattern: /^\/api\/charts\/?$/, cacheControl: 'public, s-maxage=3600, stale-while-revalidate=86400' },
    // Searches are the same for everyone in a region (the query string keys
    // query, region and page), so popular ones are answered from the edge
    // without waiting on the backend.
    { pattern: /^\/api\/search\/?$/, cacheControl: 'public, s-maxage=600, stale-while-revalidate=3600' },
];

const NOT_SHARED = /\b(no-store|private)\b/i;

/**
 * The Cache-Control to send instead of the backend's, or undefined to send the
 * backend's as it is.
 * @param {{ method: string, path: string, status: number, backendCacheControl?: string }} answer
 */
export function edgeCacheControl({ method, path, status, backendCacheControl }) {
    // Reports are never cached at the edge, whatever the backend says.
    if (/^\/api\/feedback(\/|$)/.test(path)) return 'no-store';
    // Never let the CDN cache backend errors.
    if (status >= 500) return 'no-store';
    const isRead = method === 'GET' || method === 'HEAD';
    if (!isRead || status !== 200) return undefined;
    // An answer the backend won't let anyone keep stays that way.
    if (NOT_SHARED.test(backendCacheControl || '')) return undefined;
    return EDGE_CACHE_RULES.find(r => r.pattern.test(path))?.cacheControl;
}
