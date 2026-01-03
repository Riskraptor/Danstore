import axios from 'axios';

// CI Trigger Test: Frontend
export default async function handler(req, res) {
    // 1. Get the path from the filename wildcard [...path]
    const { path } = req.query;
    const pathString = Array.isArray(path) ? path.join('/') : path;

    // 2. Define Backend URL
    // NOTE: Ideally use process.env.BACKEND_URL
    const backendBase = 'https://coxward-001-site1.ltempurl.com/api';
    const targetUrl = `${backendBase}/${pathString}`;

    // 3. Define the Shared Secret
    // NOTE: ideally use process.env.DANSTORE_API_SECRET
    const SHARED_SECRET = 'DanStore_Secure_Token_2026_X9Z';

    try {
        // 4. Proxy the Request
        const response = await axios({
            method: req.method,
            url: targetUrl,
            headers: {
                ...req.headers,
                // Remove headers that might conflict or identify the proxy incorrectly
                host: new URL(backendBase).host,
                'x-danstore-secret': SHARED_SECRET, // INJECT SECRET
            },
            data: req.body,
            params: req.query, // Forward query params
            validateStatus: () => true, // Accept all status codes to pass them back
        });

        // 5. Forward Response Headers
        Object.entries(response.headers).forEach(([key, value]) => {
            res.setHeader(key, value);
        });

        // 6. Send Response
        res.status(response.status).send(response.data);

    } catch (error) {
        console.error('Proxy Error:', error.message);
        res.status(502).json({ error: 'Bad Gateway', details: 'Failed to connect to backend' });
    }
}
