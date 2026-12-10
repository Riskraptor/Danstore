import { GUIDES } from './guides';

/**
 * Pages with fixed content: scripts/prerender.mjs renders each to
 * dist/<path>.html, and vercel.json's rewrites serve them. Anything else
 * that isn't an app route gets 404.html with a 404 status. A unit test
 * (routing.test.ts) checks the two lists agree.
 */
export const STATIC_PAGES = [
  '/packages',
  '/query',
  '/convert',
  '/donate',
  '/windows',
  '/about',
  '/contact',
  '/feedback',
  '/privacy',
  '/terms',
  '/disclaimer',
  '/copyright',
  '/affiliate-disclosure',
  '/guides',
  ...GUIDES.map((g) => `/guides/${g.slug}`),
];
