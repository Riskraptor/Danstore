// Server-side HTML for an app page (/product/:id). The function in
// api/app/[id].js fetches the app from the backend and uses these helpers to
// put the app's title, description, canonical URL and structured data into
// the app shell (the built index.html with an empty #root, saved as
// dist/app-shell.html), and a readable copy of the page into #root. Crawlers
// get real content without running JavaScript; in a browser React replaces
// #root on start-up and react-helmet takes over the tags marked data-rh.
//
// The copy is laid out like the page QueryTab.tsx draws, with the same
// words: they come from the same helpers (appFacts.js, heroColor.js), so
// what a crawler indexes is what a visitor reads.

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
  wingetCommand,
} from '../src/lib/appSeo.js';
import { WINGET_HELP, appFacts, danstoreLink, feedbackPath } from '../src/lib/appFacts.js';
import { heroStyle } from '../src/lib/heroColor.js';
import { mediaHeading, trailerLabel, watchPath } from '../src/lib/trailers.js';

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

/** A publisher's link: http(s) only, no credentials, as safeLinkUrl allows on the page. */
const linkUrl = (value) => {
  try {
    const url = new URL(String(value).trim());
    if ((url.protocol !== 'https:' && url.protocol !== 'http:') || url.username || url.password) return null;
    return url.toString();
  } catch {
    return null;
  }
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

const shell = (content) => `<div class="min-h-screen bg-background text-foreground">
  <header class="border-b border-border bg-background"><div class="container flex h-14 items-center gap-2"><a href="/" class="flex items-center gap-2 text-[15px] font-semibold"><img src="/favicon.svg" alt="" width="26" height="26" class="h-[26px] w-[26px]">DanStore</a></div></header>
  <main class="container pb-16 pt-8 sm:pt-10">${content}</main>
  <footer class="container border-t border-border py-6 text-xs text-muted-foreground">
    <nav class="flex flex-wrap gap-4"><a href="/">Search apps</a><a href="/packages">Package lookup</a><a href="/guides">Guides</a><a href="/about">About</a><a href="/privacy">Privacy</a></nav>
    <p class="mt-3">DanStore is an independent service and is not affiliated with, sponsored by, or endorsed by Microsoft Corporation.</p>
  </footer>
</div>`;

// Classes as the page's own Button component draws them (src/components/ui/button.tsx).
const BUTTON =
  'inline-flex h-10 items-center justify-center gap-2 whitespace-nowrap rounded-sm px-5 text-sm font-normal ring-offset-background focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring focus-visible:ring-offset-2 [&_svg]:size-4 [&_svg]:shrink-0';
const MAIN_BUTTON = `${BUTTON} basis-full bg-primary font-semibold text-primary-foreground hover:bg-primary-hover sm:basis-auto lg:basis-full`;
const STANDARD_BUTTON = `${BUTTON} border border-input bg-control text-foreground hover:bg-accent hover:text-accent-foreground`;

const ICON = 'xmlns="http://www.w3.org/2000/svg" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"';
const STAR = `<svg ${ICON} class="h-4 w-4 shrink-0 fill-warning text-warning"><path d="M11.525 2.295a.53.53 0 0 1 .95 0l2.31 4.679a2.123 2.123 0 0 0 1.595 1.16l5.166.756a.53.53 0 0 1 .294.904l-3.736 3.638a2.123 2.123 0 0 0-.611 1.878l.882 5.14a.53.53 0 0 1-.771.56l-4.618-2.428a2.122 2.122 0 0 0-1.973 0L6.396 21.01a.53.53 0 0 1-.77-.56l.881-5.139a2.122 2.122 0 0 0-.611-1.879L2.16 9.795a.53.53 0 0 1 .294-.906l5.165-.755a2.122 2.122 0 0 0 1.597-1.16z"/></svg>`;
const SHARE = `<svg ${ICON}><circle cx="18" cy="5" r="3"/><circle cx="6" cy="12" r="3"/><circle cx="18" cy="19" r="3"/><line x1="8.59" x2="15.42" y1="13.51" y2="17.49"/><line x1="15.41" x2="8.59" y1="6.51" y2="10.49"/></svg>`;
const MORE = `<svg ${ICON}><circle cx="12" cy="12" r="1"/><circle cx="19" cy="12" r="1"/><circle cx="5" cy="12" r="1"/></svg>`;
const FLAG = `<svg ${ICON} class="h-4 w-4"><path d="M4 15s1-1 4-1 5 2 8 2 4-1 4-1V3s-1 1-4 1-5-2-8-2-4 1-4 1z"/><line x1="4" x2="4" y1="22" y2="15"/></svg>`;
const CHEVRON = `<svg ${ICON} class="h-4 w-4 text-muted-foreground transition-transform group-open:rotate-180"><path d="m6 9 6 6 6-6"/></svg>`;

const SECTION_TITLE = 'text-subtitle text-foreground';

/**
 * The top of the page, as in the Store: icon, name, publisher and rating,
 * then Open in DanStore, Get packages, Share and the "…" menu (whose
 * Microsoft Store link needs the page's script, so it isn't here). Tinted
 * with the app's colour when it has a real one (heroColor.js).
 */
const renderHero = (product, facts) => {
  const tint = heroStyle(product);
  const style = tint
    ? ` style="${escapeHtml([`background-color:${tint.backgroundColor}`, ...Object.entries(tint.vars).map(([k, v]) => `${k}:${v}`)].join(';'))}"`
    : '';
  const icon = sized(product.logoImage || product.posterImage, 192);
  const { rating } = facts;
  // On a tint, links are underlined: their colour alone may not set them apart (QueryTab.tsx).
  const link = `text-primary-text hover:underline${tint ? ' underline underline-offset-2' : ''}`;
  return `<section data-testid="app-hero" class="rounded-lg border border-border p-5 sm:p-6 lg:sticky lg:top-20${tint ? ' text-foreground' : ' bg-card text-card-foreground'}" aria-labelledby="app-name"${style}>
        <div class="flex items-start gap-4 sm:gap-5 lg:flex-col lg:gap-4">
          ${icon ? `<div class="flex h-[88px] w-[88px] shrink-0 items-center justify-center overflow-hidden rounded-xl bg-muted/60"><img src="${escapeHtml(icon)}" alt="" width="88" height="88" class="h-full w-full object-contain p-[8%]"></div>` : ''}
          <div class="min-w-0 flex-1">
            <h1 id="app-name" class="break-words text-title text-foreground">${escapeHtml(facts.name)}</h1>
            ${facts.publisher ? `<a data-testid="app-publisher" href="/?q=${escapeHtml(encodeURIComponent(facts.publisher))}" class="mt-1 inline-block text-sm ${link}">${escapeHtml(facts.publisher)}</a>` : ''}
            ${rating ? `<p data-testid="app-rating" class="mt-2 flex flex-wrap items-center gap-x-1.5 text-sm text-foreground">${STAR}<span class="sr-only">Rated</span><span class="font-semibold">${escapeHtml(rating.value)}</span><span class="sr-only">out of 5</span>${rating.count ? `<span class="text-muted-foreground">${escapeHtml(rating.count)}</span>` : ''}</p>` : ''}
            ${facts.details.length ? `<p class="mt-1 text-sm text-muted-foreground">${escapeHtml(facts.details.join(' · '))}</p>` : ''}
          </div>
        </div>
        <div data-testid="app-actions" class="mt-5 flex flex-wrap gap-2">
          <a href="${escapeHtml(danstoreLink(facts.id))}" class="${MAIN_BUTTON}">Open in DanStore</a>
          <a href="/packages/${escapeHtml(facts.id)}?type=ProductId" class="${STANDARD_BUTTON} flex-1 sm:flex-none lg:flex-1">Get packages</a>
          <button type="button" class="${STANDARD_BUTTON}">${SHARE}Share</button>
          <button type="button" aria-label="More options" aria-haspopup="menu" aria-expanded="false" class="${STANDARD_BUTTON} w-10 px-0">${MORE}</button>
        </div>
        <p class="mt-4 text-xs text-muted-foreground">Don’t have DanStore yet? <a href="/windows" class="${link}">Get it for Windows</a></p>
      </section>`;
};

/** "Additional information", in the Store's grid, ending with Report this app. */
const renderAdditionalInfo = (product, facts) => {
  const term = (label) => `<dt class="text-sm font-semibold text-foreground">${escapeHtml(label)}</dt>`;
  const cells = facts.info.map(({ label, value }) => `<div>${term(label)}<dd class="mt-1 break-words text-sm text-muted-foreground">${escapeHtml(value)}</dd></div>`);
  const links = facts.links
    .map(({ label, url }) => ({ label, href: linkUrl(url) }))
    .filter((link) => link.href)
    .map(({ label, href }) => `<li><a href="${escapeHtml(href)}" rel="noopener noreferrer nofollow" class="text-primary-text hover:underline">${escapeHtml(label)}</a></li>`);
  if (links.length) cells.push(`<div>${term('Publisher info')}<dd class="mt-1 text-sm"><ul class="space-y-1">${links.join('')}</ul></dd></div>`);
  if (facts.permissions.length) {
    cells.push(
      `<div>${term('This app can')}<dd class="mt-1 text-sm text-muted-foreground"><ul class="space-y-1">${facts.permissions.map((p) => `<li>${escapeHtml(p)}</li>`).join('')}</ul></dd></div>`,
    );
  }
  cells.push(`<div>${term('Product ID')}<dd class="mt-1 flex items-center gap-1"><span data-testid="product-id" class="select-all font-mono text-sm text-foreground">${escapeHtml(facts.id)}</span></dd></div>`);
  const identifiers = facts.identifiers
    .map(({ label, value }) => `<div class="min-w-0"><p class="text-xs text-muted-foreground">${escapeHtml(label)}</p><p class="mt-0.5 break-all font-mono text-[0.8125rem] text-foreground">${escapeHtml(value)}</p></div>`)
    .join('');
  return `<section aria-labelledby="additional-info-heading" class="fluent-card p-5 sm:p-6">
          <h2 id="additional-info-heading" class="${SECTION_TITLE}">Additional information</h2>
          <dl class="mt-4 grid grid-cols-2 gap-x-4 gap-y-5 sm:gap-x-6 xl:grid-cols-3">${cells.join('')}</dl>
          ${identifiers ? `<details class="group mt-6 border-t border-border pt-5"><summary class="flex cursor-pointer list-none items-center gap-2 rounded-sm text-sm font-semibold text-foreground focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring [&::-webkit-details-marker]:hidden">Technical details${CHEVRON}</summary><div class="mt-3 grid gap-4 md:grid-cols-2">${identifiers}</div></details>` : ''}
          <a href="${escapeHtml(feedbackPath(product))}" class="mt-6 inline-flex items-center gap-2 text-sm text-primary-text hover:underline">${FLAG}Report this app</a>
        </section>`;
};

/**
 * The chart beside an app, as QueryTab.tsx's product view picks it: a
 * game's page shows popular games, any other app's popular apps.
 */
export const relatedChart = (product) =>
  String(product?.productKind ?? '').toLowerCase() === 'game'
    ? { media: 'games', title: 'Popular games on the Store' }
    : { media: 'apps', title: 'Popular apps on the Store' };

/** The play mark on a trailer's picture (lucide's "play"). */
const PLAY_ICON =
  '<svg xmlns="http://www.w3.org/2000/svg" width="20" height="20" viewBox="0 0 24 24" fill="currentColor" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><polygon points="6 3 20 12 6 21 6 3"/></svg>';

/**
 * The app page itself, without the site's header and footer: what
 * QueryTab.tsx's product view shows, in the same order and words.
 */
export const renderAppArticle = (product, popular = []) => {
  const facts = appFacts(product);
  const id = facts.id;
  // As the page does: the short description only when there is no description at all.
  const description = descriptionText(product.description ?? product.shortDescription, 6000);
  const screenshots = (Array.isArray(product.images) ? product.images : [])
    .filter((image) => String(image?.purpose ?? '').toLowerCase() === 'screenshot')
    .map((image) => sized(image.url, 640))
    .filter(Boolean)
    .slice(0, 10);
  // Pictures that link to DanStore's trailer page; no player here. Numbered
  // over the whole list, as the page and the Windows app number them.
  const allTrailers = Array.isArray(product.trailers) ? product.trailers : [];
  const trailers = allTrailers
    .map((trailer, i) => ({ n: i + 1, src: sized(trailer?.image, 640) }))
    .filter((trailer) => trailer.src);
  const media = [
    ...trailers.map(
      ({ n, src }) =>
        `<li class="shrink-0"><a href="${escapeHtml(watchPath(id, n))}" aria-label="${escapeHtml(`Play ${trailerLabel(n, allTrailers.length).toLowerCase()}: ${facts.name}`)}" class="relative block overflow-hidden rounded-md border border-border"><img src="${escapeHtml(src)}" alt="" loading="lazy" class="h-40 sm:h-52"><span class="absolute inset-0 flex items-center justify-center" aria-hidden="true"><span class="flex h-12 w-12 items-center justify-center rounded-full bg-black/60 text-white">${PLAY_ICON}</span></span></a></li>`,
    ),
    ...screenshots.map((src, i) => `<li class="shrink-0"><img src="${escapeHtml(src)}" alt="${escapeHtml(`${facts.name} screenshot ${i + 1}`)}" loading="lazy" class="h-40 rounded-md border border-border sm:h-52"></li>`),
  ];
  const related = popular
    .filter((app) => app && typeof app.productId === 'string' && app.productId.toUpperCase() !== id)
    .slice(0, 24)
    .map((app) => `<li><a href="${escapeHtml(appPath(app.productId))}" class="block truncate rounded-md px-2.5 py-2 text-sm hover:bg-accent">${escapeHtml(clip(app.title, 80) || app.productId)}</a></li>`)
    .join('');

  return `<article class="grid items-start gap-6 lg:grid-cols-[minmax(300px,340px)_minmax(0,1fr)] lg:gap-8">
      ${renderHero(product, facts)}
      <div class="min-w-0 space-y-6">
        ${media.length ? `<section aria-labelledby="screenshots-heading"><h2 id="screenshots-heading" class="${SECTION_TITLE}">${mediaHeading(trailers.length, screenshots.length)}</h2><ul class="scrollbar-none mt-3 flex gap-3 overflow-x-auto pb-1">${media.join('')}</ul></section>` : ''}
        ${description ? `<section aria-labelledby="description-heading" class="fluent-card p-5 sm:p-6"><h2 id="description-heading" class="${SECTION_TITLE}">Description</h2><p class="mt-3 whitespace-pre-line text-body leading-relaxed text-foreground">${escapeHtml(description)}</p></section>` : ''}
        <section aria-labelledby="install-heading" class="fluent-card p-5 sm:p-6">
          <h2 id="install-heading" class="${SECTION_TITLE}">Install with winget</h2>
          <div class="mt-3 flex items-center gap-2 rounded-md border border-border bg-muted/50 py-1.5 pl-3.5 pr-1.5"><code class="min-w-0 flex-1 overflow-x-auto whitespace-nowrap font-mono text-[0.8125rem] text-foreground">${escapeHtml(wingetCommand(id))}</code></div>
          <p class="mt-2.5 text-[0.8125rem] leading-relaxed text-muted-foreground">${escapeHtml(WINGET_HELP)}</p>
        </section>
        ${renderAdditionalInfo(product, facts)}
        ${related ? `<section aria-labelledby="related-apps" class="fluent-card"><h2 id="related-apps" class="border-b border-border px-4 py-3 text-sm font-semibold">${escapeHtml(relatedChart(product).title)}</h2><ol class="grid gap-x-2 p-1.5 sm:grid-cols-2">${related}</ol></section>` : ''}
      </div>
    </article>`;
};

/** A readable copy of the app page for #root. */
export const renderAppBody = (product, popular = []) => shell(renderAppArticle(product, popular));

export const renderMissingBody = (productId) =>
  shell(`<h1 class="text-2xl font-semibold">App not found</h1>
    <p class="mt-2 text-sm">No Microsoft Store app has the ID <code>${escapeHtml(productId)}</code>. <a href="/" class="text-primary-text hover:underline">Search for an app</a>.</p>`);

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
