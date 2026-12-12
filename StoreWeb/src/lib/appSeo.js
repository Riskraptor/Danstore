// How an app page describes itself to search engines. Shared by the product
// page (through react-helmet) and the Vercel function that pre-renders
// /product/:id for crawlers (api/_appPage.js), so the HTML Google fetches
// and the page the app renders always agree. Plain JavaScript so the
// function can import it without a build step.

export const SITE_URL = 'https://danstore.kavangi.co.ke';

/** Microsoft Store product IDs: 9 + 11 characters (MSIX), XP + 12 (Win32) or CFQ7TTC0 + 4 (memberships such as Microsoft 365). */
export const PRODUCT_ID_RE = /^(?:9[A-Z0-9]{11}|XP[A-Z0-9]{12}|CFQ7TTC0[A-Z0-9]{4})$/i;

/** The canonical address of an app's page. */
export const appPath = (productId) => `/product/${String(productId).toUpperCase()}`;

export const storePageUrl = (productId) => `https://apps.microsoft.com/detail/${String(productId).toUpperCase()}`;

/** Installs the app from the Store's own winget source (MSIX and Win32 apps alike). */
export const wingetCommand = (productId) => `winget install --id ${String(productId).toUpperCase()} --source msstore`;

/** Collapses whitespace and cuts at a word boundary, ending with an ellipsis when cut. */
export const clip = (value, max) => {
  if (typeof value !== 'string') return '';
  const text = value.replace(/\s+/g, ' ').trim();
  if (text.length <= max) return text;
  const cut = text.slice(0, max - 1);
  const space = cut.lastIndexOf(' ');
  return `${(space > max * 0.6 ? cut.slice(0, space) : cut).replace(/[\s,.;:–-]+$/, '')}…`;
};

/**
 * An app's description for display (white-space: pre-line): keeps its
 * paragraphs whatever the line endings, drops divider lines such as
 * "-------", and caps the length.
 */
export const descriptionText = (value, max) => {
  if (typeof value !== 'string') return '';
  const text = value
    .replace(/\r\n?/g, '\n')
    .split('\n')
    .map((line) => line.replace(/\s+/g, ' ').trim())
    .filter((line) => !/^[\s\-_=*~.·•]{3,}$/.test(line))
    .join('\n')
    .replace(/\n{3,}/g, '\n\n')
    .trim();
  return text.length <= max ? text : `${text.slice(0, max - 1).trimEnd()}…`;
};

const nameOf = (product) => clip(product?.title, 120) || String(product?.productId ?? '').toUpperCase();

// Store categories mapped to the application categories schema.org defines.
// First match wins, so the more specific patterns come first.
const CATEGORIES = [
  [/game/i, 'GameApplication'],
  [/developer/i, 'DeveloperApplication'],
  [/design/i, 'DesignApplication'],
  [/social|communication/i, 'SocialNetworkingApplication'],
  [/photo|video|music|multimedia/i, 'MultimediaApplication'],
  [/entertainment/i, 'EntertainmentApplication'],
  [/education|kids/i, 'EducationalApplication'],
  [/health|fitness|medical/i, 'HealthApplication'],
  [/finance/i, 'FinanceApplication'],
  [/security/i, 'SecurityApplication'],
  [/shopping/i, 'ShoppingApplication'],
  [/travel|navigation/i, 'TravelApplication'],
  [/sports/i, 'SportsApplication'],
  [/lifestyle|food/i, 'LifestyleApplication'],
  [/book|reference|news|weather/i, 'ReferenceApplication'],
  [/personali[sz]ation/i, 'DesktopEnhancementApplication'],
  [/productivity|business/i, 'BusinessApplication'],
  [/utilit|tools/i, 'UtilitiesApplication'],
];

export const appCategory = (product) => {
  if (String(product?.productKind ?? '').toLowerCase() === 'game') return 'GameApplication';
  const category = String(product?.category ?? '');
  const match = CATEGORIES.find(([pattern]) => pattern.test(category));
  return match ? match[1] : 'UtilitiesApplication';
};

/** Page title (the SEO component adds " | DanStore"). */
export const appTitle = (product) => `${nameOf(product)} for Windows: packages, installer & Product ID`;

/** Meta description: the app's own summary, or a factual sentence about the page. */
export const appDescription = (product) => {
  const own = clip(product?.shortDescription || product?.description, 155);
  if (own) return own;
  const by = clip(product?.publisher || product?.developer, 60);
  return `${nameOf(product)}${by ? ` by ${by}` : ''} on the Microsoft Store: package files, installers, the winget command and every Store identifier.`;
};

/**
 * An http(s) URL as https, or undefined. Microsoft's catalogue returns image
 * URLs as "http://" or protocol-relative "//"; its image host serves https.
 */
export const httpsUrl = (value) => {
  if (typeof value !== 'string') return undefined;
  const trimmed = value.trim();
  try {
    const url = new URL(trimmed.startsWith('//') ? `https:${trimmed}` : trimmed);
    if (url.protocol !== 'https:' && url.protocol !== 'http:') return undefined;
    url.protocol = 'https:';
    return url.toString();
  } catch {
    return undefined;
  }
};

/** The app's icon or poster, for og:image and structured data. */
export const appImage = (product) =>
  httpsUrl(product?.logoImage) ?? httpsUrl(product?.posterImage) ?? httpsUrl(product?.boxArtImage) ?? `${SITE_URL}/pwa-512x512.png`;

const isoDate = (value) => {
  if (typeof value !== 'string') return undefined;
  const date = new Date(value);
  // DisplayCatalog uses 0001-01-01 for "unknown".
  return Number.isNaN(date.getTime()) || date.getUTCFullYear() < 1990 ? undefined : date.toISOString().slice(0, 10);
};

/** Version from a package full name ("Name_1.2.3.0_x64__hash"). */
export const versionOf = (packageFullName) => {
  const parts = typeof packageFullName === 'string' ? packageFullName.split('_') : [];
  return parts.length === 5 ? parts[1] : undefined;
};

const organization = (name) => (name ? { '@type': 'Organization', name } : undefined);

/**
 * Structured data for an app page: the app itself and the breadcrumb trail.
 * It deliberately carries no aggregateRating: the ratings belong to the
 * Microsoft Store, and Google's policy forbids marking up ratings collected
 * by another site.
 */
export const appJsonLd = (product) => {
  const id = String(product.productId).toUpperCase();
  const url = `${SITE_URL}${appPath(id)}`;
  const name = nameOf(product);
  const price = product.price && typeof product.price.amount === 'number' && product.price.currency
    ? { '@type': 'Offer', price: product.price.amount, priceCurrency: product.price.currency }
    : undefined;
  const app = {
    '@context': 'https://schema.org',
    '@type': 'SoftwareApplication',
    name,
    url,
    description: clip(product.shortDescription || product.description, 300) || undefined,
    applicationCategory: appCategory(product),
    operatingSystem: 'Windows',
    image: appImage(product),
    author: organization(clip(product.developer, 100)),
    publisher: organization(clip(product.publisher, 100)),
    softwareVersion: versionOf(product.currentPackage),
    datePublished: isoDate(product.releaseDate),
    dateModified: isoDate(product.lastUpdated ?? product.lastModified),
    installUrl: storePageUrl(id),
    sameAs: storePageUrl(id),
    offers: price,
  };
  const breadcrumbs = {
    '@context': 'https://schema.org',
    '@type': 'BreadcrumbList',
    itemListElement: [
      { '@type': 'ListItem', position: 1, name: 'DanStore', item: `${SITE_URL}/` },
      { '@type': 'ListItem', position: 2, name, item: url },
    ],
  };
  // Drop empty fields so the markup only states what is known.
  return [JSON.parse(JSON.stringify(app)), breadcrumbs];
};
