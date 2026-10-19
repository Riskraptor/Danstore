// /sitemap-apps.xml (rewritten here by vercel.json): one URL per app on the
// Microsoft Store's charts, so search engines find the app pages. The list
// comes from the backend, which refreshes it twice a day.

import { SITE_URL, PRODUCT_ID_RE, appPath } from '../src/lib/appSeo.js';

const BACKEND_HOST = process.env.DANSTORE_BACKEND_URL || 'https://danstore-218d.onrender.com';
const SHARED_SECRET = process.env.DANSTORE_API_SECRET || '';

export const renderSitemap = (apps, lastmod) => {
  const seen = new Set();
  const urls = (Array.isArray(apps) ? apps : [])
    .map((app) => (typeof app?.productId === 'string' ? app.productId.toUpperCase() : ''))
    .filter((id) => PRODUCT_ID_RE.test(id) && !seen.has(id) && seen.add(id))
    .map((id) => `  <url><loc>${SITE_URL}${appPath(id)}</loc>${lastmod ? `<lastmod>${lastmod}</lastmod>` : ''}</url>`);
  return `<?xml version="1.0" encoding="UTF-8"?>\n<urlset xmlns="http://www.sitemaps.org/schemas/sitemap/0.9">\n${urls.join('\n')}\n</urlset>\n`;
};

export default async function handler(req, res) {
  try {
    const headers = { accept: 'application/json', 'user-agent': 'DanStore-Sitemap/1.0' };
    if (SHARED_SECRET) headers['x-danstore-secret'] = SHARED_SECRET;
    const response = await fetch(`${BACKEND_HOST}/api/sitemap/apps`, { headers, signal: AbortSignal.timeout(30000) });
    if (!response.ok) throw new Error(`backend returned ${response.status}`);
    const data = await response.json();
    if (!Array.isArray(data?.apps) || data.apps.length === 0) throw new Error('no apps');
    const lastmod = typeof data.generatedAt === 'string' ? data.generatedAt.slice(0, 10) : null;
    res.setHeader('content-type', 'application/xml; charset=utf-8');
    res.setHeader('cache-control', 'public, max-age=3600, s-maxage=43200, stale-while-revalidate=86400');
    return res.status(200).send(renderSitemap(data.apps, lastmod));
  } catch (error) {
    console.error('App sitemap failed:', error?.message || error);
    res.setHeader('retry-after', '600');
    res.setHeader('cache-control', 'no-store');
    return res.status(503).send('Sitemap temporarily unavailable');
  }
}
