import axios from 'axios';

// ============================================
// Vercel Proxy -> Render Backend
// ============================================
// SECURITY: The shared secret is intentionally NOT defaulted.
// Configure DANSTORE_API_SECRET in Vercel project env vars.

const BACKEND_HOST = process.env.DANSTORE_BACKEND_URL || 'https://danstore-218d.onrender.com';
const SHARED_SECRET = process.env.DANSTORE_API_SECRET || '';

const ALLOWED_HOSTS = [
    'danstore-ms.vercel.app',
    'localhost',
    '127.0.0.1',
];

// Strip hop-by-hop and otherwise unsafe headers before forwarding either way.
const STRIP_REQUEST_HEADERS = new Set([
    'host', 'connection', 'content-length', 'cookie',
    'x-forwarded-host', 'x-forwarded-server', 'x-real-ip',
    'x-vercel-deployment-url', 'x-vercel-forwarded-for', 'x-vercel-id',
    'x-vercel-ip-country', 'x-vercel-ip-city', 'x-vercel-proxied-for',
    'x-vercel-sc-host', 'x-vercel-sc-headers',
]);

const STRIP_RESPONSE_HEADERS = new Set([
    'transfer-encoding', 'connection', 'content-encoding',
    'content-length', 'keep-alive',
]);

function isHostAllowed(value) {
    if (!value) return false;
    try {
        const url = new URL(value);
        // Strict hostname matching only - exact match or subdomain
        return ALLOWED_HOSTS.some(d => url.hostname === d || url.hostname.endsWith('.' + d));
    } catch {
        // SECURITY: If we can't parse as URL, it's NOT allowed (no loose string matching)
        return false;
    }
}

export default async function handler(req, res) {
    if (!SHARED_SECRET) {
        return res.status(500).json({
            error: 'Server Misconfigured',
            message: 'DANSTORE_API_SECRET is not set on the proxy.',
        });
    }

    const referer = req.headers['referer'] || '';
    const origin = req.headers['origin'] || '';
    const mode = req.headers['sec-fetch-mode'];
    const site = req.headers['sec-fetch-site'];

    // Block direct browser navigation
    if (mode === 'navigate') {
        return res.status(403).json({ error: 'Forbidden', reason: 'Direct navigation blocked' });
    }

    if (site === 'cross-origin') {
        return res.status(403).json({ error: 'Forbidden', reason: 'Cross-origin request blocked' });
    }

    // Allow same-origin browser fetch (Origin or Referer matches our domains).
    const isAuthorized = isHostAllowed(referer) || isHostAllowed(origin);
    if (!isAuthorized) {
        return res.status(403).json({
            error: 'Forbidden',
            message: 'Invalid Origin/Referer',
        });
    }

    const targetUrl = BACKEND_HOST + req.url;

    // Build a clean header set: drop forbidden + replace secret/host/origin.
    const forwardedHeaders = {};
    for (const [key, value] of Object.entries(req.headers)) {
        if (STRIP_REQUEST_HEADERS.has(key.toLowerCase())) continue;
        forwardedHeaders[key] = value;
    }
    forwardedHeaders['x-danstore-secret'] = SHARED_SECRET;
    forwardedHeaders['user-agent'] = req.headers['user-agent'] || 'DanStore-Proxy/2.0';
    forwardedHeaders['origin'] = 'https://danstore-ms.vercel.app';

    try {
        const response = await axios({
            method: req.method,
            url: targetUrl,
            headers: forwardedHeaders,
            data: req.body,
            timeout: 60000,
            validateStatus: () => true,
            // Receive the body as a raw buffer so we can pass it through verbatim.
            responseType: 'arraybuffer',
        });

        for (const [key, value] of Object.entries(response.headers || {})) {
            if (STRIP_RESPONSE_HEADERS.has(key.toLowerCase())) continue;
            res.setHeader(key, value);
        }

        res.status(response.status).send(Buffer.from(response.data));
    } catch (error) {
        // SECURITY: Don't leak error details that might contain sensitive information
        console.error('Proxy Error:', error.message);
        res.status(502).json({ error: 'Bad Gateway', message: 'An error occurred while processing your request' });
    }
}
