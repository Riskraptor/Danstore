// Central site metadata: single source of truth for SEO, footer, legal
// pages and structured data. Keep facts here truthful; never invent legal
// entities, addresses, or affiliations.

export const SITE = {
  name: 'DanStore',
  // Tagline used across metadata and the homepage H1.
  tagline: 'Download Microsoft Store apps as package files',
  url: 'https://danstore.kavangi.co.ke',
  description:
    'Search the Microsoft Store, look up any app’s IDs, and download the MSIX and APPX files Microsoft publishes for it, straight from Microsoft’s servers.',
  author: 'Daniel Mwendwa',
  // Public contact channel already published by the project owner.
  whatsapp: '+254715417220',
  whatsappUrl: 'https://wa.me/254715417220',
  // Public Ko-fi page for donations (ko-fi.com/dkavangi). The backend's
  // setting wins when it answers; this lets the button show straight away.
  kofiUsername: 'dkavangi',
  // Independence statement: required wherever affiliation could be implied.
  independence:
    'DanStore is an independent service and is not affiliated with, sponsored by, or endorsed by Microsoft Corporation. Windows, Microsoft Store, and related product names are trademarks of Microsoft Corporation, used here for descriptive purposes only.',
  // Year the project has been publicly available (used in the footer).
  since: 2026,
} as const;

export const absoluteUrl = (path = ''): string => {
  if (!path) return SITE.url;
  return `${SITE.url}${path.startsWith('/') ? path : `/${path}`}`;
};
