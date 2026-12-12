// /product/:id (rewritten here by vercel.json): the app page, pre-rendered.
// Serves the app shell (dist/app-shell.html, the built index.html with an
// empty #root) with the app's own title, description,
// canonical URL, structured data and a readable copy of the page in #root,
// so search engines can index every app without running JavaScript. In a
// browser the React app starts from the same HTML as any other page.

import fs from 'node:fs/promises';
import path from 'node:path';
import { PRODUCT_ID_RE, appPath } from '../../src/lib/appSeo.js';
import { injectIntoTemplate, relatedChart, renderAppBody, renderAppHead, renderMissingBody, renderMissingHead } from '../_appPage.js';

const BACKEND_HOST = process.env.DANSTORE_BACKEND_URL || 'https://danstore-218d.onrender.com';
const SHARED_SECRET = process.env.DANSTORE_API_SECRET || '';
const BACKEND_TIMEOUT_MS = 12000;

// Hosts this deployment answers on; the template is only ever fetched from one.
const TEMPLATE_HOSTS = new Set(
  ['danstore.kavangi.co.ke', process.env.VERCEL_URL, process.env.VERCEL_BRANCH_URL, process.env.VERCEL_PROJECT_PRODUCTION_URL]
    .filter(Boolean)
    .map((h) => h.toLowerCase()),
);

let template = null;

// The app shell: shipped with the function when vercel.json's includeFiles
// finds it, otherwise fetched once from this deployment. Not index.html,
// which holds the prerendered home page (scripts/prerender.mjs).
async function loadTemplate(req) {
  if (template) return template;
  for (const candidate of [path.join(process.cwd(), 'dist', 'app-shell.html'), path.join(process.cwd(), 'app-shell.html')]) {
    try {
      const html = await fs.readFile(candidate, 'utf8');
      if (html.includes('/assets/')) return (template = html);
    } catch {
      // Not shipped with the function; try the next source.
    }
  }
  const host = String(req.headers['x-forwarded-host'] || req.headers.host || '').toLowerCase();
  if (!TEMPLATE_HOSTS.has(host)) return null;
  try {
    const response = await fetch(`https://${host}/app-shell.html`, { signal: AbortSignal.timeout(5000) });
    const html = response.ok ? await response.text() : '';
    if (html.includes('<div id="root"></div>')) return (template = html);
  } catch (error) {
    console.error('App page: template fetch failed:', error?.message || error);
  }
  return null;
}

async function backendJson(pathAndQuery, req) {
  const headers = { accept: 'application/json', 'user-agent': 'DanStore-AppPage/1.0' };
  if (SHARED_SECRET) headers['x-danstore-secret'] = SHARED_SECRET;
  // Rate limiting is per visitor; attest the real one, as the API proxy does.
  const clientIp = req.headers['x-real-ip'] || String(req.headers['x-forwarded-for'] || '').split(',')[0].trim();
  if (clientIp) headers['x-danstore-client-ip'] = clientIp;
  const response = await fetch(`${BACKEND_HOST}${pathAndQuery}`, { headers, signal: AbortSignal.timeout(BACKEND_TIMEOUT_MS) });
  const body = await response.json().catch(() => null);
  return { status: response.status, body, cacheControl: response.headers.get('cache-control') || '' };
}

function send(res, status, html, cacheControl) {
  res.setHeader('content-type', 'text/html; charset=utf-8');
  res.setHeader('cache-control', cacheControl);
  return res.status(status).send(html);
}

export default async function handler(req, res) {
  const rawId = typeof req.query?.id === 'string' ? req.query.id : '';
  const html = await loadTemplate(req);

  if (!PRODUCT_ID_RE.test(rawId)) {
    const page = injectIntoTemplate(html, renderMissingHead(rawId.slice(0, 40)), renderMissingBody(rawId.slice(0, 40)));
    return send(res, 404, page ?? 'Not found', 'public, max-age=0, s-maxage=86400');
  }
  // One canonical address per app.
  const id = rawId.toUpperCase();
  if (rawId !== id) {
    res.setHeader('location', appPath(id));
    res.setHeader('cache-control', 'public, max-age=86400');
    return res.status(301).end();
  }

  if (!html) {
    // Without the template the app cannot start, so hand the visitor to the
    // regular details page instead of an empty one.
    console.error('App page: no app-shell.html template available');
    res.setHeader('location', `/query?id=${id}&type=ProductId`);
    res.setHeader('cache-control', 'no-store');
    return res.status(302).end();
  }

  let product;
  let popular = [];
  // The backend says no-store when it answered before the app's trailers were in
  // (or couldn't get them): that page is kept at the edge for seconds, not hours.
  let whole = true;
  try {
    // Most pages are apps, so that chart is asked for alongside the app. Only
    // awaited on an app's page: a game's page lists games, as the page does,
    // and never waits for a chart it won't show.
    const appsChart = backendJson(`/api/charts?chart=top-free&media=apps&size=24`, req).catch(() => null);
    const lookup = await backendJson(`/api/query?id=${id}&type=ProductId`, req);
    if (lookup.status === 404 || (lookup.status === 200 && lookup.body?.found === false)) {
      const page = injectIntoTemplate(html, renderMissingHead(id), renderMissingBody(id));
      return send(res, 404, page, 'public, max-age=0, s-maxage=3600');
    }
    if (lookup.status !== 200 || !lookup.body?.found) throw new Error(`backend returned ${lookup.status}`);
    product = lookup.body;
    whole = !/\bno-store\b/i.test(lookup.cacheControl);
    const related = relatedChart(product).media === 'games'
      ? await backendJson(`/api/charts?chart=top-free&media=games&size=24`, req).catch(() => null)
      : await appsChart;
    if (related?.status === 200 && Array.isArray(related.body?.results)) popular = related.body.results;
  } catch (error) {
    // The API is down or slow: serve the plain app (it retries on its own)
    // and tell crawlers to come back later rather than index an empty page.
    console.error(`App page ${id}: lookup failed:`, error?.message || error);
    res.setHeader('retry-after', '300');
    return send(res, 503, html, 'no-store');
  }

  const page = injectIntoTemplate(html, renderAppHead(product), renderAppBody(product, popular));
  // Each deployment has its own edge cache, so a new build never serves an
  // older build's asset names.
  return send(res, 200, page, whole ? 'public, max-age=0, s-maxage=21600, stale-while-revalidate=86400' : 'public, max-age=0, s-maxage=10');
}
