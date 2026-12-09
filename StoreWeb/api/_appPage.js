// Server-side HTML for an app page (/product/:id). The function in
// api/app/[id].js fetches the app from the backend and uses these helpers to
// put the app's title, description, canonical URL and structured data into
// the app shell (the built index.html with an empty #root, saved as
// dist/app-shell.html), and a readable copy of the page into #root. Crawlers
// get real content without running JavaScript; in a browser React replaces
// #root on start-up and react-helmet takes over the tags marked data-rh.

import {
  SITE_URL,
  appDescription,
  appImage,
  appJsonLd,
  appPath,
  appTitle,
  clip,
  descriptionText,
  httpsUrl,
  storePageUrl,
  versionOf,
  wingetCommand,
} from '../src/lib/appSeo.js';

/** Escapes text for HTML element content and quoted attribute values. */
export const escapeHtml = (value) =>
  String(value ?? '')
    .replace(/&/g, '&amp;')
    .replace(/</g, '&lt;')
    .replace(/>/g, '&gt;')
    .replace(/"/g, '&quot;')
    .replace(/'/g, '&#39;');

/** JSON that is safe inside a <script> element (no "</script>" or "<!--" breakout). */
export const jsonForScript = (value) =>
  JSON.stringify(value)
    .replace(/</g, '\\u003c')
    .replace(/>/g, '\\u003e')
    .replace(/&/g, '\\u0026')
    .replace(/\u2028/g, '\\u2028')
    .replace(/\u2029/g, '\\u2029');

const RESIZABLE_IMAGE_HOSTS = ['store-images.s-microsoft.com', 'images-eds-ssl.xboxlive.com'];

/** Store art is often 2000px+; its image host takes a width, like the app's sizedImageUrl. */
const sized = (value, px) => {
  const safe = httpsUrl(value);
  if (!safe) return null;
  const url = new URL(safe);
  if (!RESIZABLE_IMAGE_HOSTS.includes(url.hostname) || url.searchParams.has('w')) return safe;
  url.searchParams.set('w', String(px));
  return url.toString();
};

const formatDate = (value) => {
  if (typeof value !== 'string') return null;
  const date = new Date(value);
  if (Number.isNaN(date.getTime()) || date.getUTCFullYear() < 1990) return null;
  return date.toLocaleDateString('en-GB', { year: 'numeric', month: 'short', day: 'numeric', timeZone: 'UTC' });
};

const formatBytes = (bytes) => {
  if (typeof bytes !== 'number' || !(bytes > 0)) return null;
  const units = ['B', 'KB', 'MB', 'GB'];
  let value = bytes;
  let unit = 0;
  while (value >= 1024 && unit < units.length - 1) {
    value /= 1024;
    unit++;
  }
  return `${value.toFixed(unit === 0 ? 0 : 1)} ${units[unit]}`;
};

const describePrice = (product) => {
  if (typeof product.displayPrice === 'string' && product.displayPrice.trim()) return clip(product.displayPrice, 24);
  if (product.price && product.price.amount === 0) return 'Free';
  return null;
};

/**
 * The head tags for an app page. Each carries data-rh so react-helmet
 * replaces it with its own copy once the app starts.
 */
export const renderAppHead = (product) => {
  const id = String(product.productId).toUpperCase();
  const title = `${appTitle(product)} | DanStore`;
  const description = appDescription(product);
  const url = `${SITE_URL}${appPath(id)}`;
  const image = appImage(product);
  const tags = [
    `<title>${escapeHtml(title)}</title>`,
    `<meta name="description" content="${escapeHtml(description)}" data-rh="true">`,
    `<meta name="robots" content="index, follow" data-rh="true">`,
    `<link rel="canonical" href="${escapeHtml(url)}" data-rh="true">`,
    `<meta property="og:site_name" content="DanStore" data-rh="true">`,
    `<meta property="og:type" content="website" data-rh="true">`,
    `<meta property="og:title" content="${escapeHtml(title)}" data-rh="true">`,
    `<meta property="og:description" content="${escapeHtml(description)}" data-rh="true">`,
    `<meta property="og:url" content="${escapeHtml(url)}" data-rh="true">`,
    `<meta property="og:image" content="${escapeHtml(image)}" data-rh="true">`,
    `<meta name="twitter:card" content="summary" data-rh="true">`,
    `<meta name="twitter:title" content="${escapeHtml(title)}" data-rh="true">`,
    `<meta name="twitter:description" content="${escapeHtml(description)}" data-rh="true">`,
    `<meta name="twitter:image" content="${escapeHtml(image)}" data-rh="true">`,
    ...appJsonLd(product).map((node) => `<script type="application/ld+json" data-rh="true">${jsonForScript(node)}</script>`),
  ];
  return tags.join('\n  ');
};

/** Head tags for an app that does not exist: kept out of the index. */
export const renderMissingHead = (productId) =>
  [
    `<title>App not found | DanStore</title>`,
    `<meta name="robots" content="noindex, follow" data-rh="true">`,
    `<meta name="description" content="${escapeHtml(`No Microsoft Store app has the ID ${productId}.`)}" data-rh="true">`,
  ].join('\n  ');

const fact = (label, value) =>
  value ? `<div class="rounded-lg border border-border px-3 py-2"><dt class="text-xs text-muted-foreground">${escapeHtml(label)}</dt><dd class="text-sm">${escapeHtml(value)}</dd></div>` : '';

const shell = (content) => `<div class="min-h-screen bg-background text-foreground">
  <header class="border-b border-border bg-background"><div class="container flex h-14 items-center gap-2"><a href="/" class="flex items-center gap-2 text-[15px] font-semibold tracking-[-0.02em]"><img src="/favicon.svg" alt="" width="26" height="26" class="h-[26px] w-[26px]">DanStore</a></div></header>
  <main class="container py-6">${content}</main>
  <footer class="container border-t border-border py-6 text-xs text-muted-foreground">
    <nav class="flex flex-wrap gap-4"><a href="/">Search apps</a><a href="/packages">Package lookup</a><a href="/guides">Guides</a><a href="/about">About</a><a href="/privacy">Privacy</a></nav>
    <p class="mt-3">DanStore is an independent service and is not affiliated with, sponsored by, or endorsed by Microsoft Corporation.</p>
  </footer>
</div>`;

/** A readable copy of the app page for #root. */
export const renderAppBody = (product, popular = []) => {
  const id = String(product.productId).toUpperCase();
  const name = clip(product.title, 160) || id;
  const developer = clip(product.developer, 100);
  const publisher = clip(product.publisher, 100);
  const description = descriptionText(product.description || product.shortDescription, 4000);
  const icon = sized(product.logoImage || product.posterImage, 192);
  const screenshots = (Array.isArray(product.images) ? product.images : [])
    .filter((image) => String(image?.purpose ?? '').toLowerCase() === 'screenshot')
    .map((image) => sized(image.url, 640))
    .filter(Boolean)
    .slice(0, 4);
  const facts = [
    fact('Category', clip(product.category, 60) || (String(product.productKind).toLowerCase() === 'game' ? 'Game' : null)),
    fact('Price', describePrice(product)),
    fact('Publisher', publisher || developer),
    fact('Version', versionOf(product.currentPackage)),
    fact('Updated', formatDate(product.lastUpdated ?? product.lastModified)),
    fact('Released', formatDate(product.releaseDate)),
    fact('Architectures', Array.isArray(product.architectures) ? product.architectures.join(', ') : null),
    fact('Download size', formatBytes(product.downloadSize)),
    fact('Installation', product.isWin32 ? 'Publisher installer (exe/msi)' : 'MSIX package'),
  ].join('');
  const identifiers = [
    ['Product ID', id],
    ['Package family name', product.packageFamilyName],
    ['Windows Update category ID', product.wuCategoryId],
  ]
    .filter(([, value]) => typeof value === 'string' && value)
    .map(([label, value]) => `<li><span class="text-muted-foreground">${escapeHtml(label)}:</span> <code>${escapeHtml(value)}</code></li>`)
    .join('');
  const related = popular
    .filter((app) => app && typeof app.productId === 'string' && app.productId.toUpperCase() !== id)
    .slice(0, 24)
    .map((app) => `<li><a href="${escapeHtml(appPath(app.productId))}" class="hover:underline">${escapeHtml(clip(app.title, 80) || app.productId)}</a></li>`)
    .join('');

  return shell(`
    <nav aria-label="Breadcrumb" class="mb-4 text-xs text-muted-foreground"><a href="/">DanStore</a> › <span>${escapeHtml(name)}</span></nav>
    <article class="space-y-6">
      <div class="flex items-center gap-4">
        ${icon ? `<img src="${escapeHtml(icon)}" alt="${escapeHtml(name)} icon" width="96" height="96" class="h-24 w-24 rounded-2xl border border-border">` : ''}
        <div>
          <h1 class="text-2xl font-semibold tracking-tight">${escapeHtml(name)}</h1>
          ${developer || publisher ? `<p class="text-sm text-muted-foreground">by ${escapeHtml(developer || publisher)}</p>` : ''}
        </div>
      </div>
      <p class="flex flex-wrap gap-3 text-sm">
        <a href="/packages/${escapeHtml(id)}" class="font-medium text-primary hover:underline">Get the package files</a>
        <a href="${escapeHtml(storePageUrl(id))}" rel="noopener" class="text-primary hover:underline">Microsoft Store page</a>
      </p>
      ${description ? `<section><h2 class="mb-2 text-lg font-semibold">About ${escapeHtml(name)}</h2><p class="whitespace-pre-line text-sm leading-relaxed">${escapeHtml(description)}</p></section>` : ''}
      ${facts ? `<section><h2 class="mb-2 text-lg font-semibold">Details</h2><dl class="grid grid-cols-1 gap-2 sm:grid-cols-2">${facts}</dl></section>` : ''}
      <section>
        <h2 class="mb-2 text-lg font-semibold">Install with winget</h2>
        <pre class="overflow-x-auto rounded-lg border border-border bg-muted p-3 text-sm"><code>${escapeHtml(wingetCommand(id))}</code></pre>
      </section>
      ${identifiers ? `<section><h2 class="mb-2 text-lg font-semibold">Identifiers</h2><ul class="space-y-1 text-sm">${identifiers}</ul></section>` : ''}
      ${screenshots.length ? `<section><h2 class="mb-2 text-lg font-semibold">Screenshots</h2><div class="flex gap-3 overflow-x-auto">${screenshots.map((src, i) => `<img src="${escapeHtml(src)}" alt="${escapeHtml(`${name} screenshot ${i + 1}`)}" loading="lazy" class="h-40 rounded-lg border border-border">`).join('')}</div></section>` : ''}
      ${related ? `<section><h2 class="mb-2 text-lg font-semibold">Popular on the Microsoft Store</h2><ul class="grid grid-cols-2 gap-1 text-sm sm:grid-cols-3">${related}</ul></section>` : ''}
    </article>`);
};

export const renderMissingBody = (productId) =>
  shell(`<h1 class="text-2xl font-semibold tracking-tight">App not found</h1>
    <p class="mt-2 text-sm">No Microsoft Store app has the ID <code>${escapeHtml(productId)}</code>. <a href="/" class="text-primary hover:underline">Search for an app</a>.</p>`);

/**
 * Puts the page's head tags and #root content into the app shell (the built
 * index.html with an empty #root), dropping the generic tags it was built
 * with (marked data-rh="true"). Returns null when the template is not that
 * shell.
 */
export const injectIntoTemplate = (template, head, body) => {
  if (typeof template !== 'string' || !template.includes('<div id="root"></div>') || !template.includes('</head>')) return null;
  return template
    .replace(/<title>[\s\S]*?<\/title>\s*/i, '')
    .replace(/<(?:meta|link)\b[^>]*\bdata-rh="true"[^>]*>\s*/gi, '')
    // The no-JavaScript fallback has its own <h1>; the page now has real content.
    .replace(/<noscript>[\s\S]*?<\/noscript>\s*/i, '')
    // Replacer functions, so "$&" and friends in app text stay literal.
    .replace('</head>', () => `  ${head}\n</head>`)
    .replace('<div id="root"></div>', () => `<div id="root">${body}</div>`);
};
