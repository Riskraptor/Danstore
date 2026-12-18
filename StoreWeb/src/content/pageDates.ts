/**
 * When each content page's text last changed (ISO dates). The pages show
 * these dates and sitemap.xml reports them, so change the entry whenever a
 * page's wording changes. Guides carry their own date in guides.tsx.
 */
export const PAGE_UPDATED = {
  '/about': '2026-10-25',
  '/contact': '2026-12-10',
  '/feedback': '2026-12-11',
  '/privacy': '2026-12-18',
  '/terms': '2026-08-19',
  '/disclaimer': '2026-08-19',
  '/copyright': '2026-08-19',
  '/affiliate-disclosure': '2026-08-19',
  '/donate': '2026-12-18',
  '/windows': '2026-12-16',
} as const;

export type DatedPage = keyof typeof PAGE_UPDATED;

/** "2026-08-19" → "August 2026". */
export const formatMonth = (iso: string): string =>
  new Date(`${iso}T00:00:00Z`).toLocaleDateString('en-GB', { month: 'long', year: 'numeric', timeZone: 'UTC' });
