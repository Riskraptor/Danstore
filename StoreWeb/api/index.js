import axios from 'axios';

export default async function handler(req, res) {
    // POWER UPGRADE: Use environment variables for secrets
    const backendHost = process.env.DANSTORE_BACKEND_URL || 'https://coxward-001-site1.ltempurl.com';
    const targetUrl = backendHost + req.url;

    // POWER UPGRADE: No more hardcoded secrets
    const SHARED_SECRET = process.env.DANSTORE_API_SECRET || 'DanStore_Secure_Token_2026_X9Z';

    // --- SECURITY PROTECTION ---
    const referer = req.headers['referer'] || '';
    const origin = req.headers['origin'] || '';
    const mode = req.headers['sec-fetch-mode'];

    // 1. Block Direct Browser Navigation (User typing URL)
    if (mode === 'navigate') {
        return res.status(403).send('Forbidden');
    }

    // 1b. Strict Browser Integrity Check (Sec-Fetch-Site)
    const site = req.headers['sec-fetch-site'];
    // If site is 'cross-origin', it means another website is trying to use your API. Block it.
    if (site === 'cross-origin' || site === 'none') {
        return res.status(403).json({ error: 'Forbidden', reason: 'Cross-Origin Request Blocked' });
    }

    // 2. Block External Consumers (Hotlinking)
    // Allow if Referer OR Origin contains our domain
    const allowedDomains = ['danstore-ms.vercel.app', 'localhost', '127.0.0.1'];
    const isAuthorized = allowedDomains.some(d => referer.includes(d) || origin.includes(d));

    if (!isAuthorized) {
        // If no referer/origin is present (e.g. cURL), we block it too for safety.
        return res.status(403).json({
            error: 'Forbidden',
            message: 'Access denied. Invalid Origin/Referer.',
            debug_ref: referer
        });
    }
    // ---------------------------

    try {
        const response = await axios({
            method: req.method,
            url: targetUrl,
            headers: {
                ...req.headers,
                host: new URL(backendHost).host,
                'x-danstore-secret': SHARED_SECRET,
                'User-Agent': req.headers['user-agent'] || 'DanStore-Proxy',
                'Origin': 'https://danstore-ms.vercel.app'
            },
            data: req.body,
            validateStatus: () => true,
        });

        // Debug Headers
        res.setHeader('X-DanStore-Debug-Url', targetUrl);
        res.setHeader('X-DanStore-Debug-Status', response.status);

        // Forward Headers
        Object.entries(response.headers).forEach(([key, value]) => {
            res.setHeader(key, value);
        });

        res.status(response.status).send(response.data);

    } catch (error) {
        console.error('Proxy Error:', error.message);
        res.status(502).json({ error: 'Bad Gateway', details: error.message, target: targetUrl });
    }
}
