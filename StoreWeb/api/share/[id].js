// Dynamic Open Graph API for rich link previews
// This endpoint serves HTML with OG meta tags for social media sharing

export default async function handler(req, res) {
    const { id } = req.query;

    if (!id) {
        return res.status(400).json({ error: 'Missing product ID' });
    }

    try {
        // Fetch product info from our API
        const apiUrl = process.env.API_URL || 'https://coxward-001-site1.ltempurl.com';
        const response = await fetch(`${apiUrl}/api/query?id=${id}&type=ProductId`, {
            headers: {
                'X-DanStore-Secret': process.env.API_SECRET || 'DanStore_Secure_Token_2026_X9Z'
            }
        });

        let title = 'DanStore';
        let description = 'Explore the Microsoft Store like never before.';
        let image = 'https://danstore-ms.vercel.app/pwa-512x512.png';

        if (response.ok) {
            const data = await response.json();
            if (data.found) {
                title = `${data.title || 'App'} - DanStore`;
                description = data.shortDescription || data.description || `Download ${data.title} packages from DanStore`;
                image = data.posterImage || data.logoImage || data.heroImage || image;
            }
        }

        const shareUrl = `https://danstore-ms.vercel.app/product/${id}`;

        // Return HTML with OG meta tags for social media crawlers
        const html = `<!DOCTYPE html>
<html lang="en">
<head>
  <meta charset="UTF-8">
  <meta name="viewport" content="width=device-width, initial-scale=1.0">
  <title>${title}</title>
  <meta name="description" content="${description}">
  
  <!-- Open Graph / Facebook / WhatsApp -->
  <meta property="og:type" content="website">
  <meta property="og:url" content="${shareUrl}">
  <meta property="og:title" content="${title}">
  <meta property="og:description" content="${description}">
  <meta property="og:image" content="${image}">
  <meta property="og:site_name" content="DanStore">
  
  <!-- Twitter -->
  <meta name="twitter:card" content="summary_large_image">
  <meta name="twitter:url" content="${shareUrl}">
  <meta name="twitter:title" content="${title}">
  <meta name="twitter:description" content="${description}">
  <meta name="twitter:image" content="${image}">
  
  <!-- Redirect to actual app -->
  <meta http-equiv="refresh" content="0;url=${shareUrl}">
  <script>window.location.href = "${shareUrl}";</script>
</head>
<body>
  <p>Redirecting to <a href="${shareUrl}">DanStore</a>...</p>
</body>
</html>`;

        res.setHeader('Content-Type', 'text/html');
        res.setHeader('Cache-Control', 's-maxage=3600, stale-while-revalidate');
        return res.status(200).send(html);

    } catch (error) {
        console.error('OG API Error:', error);
        // Fallback redirect
        return res.redirect(302, `https://danstore-ms.vercel.app/product/${id}`);
    }
}
