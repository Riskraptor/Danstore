/* eslint-disable react-refresh/only-export-components -- a build-time entry point, never hot-reloaded */
// Build-time rendering of the site's static pages (scripts/prerender.mjs).
// Each page's HTML file then carries its own title, description, canonical
// link and content, so link previews (WhatsApp, X, Facebook, LinkedIn) and
// crawlers that don't run JavaScript see that page instead of the homepage.
// In the browser React hydrates this HTML (src/main.tsx): the tree below must
// render exactly what App renders there, and anything that depends on the
// visitor's browser waits until hydration is over (src/lib/hydration.ts).
import { renderToString } from 'react-dom/server';
import { StaticRouter } from 'react-router-dom/server';
import { HelmetProvider, type HelmetServerState } from 'react-helmet-async';
import { AppProviders, AppRoutes } from './App';
import { GUIDES } from './content/guides';
import { PAGE_UPDATED } from './content/pageDates';
import { SITE } from './lib/site';

export { STATIC_PAGES } from './content/staticPages';

/** An address no route matches: renders the "page not found" page for 404.html. */
export const NOT_FOUND_PATH = '/__not-found__';

export interface RenderedPage {
  /** Title, meta, link and JSON-LD tags, each marked data-rh. */
  head: string;
  /** Markup for #root. */
  body: string;
}

export const render = (path: string): RenderedPage => {
  const helmetContext: { helmet?: HelmetServerState } = {};
  const body = renderToString(
    <HelmetProvider context={helmetContext}>
      <AppProviders>
        <StaticRouter location={path}>
          <AppRoutes />
        </StaticRouter>
      </AppProviders>
    </HelmetProvider>,
  );
  const helmet = helmetContext.helmet;
  const head = helmet ? [helmet.title, helmet.meta, helmet.link, helmet.script].map((part) => part.toString()).filter(Boolean).join('\n  ') : '';
  return { head, body };
};

interface SitemapEntry {
  path: string;
  /** ISO date the page last changed. */
  lastmod: string;
  changefreq: 'weekly' | 'monthly' | 'yearly';
  priority: string;
}

/**
 * sitemap.xml's entries. Content pages report when their text last changed;
 * the tools and the guides index change with every release, so they report
 * the build date.
 */
export const sitemapEntries = (buildDate: string): SitemapEntry[] => {
  const newestGuide = GUIDES.map((g) => g.updated).sort().at(-1) ?? buildDate;
  const legal = (path: keyof typeof PAGE_UPDATED, priority = '0.3'): SitemapEntry => ({
    path,
    lastmod: PAGE_UPDATED[path],
    changefreq: 'yearly',
    priority,
  });
  return [
    { path: '/', lastmod: buildDate, changefreq: 'weekly', priority: '1.0' },
    { path: '/packages', lastmod: buildDate, changefreq: 'weekly', priority: '0.8' },
    { path: '/query', lastmod: buildDate, changefreq: 'weekly', priority: '0.8' },
    { path: '/convert', lastmod: buildDate, changefreq: 'weekly', priority: '0.8' },
    { path: '/windows', lastmod: PAGE_UPDATED['/windows'], changefreq: 'monthly', priority: '0.8' },
    { path: '/guides', lastmod: newestGuide, changefreq: 'weekly', priority: '0.7' },
    ...GUIDES.map((g): SitemapEntry => ({ path: `/guides/${g.slug}`, lastmod: g.updated, changefreq: 'monthly', priority: '0.7' })),
    { ...legal('/about', '0.5'), changefreq: 'monthly' },
    { ...legal('/contact', '0.5'), changefreq: 'monthly' },
    { ...legal('/feedback', '0.4'), changefreq: 'monthly' },
    legal('/privacy'),
    legal('/terms'),
    legal('/disclaimer'),
    legal('/copyright'),
    legal('/affiliate-disclosure'),
    { ...legal('/donate', '0.4'), changefreq: 'monthly' },
  ];
};

export const renderSitemap = (buildDate: string): string => {
  const urls = sitemapEntries(buildDate).map(
    (e) =>
      `  <url><loc>${SITE.url}${e.path}</loc><lastmod>${e.lastmod}</lastmod><changefreq>${e.changefreq}</changefreq><priority>${e.priority}</priority></url>`,
  );
  return `<?xml version="1.0" encoding="UTF-8"?>\n<urlset xmlns="http://www.sitemaps.org/schemas/sitemap/0.9">\n${urls.join('\n')}\n</urlset>\n`;
};
