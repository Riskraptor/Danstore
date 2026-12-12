/**
 * Screenshots of DanStore for Windows on /windows, from
 * public/screenshots/windows/ (its README lists the expected files).
 *
 * Each slot that has a file here shows it; a slot without one shows a
 * plain placeholder frame drawn in CSS until the real screenshot arrives.
 * To add or replace one: drop `<slot>.webp` (or .png) into the folder, plus
 * an optional 640 px wide `<slot>-640.webp` for phones, then list it below
 * with its size. windowsScreenshots.test.ts checks this list against the
 * folder, so a file that is missing, mis-sized or unlisted fails the tests.
 */

import { WINDOWS_COMPARISON } from './windowsComparison';

export const SCREENSHOT_DIR = '/screenshots/windows';

export const SCREENSHOT_SLOTS = ['home-dark', 'home-light', 'app-page', 'downloads-progress', 'updates'] as const;
export type ScreenshotSlot = (typeof SCREENSHOT_SLOTS)[number];

/**
 * The DanStore version the screenshots show: the site's one app version
 * (windowsComparison.ts), never written down a second time. Raising that
 * version means capturing these again from the new version.
 */
export const SCREENSHOT_VERSION = WINDOWS_COMPARISON.danStoreVersion;

/** What each screenshot shows, in words, for its alt text. */
export const SCREENSHOT_ALT: Record<ScreenshotSlot, string> = {
  'home-dark': `The DanStore ${SCREENSHOT_VERSION} for Windows home page, with a featured app, starter packs and must-have free apps`,
  'home-light': `The DanStore ${SCREENSHOT_VERSION} for Windows home page, with a featured app, starter packs and must-have free apps`,
  'app-page': `Spotify’s page in DanStore ${SCREENSHOT_VERSION} for Windows, with a Get button, its rating, size, screenshots, description and details`,
  'downloads-progress': `The Downloads page in DanStore ${SCREENSHOT_VERSION} for Windows, with a download in progress showing its size, speed and time left`,
  updates: `The Updates page in DanStore ${SCREENSHOT_VERSION} for Windows saying every app on the PC is up to date`,
};

export interface ScreenshotFile {
  format: 'webp' | 'png';
  /** The full-size file's pixel size. */
  width: number;
  height: number;
  /** Whether a 640 px wide copy, `<slot>-640.<format>`, is there too. */
  small?: boolean;
}

/**
 * The screenshots that exist today: DanStore (SCREENSHOT_VERSION) on
 * Windows 11, captured from the app's own window at 1280×820, with 640 px
 * copies.
 */
export const SCREENSHOTS: Partial<Record<ScreenshotSlot, ScreenshotFile>> = {
  'home-dark': { format: 'webp', width: 1280, height: 820, small: true },
  'home-light': { format: 'webp', width: 1280, height: 820, small: true },
  'app-page': { format: 'webp', width: 1280, height: 820, small: true },
  'downloads-progress': { format: 'webp', width: 1280, height: 820, small: true },
  updates: { format: 'webp', width: 1280, height: 820, small: true },
};

/** The size placeholder frames take, so a later screenshot doesn't move anything. */
export const PLACEHOLDER_SIZE = { width: 1280, height: 820 } as const;

export const SMALL_WIDTH = 640;

export const screenshotUrl = (slot: ScreenshotSlot, file: ScreenshotFile) => `${SCREENSHOT_DIR}/${slot}.${file.format}`;

export const screenshotSmallUrl = (slot: ScreenshotSlot, file: ScreenshotFile) => `${SCREENSHOT_DIR}/${slot}-${SMALL_WIDTH}.${file.format}`;

/** `srcset` for a screenshot: the 640 px copy (when there is one) and the full size. */
export const screenshotSrcSet = (slot: ScreenshotSlot, file: ScreenshotFile) =>
  [file.small ? `${screenshotSmallUrl(slot, file)} ${SMALL_WIDTH}w` : null, `${screenshotUrl(slot, file)} ${file.width}w`]
    .filter(Boolean)
    .join(', ');
