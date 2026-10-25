/**
 * Guards for values that arrive from upstream Microsoft services.
 *
 * DanStore renders package metadata it did not author. React escapes text, so
 * the dangerous cases are the ones where a value stops being text:
 *   - a URL placed in an href: a `javascript:` or `data:` URL is script
 *     execution, and an off-domain https URL is an open redirect that would
 *     serve someone else's binary from a DanStore download button,
 *   - a URL placed in an image/media src,
 *   - unbounded or control-character strings that can break or spoof the
 *     layout.
 *
 * Everything here fails closed: anything not positively recognised is treated
 * as unsafe and is not rendered.
 */

/** Hosts Microsoft actually serves Store/Windows Update payloads from. */
const DOWNLOAD_HOST_SUFFIXES = [
  'delivery.mp.microsoft.com',
  'windowsupdate.com',
  'microsoft.com',
  // Store assets and some payloads use the s-microsoft.com family, which does
  // NOT end in ".microsoft.com" and so needs listing separately.
  's-microsoft.com',
  'microsoft.com.akadns.net',
  'msecnd.net',
  'akamaized.net',
  'akamai.net',
  'azureedge.net',
];

/**
 * Schemes that are safe to place in an href or src. The dangerous case is a
 * scheme that executes (javascript:, vbscript:) or carries its own payload
 * (data:, blob:): not plain http.
 */
const SAFE_PROTOCOLS = ['https:', 'http:'];

const hostMatches = (hostname: string, suffixes: string[]) => {
  const host = hostname.toLowerCase();
  return suffixes.some((suffix) => host === suffix || host.endsWith(`.${suffix}`));
};

const parse = (value?: string | null): URL | undefined => {
  if (!value || typeof value !== 'string') return undefined;
  // Leading/trailing whitespace or control characters can smuggle a scheme
  // past a naive check, so normalise before parsing.
  let trimmed = value.trim();
  if (!trimmed) return undefined;
  // Microsoft's catalogue returns protocol-relative image URLs
  // ("//store-images.s-microsoft.com/..."), which URL() cannot parse alone.
  if (trimmed.startsWith('//')) trimmed = `https:${trimmed}`;
  try {
    return new URL(trimmed);
  } catch {
    return undefined;
  }
};

/**
 * Microsoft serves much of this content over plain http, and the page's CSP
 * (upgrade-insecure-requests) makes the browser fetch it over https anyway.
 * Normalising here keeps the URL we render consistent with what is actually
 * requested, and avoids mixed-content breakage on an https page.
 */
const toHttps = (url: URL) => {
  if (url.protocol === 'http:') url.protocol = 'https:';
  return url.toString();
};

/** True for a well-formed http(s) URL. */
export const isHttpUrl = (value?: string | null): boolean => {
  const url = parse(value);
  return !!url && SAFE_PROTOCOLS.includes(url.protocol);
};

/**
 * A package download link we are willing to put in an href: an http(s) URL on
 * a Microsoft-operated host. Executable schemes (javascript:, vbscript:) and
 * payload-carrying ones (data:, blob:), plus third-party hosts, are rejected.
 */
export const isMicrosoftDownloadUrl = (value?: string | null): boolean => {
  const url = parse(value);
  if (!url || !SAFE_PROTOCOLS.includes(url.protocol)) return false;
  if (url.username || url.password) return false; // credential-embedding URLs
  return hostMatches(url.hostname, DOWNLOAD_HOST_SUFFIXES);
};

/**
 * The download URL, byte-for-byte as the service returned it, if it is a safe
 * Microsoft link: otherwise undefined.
 *
 * Deliberately NOT rewritten. These URLs can carry signed query parameters, so
 * re-serialising them through URL.toString() risks altering the signature, and
 * forcing the scheme to https changes which endpoint is fetched. Rewriting also
 * stopped download managers from capturing the link. Validation decides whether
 * to render a link; it must not change the link it renders.
 */
export const safeDownloadUrl = (value?: string | null): string | undefined =>
  isMicrosoftDownloadUrl(value) ? value!.trim() : undefined;

/** An http(s) image URL, otherwise undefined (blocks javascript:/data: srcs). */
export const safeImageUrl = (value?: string | null): string | undefined => {
  const url = parse(value);
  return url && SAFE_PROTOCOLS.includes(url.protocol) ? toHttps(url) : undefined;
};

/** The hostname of a safe URL, for display as its source. */
export const urlHost = (value?: string | null): string | undefined => {
  const url = parse(value);
  return url && SAFE_PROTOCOLS.includes(url.protocol) ? url.hostname : undefined;
};

const MAX_FIELD_LENGTH = 300;

/**
 * Characters that must never reach the DOM from upstream data. Matched by code
 * point rather than by a regular expression, because a regex literal for this
 * range has to embed the control characters themselves.
 */
const isUnsafeChar = (code: number) =>
  code <= 0x1f || // C0 controls
  (code >= 0x7f && code <= 0x9f) || // DEL and C1 controls
  (code >= 0x200b && code <= 0x200f) || // zero-width characters, LRM/RLM
  (code >= 0x202a && code <= 0x202e) || // bidi embeddings and overrides
  (code >= 0x2066 && code <= 0x2069) || // bidi isolates
  code === 0xfeff; // zero-width no-break space / BOM

/** A line that is only a divider, such as "-------" or "=====": dropped from descriptions. */
const DIVIDER_LINE = /^[\s\-_=*~.·•]{3,}$/;

/**
 * Like safeText, for long text with paragraphs (an app's description):
 * keeps its line breaks, whatever the line-ending convention, drops lines
 * that are only dividers and collapses runs of blank lines. Render it with
 * `white-space: pre-line`.
 */
export const safeMultilineText = (value?: string | null, maxLength = MAX_FIELD_LENGTH): string | undefined => {
  if (typeof value !== 'string') return undefined;
  const lines = value
    .replace(/\r\n?/g, '\n')
    .split('\n')
    .map((line) => safeText(line, Number.MAX_SAFE_INTEGER) ?? '')
    .filter((line) => !DIVIDER_LINE.test(line));
  const cleaned = lines.join('\n').replace(/\n{3,}/g, '\n\n').trim();
  if (!cleaned) return undefined;
  return cleaned.length > maxLength ? `${cleaned.slice(0, maxLength)}…` : cleaned;
};

/**
 * Renders an upstream string safely as text: strips control characters, and
 * bidirectional overrides that can visually reverse a file name so an
 * executable appears to end in something harmless; then caps the length so one
 * field cannot dominate or break the layout.
 */
export const safeText = (
  value?: string | null,
  maxLength = MAX_FIELD_LENGTH
): string | undefined => {
  if (typeof value !== 'string') return undefined;
  // Line breaks and tabs separate words: keep a space, not nothing.
  const cleaned = Array.from(value.replace(/[\t\r\n]+/g, ' '))
    .filter((char) => !isUnsafeChar(char.codePointAt(0) ?? 0))
    .join('')
    .trim();
  if (!cleaned) return undefined;
  return cleaned.length > maxLength ? `${cleaned.slice(0, maxLength)}…` : cleaned;
};

/** Hosts of Microsoft's image services, which resize on request via w/h parameters. */
const RESIZABLE_IMAGE_HOSTS = ['store-images.s-microsoft.com', 'images-eds-ssl.xboxlive.com'];

/**
 * A safe image URL, asking Microsoft's image service for roughly `px` wide
 * when it can. Store art is often 2000px+; a thumbnail at that size costs
 * hundreds of kilobytes on a phone connection.
 */
export const sizedImageUrl = (value: string | null | undefined, px: number): string | undefined => {
  const safe = safeImageUrl(value);
  if (!safe) return undefined;
  const url = new URL(safe);
  if (!RESIZABLE_IMAGE_HOSTS.includes(url.hostname)) return safe;
  // Icons come sized already (w=160&h=160): scale those down to what is
  // shown, keeping the shape, but never ask for more than the link does.
  const current = Number(url.searchParams.get('w'));
  if (current > 0) {
    if (px >= current) return safe;
    const height = Number(url.searchParams.get('h'));
    if (height > 0) url.searchParams.set('h', String(Math.round((height * px) / current)));
  }
  url.searchParams.set('w', String(px));
  return url.toString();
};

/** An http(s) link safe to put in an href (website, support and privacy links). */
export const safeLinkUrl = (value?: string | null): string | undefined => {
  const url = parse(value);
  if (!url || !SAFE_PROTOCOLS.includes(url.protocol) || url.username || url.password) return undefined;
  return url.toString();
};
