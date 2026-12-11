import { PRODUCT_ID_RE } from './appSeo';

/**
 * When the card offering the DanStore Windows app appears. AppPopup reads
 * the saved state, asks these, and saves what they return. All of them are
 * pure functions except currentPlatform(), which reads the browser's
 * navigator (and is shared with InstallPrompt).
 *
 * - Never on /windows (that page is the offer), never on a trailer page
 *   (/watch/..., the video and nothing else), and never on a platform that
 *   clearly isn't Windows (phones, Mac, Linux, Chromebooks).
 * - Not now puts it away for 30 days; Download (or Open in DanStore) for 90.
 * - Ignored, it comes back on the next visit, on at most 3 visits (calendar
 *   days). After that it rests for 30 days, as if Not now was chosen, and
 *   the count starts again.
 */

export type PopupState = { dismissedUntil?: number; shownVisits: number; lastVisitDay?: string };
export type Platform = 'windows' | 'other' | 'unknown';
export type DismissedBy = 'not-now' | 'download';

/** Where the state is kept in localStorage. */
export const POPUP_STORAGE_KEY = 'danstore-app-popup';

const DAY = 24 * 60 * 60 * 1000;
const HIDE_DAYS: Record<DismissedBy, number> = { 'not-now': 30, download: 90 };
const MAX_SHOWN_VISITS = 3;

/** The visitor's own calendar day, as YYYY-MM-DD. */
const dayOf = (now: Date) =>
  `${now.getFullYear()}-${String(now.getMonth() + 1).padStart(2, '0')}-${String(now.getDate()).padStart(2, '0')}`;

const resting = (state: PopupState, now: Date) => state.dismissedUntil !== undefined && now.getTime() < state.dismissedUntil;

export const shouldShow = (state: PopupState, now: Date, path: string, platform: Platform): boolean => {
  if (path.replace(/\/+$/, '') === '/windows') return false;
  if (path.startsWith('/watch/')) return false;
  if (platform === 'other') return false;
  if (resting(state, now)) return false;
  return state.shownVisits < MAX_SHOWN_VISITS;
};

/** A visit on which the card was shown. Several on one day count once. */
export const recordShown = (state: PopupState, now: Date): PopupState => {
  const today = dayOf(now);
  return state.lastVisitDay === today ? state : { ...state, shownVisits: state.shownVisits + 1, lastVisitDay: today };
};

/** Not now (or Escape, or the close button): 30 days. Download or Open in DanStore: 90. */
export const dismiss = (state: PopupState, now: Date, how: DismissedBy): PopupState => ({
  ...state,
  shownVisits: 0,
  dismissedUntil: now.getTime() + HIDE_DAYS[how] * DAY,
});

/**
 * At the start of a visit: once the card has been ignored on 3 visits, it
 * rests for 30 days (as Not now) and the count starts again. Returns the
 * same state when there is nothing to change.
 */
export const restIfIgnored = (state: PopupState, now: Date): PopupState =>
  state.shownVisits >= MAX_SHOWN_VISITS && !resting(state, now) ? dismiss(state, now, 'not-now') : state;

/** The saved state; anything missing or unreadable counts as a first visit. */
export const readPopupState = (raw: string | null): PopupState => {
  let saved: unknown;
  try {
    saved = raw ? JSON.parse(raw) : null;
  } catch {
    saved = null;
  }
  if (!saved || typeof saved !== 'object' || Array.isArray(saved)) return { shownVisits: 0 };
  const { dismissedUntil, shownVisits, lastVisitDay } = saved as Record<string, unknown>;
  const state: PopupState = {
    shownVisits: typeof shownVisits === 'number' && Number.isInteger(shownVisits) && shownVisits > 0 ? shownVisits : 0,
  };
  if (typeof dismissedUntil === 'number' && Number.isFinite(dismissedUntil)) state.dismissedUntil = dismissedUntil;
  if (typeof lastVisitDay === 'string' && /^\d{4}-\d{2}-\d{2}$/.test(lastVisitDay)) state.lastVisitDay = lastVisitDay;
  return state;
};

// Word starts, so "Microsoft" isn't read as CrOS.
const NOT_WINDOWS = /android|iphone|ipad|ipod|\bios\b|\bmac|linux|\bx11\b|\bcros\b|chrome ?os|chromium ?os/i;

/**
 * 'windows' when the browser says Windows, 'other' when it is clearly
 * something else, 'unknown' otherwise. `uaPlatform` is
 * navigator.userAgentData.platform, preferred when the browser gives one.
 */
export const detectPlatform = (uaPlatform: string | undefined, userAgent: string): Platform => {
  const source = uaPlatform?.trim() ? uaPlatform : userAgent;
  if (/windows/i.test(source)) return 'windows';
  if (NOT_WINDOWS.test(source)) return 'other';
  return 'unknown';
};

/** This browser's platform; 'unknown' where there is no navigator (build time). */
export const currentPlatform = (): Platform => {
  if (typeof navigator === 'undefined') return 'unknown';
  const data = (navigator as Navigator & { userAgentData?: { platform?: string } }).userAgentData;
  return detectPlatform(data?.platform, navigator.userAgent ?? '');
};

/** The app on an app page (/product/<id>), or null elsewhere. */
export const productIdFromPath = (path: string): string | null => {
  const id = /^\/product\/([^/]+)\/?$/.exec(path)?.[1];
  return id && PRODUCT_ID_RE.test(id) ? id.toUpperCase() : null;
};

/** Opens the app's page in DanStore for Windows. */
export const openInAppLink = (productId: string) => `danstore://app/${encodeURIComponent(productId)}`;
