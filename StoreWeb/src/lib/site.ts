// Central site metadata — single source of truth for SEO, footer, legal
// pages and structured data. Keep facts here truthful; never invent legal
// entities, addresses, or affiliations.

export const SITE = {
  name: 'DanStore',
  // Tagline used across metadata and the homepage H1.
  tagline: 'Independent Windows App Explorer & Package Tools',
  url: 'https://danstore-ms.vercel.app',
  description:
    'DanStore is an independent Windows application discovery and package-information platform. Search apps, look up package details, resolve Product IDs and convert Microsoft Store identifiers — with links to official sources.',
  author: 'Daniel Mwendwa',
  // Public contact channel already published by the project owner.
  whatsapp: '+254715417220',
  whatsappUrl: 'https://wa.me/254715417220',
  // Independence statement — required wherever affiliation could be implied.
  independence:
    'DanStore is an independent service and is not affiliated with, sponsored by, or endorsed by Microsoft Corporation. Windows, Microsoft Store, and related product names are trademarks of Microsoft Corporation, used here for descriptive purposes only.',
  // Year the project has been publicly available (used in the footer).
  since: 2026,
} as const;

export const absoluteUrl = (path = ''): string => {
  if (!path) return SITE.url;
  return `${SITE.url}${path.startsWith('/') ? path : `/${path}`}`;
};
