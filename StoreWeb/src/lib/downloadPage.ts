import { safeDownloadUrl, safeText } from './safeUrl';

/**
 * Downloads open in a tab of their own: download.html, which navigates to
 * Microsoft's file as soon as it loads. The browser turns that navigation
 * into a download (and an extension such as IDM or FDM captures it), while
 * the page itself stays open with a retry link and help. Opening Microsoft's
 * URL in the new tab directly made the tab flash open and shut, and when the
 * browser blocked the http download nothing was left to explain why.
 */
export const DOWNLOAD_PAGE = '/download.html';

export interface DownloadRequest {
  /** Microsoft's link, byte for byte. */
  url: string;
  /** File name to show, when known. */
  name?: string;
  /** File size in bytes, when known. */
  size?: number;
}

/** The download page for one file. */
export const downloadPageUrl = ({ url, name, size }: DownloadRequest): string => {
  const params = new URLSearchParams({ u: url });
  if (name) params.set('n', name);
  if (size && size > 0) params.set('s', String(Math.round(size)));
  return `${DOWNLOAD_PAGE}?${params.toString()}`;
};

/** Reads a download page's query string; null unless it names a Microsoft download link. */
export const readDownloadRequest = (search: string): DownloadRequest | null => {
  const params = new URLSearchParams(search);
  const url = safeDownloadUrl(params.get('u'));
  if (!url) return null;
  const size = Number(params.get('s'));
  return {
    url,
    name: safeText(params.get('n'), 200),
    size: Number.isFinite(size) && size > 0 ? size : undefined,
  };
};

/**
 * Whether a signed Microsoft link has expired. Windows Update links carry
 * their expiry as P1 (Unix seconds); links without one are not judged.
 */
export const isLinkExpired = (url: string, now = Date.now()): boolean => {
  try {
    const expires = Number(new URL(url).searchParams.get('P1'));
    return Number.isFinite(expires) && expires > 0 && expires * 1000 <= now;
  } catch {
    return false;
  }
};
