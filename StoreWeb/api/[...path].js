import axios from 'axios';

export default async function handler(req, res) {
    // 1. Get the path from the filename wildcard [...path]
    const { path, ...queryParams } = req.query; // SEPARATE path from other params
    const pathString = Array.isArray(path) ? path.join('/') : path;

    // 2. Define Backend URL
    const backendBase = (process.env.DANSTORE_BACKEND_URL || 'https://danstore-218d.onrender.com') + '/api';
    const targetUrl = `${backendBase}/${pathString}`;

    // 3. Define the Shared Secret
    const SHARED_SECRET = 'DanStore_Secure_Token_2026_X9Z';

    try {
        const response = await axios({
            method: req.method,
            url: targetUrl,
            headers: {
                ...req.headers,
                host: new URL(backendBase).host,
                'x-danstore-secret': SHARED_SECRET,
                // Mimic a browser to avoid bot blocks
                'User-Agent': req.headers['user-agent'] || 'Mozilla/5.0 (Windows NT 10.0; Win64; x64) DanStore-Proxy/1.0',
                'Origin': 'https://danstore-ms.vercel.app' // Explicitly set origin
            },
            data: req.body,
            params: queryParams, // Send CLEANED params (no 'path')
            validateStatus: () => true,
        });

        // 4. Debug Headers (Temporary: Check these in Network Tab)
        res.setHeader('X-DanStore-Debug-Status', response.status);
        res.setHeader('X-DanStore-Debug-Url', targetUrl);

        // 5. Forward Response
        Object.entries(response.headers).forEach(([key, value]) => {
            res.setHeader(key, value);
        });

        res.status(response.status).send(response.data);

    } catch (error) {
        console.error('Proxy Error:', error.message);
        res.status(502).json({ error: 'Bad Gateway', details: error.message });
    }
}
