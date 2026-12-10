// What an app's page says about the app, in words: the hero's rating and
// details line, and the rows of "Additional information". Shared by the
// product page (src/components/QueryTab.tsx) and its server-rendered copy
// (api/_appPage.js), so crawlers and visitors read the same text. Plain
// JavaScript so the function can import it as it is.

/**
 * Characters that must never reach the page from upstream data: control
 * characters, zero-width characters and bidirectional overrides (which can
 * make "evil.exe" read as something harmless).
 */
const isUnsafeChar = (code) =>
  code <= 0x1f ||
  (code >= 0x7f && code <= 0x9f) ||
  (code >= 0x200b && code <= 0x200f) ||
  (code >= 0x202a && code <= 0x202e) ||
  (code >= 0x2066 && code <= 0x2069) ||
  code === 0xfeff;

/** Upstream text for one line: unsafe characters out, whitespace collapsed, capped with an ellipsis. */
export const cleanText = (value, max = 300) => {
  if (typeof value !== 'string') return '';
  const text = Array.from(value.replace(/\s+/g, ' '))
    .filter((char) => !isUnsafeChar(char.codePointAt(0) ?? 0))
    .join('')
    .trim();
  return text.length > max ? `${text.slice(0, max - 1).trimEnd()}…` : text;
};

/** "2 Dec 2026", or null for a missing date (the catalogue uses 0001-01-01 for "unknown"). */
export const formatDate = (value) => {
  if (typeof value !== 'string') return null;
  const date = new Date(value);
  if (Number.isNaN(date.getTime()) || date.getUTCFullYear() < 1990) return null;
  return date.toLocaleDateString('en-GB', { year: 'numeric', month: 'short', day: 'numeric', timeZone: 'UTC' });
};

/** "210 MB", or null when the size is unknown. */
export const formatSize = (bytes) => {
  if (typeof bytes !== 'number' || !Number.isFinite(bytes) || bytes <= 0) return null;
  const units = ['B', 'KB', 'MB', 'GB', 'TB'];
  const i = Math.min(units.length - 1, Math.floor(Math.log(bytes) / Math.log(1024)));
  const value = bytes / 1024 ** i;
  return `${value >= 100 || i === 0 ? Math.round(value) : value.toFixed(1)} ${units[i]}`;
};

/** "2.6M", "51K", "950". */
export const formatCount = (n) => new Intl.NumberFormat('en', { notation: 'compact', maximumFractionDigits: 1 }).format(n);

// Windows 10 and 11 release names by build number.
const WINDOWS_RELEASES = [
  [26100, 'Windows 11 24H2'],
  [22631, 'Windows 11 23H2'],
  [22621, 'Windows 11 22H2'],
  [22000, 'Windows 11'],
  [19045, 'Windows 10 22H2'],
  [19044, 'Windows 10 21H2'],
  [19043, 'Windows 10 21H1'],
  [19042, 'Windows 10 20H2'],
  [19041, 'Windows 10 2004'],
  [18363, 'Windows 10 1909'],
  [18362, 'Windows 10 1903'],
  [17763, 'Windows 10 1809'],
  [17134, 'Windows 10 1803'],
  [16299, 'Windows 10 1709'],
  [15063, 'Windows 10 1703'],
  [14393, 'Windows 10 1607'],
  [10586, 'Windows 10 1511'],
];

/** "10.0.19041.0" → "Windows 10 2004 or later"; null when it isn't a Windows 10 or 11 version. */
export const describeWindowsVersion = (version) => {
  if (!version) return null;
  const [major, , build] = String(version)
    .split('.')
    .map((p) => Number.parseInt(p, 10));
  if (major !== 10 || !Number.isFinite(build)) return null;
  const release = WINDOWS_RELEASES.find(([min]) => build >= min);
  return release ? `${release[1]} or later` : 'Windows 10 or later';
};

/**
 * Display label for a catalog identifier type, acronyms kept together:
 * "LegacyWindowsStoreProductId" → "Legacy Windows Store Product ID",
 * "SRAProductId" → "SRA Product ID".
 */
export const formatIdType = (type) =>
  String(type)
    .replace(/([a-z0-9])([A-Z])/g, '$1 $2')
    .replace(/([A-Z]+)([A-Z][a-z])/g, '$1 $2')
    .replace(/\bId\b/g, 'ID')
    .trim();

// Permissions worth explaining; the rest are shown by name.
export const CAPABILITY_LABELS = {
  runFullTrust: 'Full trust (classic desktop app)',
  internetClient: 'Internet access',
  internetClientServer: 'Internet access, incoming and outgoing',
  privateNetworkClientServer: 'Home and work networks',
  broadFileSystemAccess: 'Access to all files',
  webcam: 'Camera',
  microphone: 'Microphone',
  location: 'Location',
  picturesLibrary: 'Pictures library',
  videosLibrary: 'Videos library',
  musicLibrary: 'Music library',
  documentsLibrary: 'Documents library',
  removableStorage: 'Removable storage',
  bluetooth: 'Bluetooth',
  appointments: 'Calendar',
  contacts: 'Contacts',
  userAccountInformation: 'Account information',
  allowElevation: 'Can request administrator rights',
};

/** Under the winget command, on the page and in its server-rendered copy. */
export const WINGET_HELP =
  'Paste into Terminal or PowerShell on Windows 10 or 11. winget installs the app from the Microsoft Store and keeps it updated.';

/** Opens the app's page in the DanStore Windows app. */
export const danstoreLink = (productId) => `danstore://app/${encodeURIComponent(String(productId).toUpperCase())}`;

const idOf = (product) => String(product?.productId ?? '').toUpperCase();
const nameOf = (product) => cleanText(product?.title, 160) || idOf(product);

/** The report form, filled in with this app. */
export const feedbackPath = (product) =>
  `/feedback?type=app&id=${encodeURIComponent(idOf(product))}&name=${encodeURIComponent(nameOf(product))}`;

/** "Free", "$4.99" or null. */
export const describePrice = (product) => {
  const display = cleanText(product?.displayPrice, 24);
  if (display) return display;
  const price = product?.price;
  if (!price || typeof price.amount !== 'number') return null;
  if (price.amount === 0) return 'Free';
  if (!price.currency) return null;
  try {
    return new Intl.NumberFormat('en', { style: 'currency', currency: price.currency }).format(price.amount);
  } catch {
    return null;
  }
};

const versionOf = (packageFullName) => {
  const parts = typeof packageFullName === 'string' ? packageFullName.split('_') : [];
  return parts.length === 5 ? cleanText(parts[1], 40) || null : null;
};

const row = (label, value) => (value ? [{ label, value }] : []);

/**
 * The app's page in words. Only what the listing gives: a missing value
 * leaves its row out instead of showing a placeholder.
 */
export const appFacts = (product) => {
  const id = idOf(product);
  const isGame = String(product?.productKind ?? '').toLowerCase() === 'game';
  const publisher = cleanText(product?.publisher, 100) || null;
  const developer = cleanText(product?.developer, 100) || null;
  const category = cleanText(product?.category, 40) || (isGame ? 'Game' : null);
  const size = formatSize(product?.downloadSize);
  const rating =
    typeof product?.rating === 'number' && product.rating > 0 && product.rating <= 5
      ? {
          value: product.rating.toFixed(1),
          count:
            typeof product.ratingCount === 'number' && product.ratingCount > 0
              ? `${formatCount(product.ratingCount)} ${product.ratingCount === 1 ? 'rating' : 'ratings'}`
              : null,
        }
      : null;
  const architectures = Array.isArray(product?.architectures)
    ? product.architectures.map((a) => cleanText(a, 20)).filter(Boolean)
    : [];

  const info = [
    ...row('Published by', publisher ?? developer),
    ...row('Developed by', publisher && developer && developer !== publisher ? developer : null),
    ...row('Release date', formatDate(product?.releaseDate)),
    ...row('Last updated', formatDate(product?.lastUpdated ?? product?.lastModified)),
    ...row('Approximate size', size),
    ...row('Installed size', formatSize(product?.installSize)),
    ...row('Category', category),
    ...row('Works on', describeWindowsVersion(product?.minWindowsVersion)),
    ...row('Processors', architectures.join(', ')),
    ...row('Version', versionOf(product?.currentPackage)),
    ...row('Installs with', product?.isWin32 ? 'The publisher’s own installer' : null),
  ];

  const links = [
    ['Website', product?.websiteUrl],
    ['Support', product?.supportUrl],
    ['Privacy policy', product?.privacyUrl],
  ]
    .filter(([, url]) => typeof url === 'string' && url.trim())
    .map(([label, url]) => ({ label, url: url.trim() }));

  // Capabilities with a dot are the Store's own filters, not permissions.
  const permissions = (Array.isArray(product?.capabilities) ? product.capabilities : [])
    .filter((c) => typeof c === 'string' && c && !c.includes('.'))
    .map((c) => CAPABILITY_LABELS[c] ?? cleanText(c, 60))
    .filter(Boolean);

  const identifiers = [
    ['Package family name', product?.packageFamilyName],
    ['Windows Update category ID', product?.wuCategoryId],
    ['SKU ID', product?.skuId],
    ...(Array.isArray(product?.alternateIds) ? product.alternateIds.map((alt) => [formatIdType(alt?.type ?? ''), alt?.value]) : []),
  ]
    .map(([label, value]) => ({ label: cleanText(label, 80), value: cleanText(value, 200) }))
    .filter((ident) => ident.label && ident.value);

  return {
    id,
    name: nameOf(product),
    publisher: publisher ?? developer,
    rating,
    details: [category, describePrice(product), size].filter(Boolean),
    info,
    links,
    permissions,
    identifiers,
  };
};
