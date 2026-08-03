import axios from 'axios';

// Catch-all proxy. Defers all real logic to api/index.js to avoid drift.
// Kept here only because Vercel's filesystem router otherwise misses
// nested paths under /api/* that don't have their own handler.

const BACKEND_HOST = process.env.DANSTORE_BACKEND_URL || 'https://danstore-218d.onrender.com';
const SHARED_SECRET = process.env.DANSTORE_API_SECRET || '';

const ALLOWED_HOSTS = [
    'danstore-ms.vercel.app',
    'localhost',
    '127.0.0.1',
];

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

    const { path, ...queryParams } = req.query;
    const pathString = Array.isArray(path) ? path.join('/') : (path || '');

    const referer = req.headers['referer'] || '';
    const origin = req.headers['origin'] || '';
    if (!(isHostAllowed(referer) || isHostAllowed(origin))) {
        return res.status(403).json({ error: 'Forbidden', message: 'Invalid Origin/Referer' });
    }

    const targetUrl = `${BACKEND_HOST}/api/${pathString}`;

    // Forward the application headers the backend actually inspects.
    // X-CSRF-TOKEN in particular is required by POST /api/donate/* —
    // dropping it here made donation tracking 403 in production while
    // the Vite dev proxy (which passes headers through) worked fine.
    const forwardedHeaders = {
        'x-danstore-secret': SHARED_SECRET,
        'user-agent': req.headers['user-agent'] || 'DanStore-Proxy/2.0',
        'accept': req.headers['accept'] || 'application/json',
        'origin': 'https://danstore-ms.vercel.app',
    };
    if (req.headers['content-type']) forwardedHeaders['content-type'] = req.headers['content-type'];
    if (req.headers['x-csrf-token']) forwardedHeaders['x-csrf-token'] = req.headers['x-csrf-token'];

    try {
        const response = await axios({
            method: req.method,
            url: targetUrl,
            headers: forwardedHeaders,
            params: queryParams,
            data: req.body,
            timeout: 60000,
            validateStatus: () => true,
            responseType: 'arraybuffer',
        });

        res.status(response.status);
        const contentType = response.headers?.['content-type'];
        if (contentType) res.setHeader('content-type', contentType);
        const cacheControl = response.headers?.['cache-control'];
        if (cacheControl) res.setHeader('cache-control', cacheControl);

        res.send(Buffer.from(response.data));
    } catch (error) {
        // SECURITY: Don't leak error details that might contain sensitive information
        console.error('Proxy Error:', error.message);
        res.status(502).json({ error: 'Bad Gateway', message: 'An error occurred while processing your request' });
    }
}
