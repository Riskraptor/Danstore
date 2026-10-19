// Dynamic Open Graph API for rich link previews.
// Serves HTML with OG meta tags for social media crawlers, then redirects
// the user to the SPA.

const BACKEND_HOST = process.env.DANSTORE_BACKEND_URL || process.env.API_URL || 'https://danstore-218d.onrender.com';
const SHARED_SECRET = process.env.DANSTORE_API_SECRET || process.env.API_SECRET || '';
const SITE_URL = 'https://danstore.kavangi.co.ke';

// Microsoft Store product IDs: 12 characters starting with 9 (MSIX apps) or
// 14 starting with XP (Win32 apps).
const PRODUCT_ID_RE = /^(?:9[A-Za-z0-9]{11}|[Xx][Pp][A-Za-z0-9]{12})$/;

// HTML attribute / text escape: covers the ASCII chars an attacker can use
// to break out of attributes or open new tags. We treat all interpolated
// values as untrusted.
function escapeHtml(value) {
    return String(value)
        .replace(/&/g, '&amp;')
        .replace(/</g, '&lt;')
        .replace(/>/g, '&gt;')
        .replace(/"/g, '&quot;')
        .replace(/'/g, '&#39;');
}

// Only allow http/https URLs; anything else (javascript:, data:, etc.) is dropped.
function sanitizeUrl(value, fallback) {
    if (!value || typeof value !== 'string') return fallback;
    try {
        const u = new URL(value);
        if (u.protocol !== 'http:' && u.protocol !== 'https:') return fallback;
        return u.toString();
    } catch {
        return fallback;
    }
}

export default async function handler(req, res) {
    const rawId = typeof req.query?.id === 'string' ? req.query.id : '';
    if (!PRODUCT_ID_RE.test(rawId)) {
        res.setHeader('content-type', 'application/json');
        return res.status(400).json({ error: 'Invalid product ID' });
    }
    // After regex validation, `rawId` is safe (alphanumeric only), but we
    // still escape it everywhere it lands in the output.
    const id = rawId;

    let title = 'DanStore';
    let description = 'App details, identifiers and package files for Microsoft Store apps.';
    const fallbackImage = `${SITE_URL}/og-image.png`;
    let image = fallbackImage;

    try {
        const headers = { 'accept': 'application/json' };
        if (SHARED_SECRET) headers['x-danstore-secret'] = SHARED_SECRET;

        const response = await fetch(`${BACKEND_HOST}/api/query?id=${id}&type=ProductId`, { headers });
        if (response.ok) {
            const data = await response.json();
            if (data?.found) {
                if (typeof data.title === 'string' && data.title.length) {
                    title = `${data.title} - DanStore`;
                }
                const desc = data.shortDescription || data.description;
                if (typeof desc === 'string' && desc.length) {
                    description = desc;
                }
                image = sanitizeUrl(data.posterImage || data.logoImage || data.heroImage, fallbackImage);
            }
        }
    } catch (error) {
        console.error('OG API Error:', error?.message || error);
        // Fall through with default values; do not leak error details to the client.
    }

    // Trim absurdly long values; crawlers don't need >500 chars.
    if (title.length > 200) title = title.slice(0, 197) + '...';
    if (description.length > 500) description = description.slice(0, 497) + '...';

    const shareUrl = `${SITE_URL}/product/${id}`;

    const safeTitle = escapeHtml(title);
    const safeDescription = escapeHtml(description);
    const safeImage = escapeHtml(image);
    const safeShareUrl = escapeHtml(shareUrl);

    const html = `<!DOCTYPE html>
<html lang="en">
<head>
  <meta charset="UTF-8">
  <meta name="viewport" content="width=device-width, initial-scale=1.0">
  <title>${safeTitle}</title>
  <meta name="description" content="${safeDescription}">

  <meta property="og:type" content="website">
  <meta property="og:url" content="${safeShareUrl}">
  <meta property="og:title" content="${safeTitle}">
  <meta property="og:description" content="${safeDescription}">
  <meta property="og:image" content="${safeImage}">
  <meta property="og:site_name" content="DanStore">

  <meta name="twitter:card" content="summary_large_image">
  <meta name="twitter:url" content="${safeShareUrl}">
  <meta name="twitter:title" content="${safeTitle}">
  <meta name="twitter:description" content="${safeDescription}">
  <meta name="twitter:image" content="${safeImage}">

  <meta http-equiv="refresh" content="0;url=${safeShareUrl}">
</head>
<body>
  <p>Redirecting to <a href="${safeShareUrl}">DanStore</a>...</p>
</body>
</html>`;

    res.setHeader('content-type', 'text/html; charset=utf-8');
    res.setHeader('cache-control', 's-maxage=3600, stale-while-revalidate=86400');
    // Defense-in-depth: a strict CSP prevents inline script execution even
    // if a future change accidentally reintroduces unescaped data.
    res.setHeader('content-security-policy',
        "default-src 'none'; img-src https:; style-src 'unsafe-inline'; base-uri 'none'; form-action 'none'");
    return res.status(200).send(html);
}
