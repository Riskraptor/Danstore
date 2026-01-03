import axios from 'axios';

export default async function handler(req, res) {
    // 1. Manual Path Parsing (Most Robust)
    // Request URL comes in as "/api/search?query=..."
    // Backend expects "https://.../api/search?query=..."
    const backendHost = 'https://coxward-001-site1.ltempurl.com';
    const targetUrl = backendHost + req.url;

    const SHARED_SECRET = 'DanStore_Secure_Token_2026_X9Z';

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
            // Do NOT pass params here, they are already in req.url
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
