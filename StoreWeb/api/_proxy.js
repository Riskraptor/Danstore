import axios from 'axios';
import { allowsWithoutOrigin } from './_feedbackAccess.js';

// ============================================
// Shared Vercel Proxy -> Render Backend
// ============================================
// Single implementation used by both api/index.js and api/[...path].js so
// the two entry points can never drift apart again (the previous split is
// exactly how the CSRF-header regression shipped).
//
// SECURITY: The shared secret is intentionally NOT defaulted.
// Configure DANSTORE_API_SECRET in Vercel project env vars.

const BACKEND_HOST = process.env.DANSTORE_BACKEND_URL || 'https://danstore-218d.onrender.com';
const SHARED_SECRET = process.env.DANSTORE_API_SECRET || '';
const CANONICAL_ORIGIN = 'https://danstore.kavangi.co.ke';

const ALLOWED_HOSTS = [
    'danstore.kavangi.co.ke',
    // Old domain. Vercel now 308-redirects it to the one above; kept here
    // so the API still answers there if that redirect is ever removed.
    'danstore-ms.vercel.app',
    'localhost',
    '127.0.0.1',
];

const ALLOWED_METHODS = new Set(['GET', 'POST', 'OPTIONS', 'HEAD']);

// Strip hop-by-hop and otherwise unsafe headers before forwarding either way.
const STRIP_REQUEST_HEADERS = new Set([
    'host', 'connection', 'content-length', 'cookie',
    'x-forwarded-host', 'x-forwarded-server', 'x-real-ip',
    'x-vercel-deployment-url', 'x-vercel-forwarded-for', 'x-vercel-id',
    'x-vercel-ip-country', 'x-vercel-ip-city', 'x-vercel-proxied-for',
    'x-vercel-sc-host', 'x-vercel-sc-headers',
    // Never let a client smuggle its own secret or a spoofed IP upstream.
    'x-danstore-secret',
    'x-danstore-client-ip',
]);

const STRIP_RESPONSE_HEADERS = new Set([
    'transfer-encoding', 'connection', 'content-encoding',
    'content-length', 'keep-alive',
]);

// Public, config-shaped GET endpoints get CDN caching so users are served
// instantly from the edge even while the Render backend is cold-starting.
const EDGE_CACHE_RULES = [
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

function isHostAllowed(value, selfHost) {
    if (!value) return false;
    try {
        const url = new URL(value);
        // Same-origin with the deployment actually serving this request
        // (works for previews + custom domains), or the static allowlist.
        if (selfHost && url.host === selfHost) return true;
        return ALLOWED_HOSTS.some(d => url.hostname === d || url.hostname.endsWith('.' + d));
    } catch {
        // SECURITY: If we can't parse as URL, it's NOT allowed (no loose string matching)
        return false;
    }
}

function sleep(ms) {
    return new Promise(resolve => setTimeout(resolve, ms));
}

export default async function handleProxy(req, res) {
    if (!SHARED_SECRET) {
        return res.status(500).json({
            error: 'Server Misconfigured',
            message: 'DANSTORE_API_SECRET is not set on the proxy.',
        });
    }

    if (!ALLOWED_METHODS.has(req.method)) {
        res.setHeader('allow', 'GET, POST, OPTIONS, HEAD');
        return res.status(405).json({ error: 'Method Not Allowed' });
    }

    const referer = req.headers['referer'] || '';
    const origin = req.headers['origin'] || '';
    const mode = req.headers['sec-fetch-mode'];
    const site = req.headers['sec-fetch-site'];
    const selfHost = req.headers['x-forwarded-host'] || req.headers['host'] || '';

    // Block direct browser navigation
    if (mode === 'navigate') {
        return res.status(403).json({ error: 'Forbidden', reason: 'Direct navigation blocked' });
    }

    if (site === 'cross-origin' || site === 'cross-site') {
        return res.status(403).json({ error: 'Forbidden', reason: 'Cross-origin request blocked' });
    }

    // Allow same-origin browser fetch (Origin or Referer matches our domains),
    // or the Windows app reaching only its report endpoints (it is not a
    // browser, so it sends no Origin; see _feedbackAccess.js).
    const isAuthorized = isHostAllowed(referer, selfHost) || isHostAllowed(origin, selfHost)
        || allowsWithoutOrigin(req.method, req.url || '', String(req.headers['user-agent'] || ''));
    if (!isAuthorized) {
        return res.status(403).json({
            error: 'Forbidden',
            message: 'Invalid Origin/Referer',
        });
    }

    // Normalize the path: both entry points forward req.url verbatim, which
    // already starts with /api/... on Vercel.
    const requestPath = (req.url || '').split('?')[0];
    const targetUrl = BACKEND_HOST + req.url;

    // Build a clean header set: drop forbidden + replace secret/host/origin.
    const forwardedHeaders = {};
    for (const [key, value] of Object.entries(req.headers)) {
        if (STRIP_REQUEST_HEADERS.has(key.toLowerCase())) continue;
        forwardedHeaders[key] = value;
    }
    forwardedHeaders['x-danstore-secret'] = SHARED_SECRET;
    forwardedHeaders['user-agent'] = req.headers['user-agent'] || 'DanStore-Proxy/2.0';
    forwardedHeaders['origin'] = CANONICAL_ORIGIN;
    // Real end-user IP, as attested by Vercel's edge. The backend trusts
    // this header only when it arrives with the valid shared secret, so
    // per-user rate limiting works even though all proxied traffic exits
    // from a handful of Vercel egress IPs.
    const clientIp = req.headers['x-real-ip']
        || (req.headers['x-forwarded-for'] || '').split(',')[0].trim();
    if (clientIp) forwardedHeaders['x-danstore-client-ip'] = clientIp;

    // Render's free tier cold-starts in ~30-60s. A single long request dies at
    // the function limit, so instead: retry idempotent GETs on gateway errors
    // with a short backoff. Combined with edge caching above, users almost
    // never see a cold-start failure.
    //
    // EXCEPTION: /api/packages legitimately takes 20-45s (it walks the
    // Windows Update FE3 SOAP API upstream). Short per-try timeouts abort
    // and RESTART that long operation, guaranteeing a 502 for large
    // products: so heavy endpoints get one long attempt instead. The
    // backend coalesces and caches, so a follow-up request is instant.
    const isIdempotent = req.method === 'GET' || req.method === 'HEAD';
    const isHeavy = /^\/api\/packages(\/|$)/.test(requestPath) || /^\/api\/query(\/|$)/.test(requestPath);
    const maxAttempts = isIdempotent && !isHeavy ? 3 : 1;
    // Fast endpoints: 3 × 17s + backoff sleeps (1.5s + 3s) = ~55.5s.
    // Heavy endpoints: one 55s attempt. Both fit the 60s function budget.
    const perTryTimeoutMs = isIdempotent && !isHeavy ? 17000 : 55000;

    let response = null;
    let lastError = null;
    for (let attempt = 1; attempt <= maxAttempts; attempt++) {
        try {
            response = await axios({
                method: req.method,
                url: targetUrl,
                headers: forwardedHeaders,
                data: req.body,
                timeout: perTryTimeoutMs,
                validateStatus: () => true,
                // Receive the body as a raw buffer so we can pass it through verbatim.
                responseType: 'arraybuffer',
            });
            // Gateway-ish statuses while Render wakes up: worth retrying.
            if (isIdempotent && attempt < maxAttempts && [502, 503, 504].includes(response.status)) {
                lastError = null;
                await sleep(1500 * attempt);
                continue;
            }
            lastError = null;
            break;
        } catch (error) {
            lastError = error;
            response = null;
            if (attempt < maxAttempts) {
                await sleep(1500 * attempt);
            }
        }
    }

    if (!response) {
        // SECURITY: Don't leak error details that might contain sensitive information
        console.error('Proxy Error:', lastError ? lastError.message : 'unknown');
        res.setHeader('cache-control', 'no-store');
        return res.status(502).json({
            error: 'Bad Gateway',
            message: 'The backend is unreachable (it may be waking up). Please retry in a few seconds.',
        });
    }

    for (const [key, value] of Object.entries(response.headers || {})) {
        if (STRIP_RESPONSE_HEADERS.has(key.toLowerCase())) continue;
        res.setHeader(key, value);
    }

    // Reports are never cached at the edge, whatever the backend says.
    if (/^\/api\/feedback(\/|$)/.test(requestPath)) {
        res.setHeader('cache-control', 'no-store');
    } else if (isIdempotent && response.status === 200) {
        const rule = EDGE_CACHE_RULES.find(r => r.pattern.test(requestPath));
        if (rule) res.setHeader('cache-control', rule.cacheControl);
    } else if (response.status >= 500) {
        // Never let the CDN cache backend errors.
        res.setHeader('cache-control', 'no-store');
    }

    res.status(response.status).send(Buffer.from(response.data));
}
