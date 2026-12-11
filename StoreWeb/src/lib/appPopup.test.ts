import { describe, expect, it } from 'vitest';
import {
  detectPlatform,
  dismiss,
  openInAppLink,
  productIdFromPath,
  readPopupState,
  recordShown,
  restIfIgnored,
  shouldShow,
  type PopupState,
} from './appPopup';

const DAY = 24 * 60 * 60 * 1000;
/** A local time in December 2026: "calendar day" means the visitor's own day. */
const dec = (day: number, hour = 10, minute = 0) => new Date(2026, 11, day, hour, minute);
const fresh: PopupState = { shownVisits: 0 };

const WINDOWS_UA = 'Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/129.0 Safari/537.36';
const ANDROID_UA = 'Mozilla/5.0 (Linux; Android 14; Pixel 8) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/129.0 Mobile Safari/537.36';
const IPHONE_UA = 'Mozilla/5.0 (iPhone; CPU iPhone OS 17_0 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/17.0 Mobile/15E148 Safari/604.1';
const MAC_UA = 'Mozilla/5.0 (Macintosh; Intel Mac OS X 14_0) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/17.0 Safari/605.1.15';
const LINUX_UA = 'Mozilla/5.0 (X11; Linux x86_64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/129.0 Safari/537.36';
const CHROMEBOOK_UA = 'Mozilla/5.0 (X11; CrOS x86_64 14541.0.0) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/129.0 Safari/537.36';

describe('the DanStore app popup', () => {
  it('hidden on /windows', () => {
    expect(shouldShow(fresh, dec(10), '/windows', 'windows')).toBe(false);
    expect(shouldShow(fresh, dec(10), '/windows/', 'windows')).toBe(false);
    expect(shouldShow(fresh, dec(10), '/windows', 'unknown')).toBe(false);
    // Only that page: the guides about Windows still get it.
    expect(shouldShow(fresh, dec(10), '/guides/install-msix-windows', 'windows')).toBe(true);
  });

  it('hidden on the trailer page, which is the video and nothing else', () => {
    expect(shouldShow(fresh, dec(10), '/watch/9PP5G1F0C2B6/1', 'windows')).toBe(false);
    expect(shouldShow(fresh, dec(10), '/watch/9pp5g1f0c2b6/2/', 'windows')).toBe(false);
    // The app's own page still gets it.
    expect(shouldShow(fresh, dec(10), '/product/9PP5G1F0C2B6', 'windows')).toBe(true);
  });

  it('hidden on non-Windows', () => {
    expect(shouldShow(fresh, dec(10), '/', 'other')).toBe(false);
    expect(shouldShow(fresh, dec(10), '/product/9NKSQGP7F2NH', 'other')).toBe(false);

    // The browser's own platform report wins over the user agent string.
    expect(detectPlatform('Windows', MAC_UA)).toBe('windows');
    expect(detectPlatform('macOS', WINDOWS_UA)).toBe('other');
    expect(detectPlatform('Android', WINDOWS_UA)).toBe('other');
    expect(detectPlatform('Chrome OS', WINDOWS_UA)).toBe('other');
    expect(detectPlatform('Linux', WINDOWS_UA)).toBe('other');
    // Without one (Firefox, Safari, or an empty report), the string decides.
    expect(detectPlatform(undefined, WINDOWS_UA)).toBe('windows');
    expect(detectPlatform('', WINDOWS_UA)).toBe('windows');
    expect(detectPlatform(undefined, ANDROID_UA)).toBe('other');
    expect(detectPlatform(undefined, IPHONE_UA)).toBe('other');
    expect(detectPlatform(undefined, MAC_UA)).toBe('other');
    expect(detectPlatform(undefined, LINUX_UA)).toBe('other');
    expect(detectPlatform(undefined, CHROMEBOOK_UA)).toBe('other');
    // Nothing to go on: treated as a desktop that might be Windows.
    expect(detectPlatform(undefined, '')).toBe('unknown');
    expect(detectPlatform('', 'Mozilla/5.0 (compatible; SomeBrowser/1.0)')).toBe('unknown');
  });

  it('shows on first visit', () => {
    expect(shouldShow(fresh, dec(10), '/', 'windows')).toBe(true);
    expect(shouldShow(fresh, dec(10), '/product/9NKSQGP7F2NH', 'windows')).toBe(true);
    expect(shouldShow(fresh, dec(10), '/', 'unknown')).toBe(true);
    // Nothing saved yet, or something unreadable, is a first visit.
    expect(readPopupState(null)).toEqual(fresh);
    expect(readPopupState('not json')).toEqual(fresh);
    expect(readPopupState('{"shownVisits":"lots","dismissedUntil":"soon","lastVisitDay":7}')).toEqual(fresh);
    expect(readPopupState('[1,2]')).toEqual(fresh);
  });

  it('counts one visit per day', () => {
    const first = recordShown(fresh, dec(10, 9));
    expect(first).toEqual({ shownVisits: 1, lastVisitDay: '2026-12-10' });
    // Pure: the state it was given is unchanged.
    expect(fresh).toEqual({ shownVisits: 0 });

    // Later the same day is the same visit, up to the last minute.
    expect(recordShown(first, dec(10, 18))).toEqual(first);
    expect(recordShown(first, dec(10, 23, 59))).toEqual(first);
    // Just after midnight is the next one.
    const second = recordShown(first, dec(11, 0, 1));
    expect(second).toEqual({ shownVisits: 2, lastVisitDay: '2026-12-11' });

    // What it saves reads back the same.
    expect(readPopupState(JSON.stringify(second))).toEqual(second);
  });

  it('stops after 3 visits then returns after 30 days', () => {
    let state = fresh;
    for (const day of [10, 11, 12]) {
      expect(shouldShow(state, dec(day), '/', 'windows')).toBe(true);
      state = recordShown(state, dec(day));
    }
    expect(state).toEqual({ shownVisits: 3, lastVisitDay: '2026-12-12' });

    // The fourth visit doesn't show it...
    const fourth = dec(13);
    expect(shouldShow(state, fourth, '/', 'windows')).toBe(false);
    // ...and puts it away for 30 days, counting from zero again.
    const resting = restIfIgnored(state, fourth);
    expect(resting).toEqual({ shownVisits: 0, lastVisitDay: '2026-12-12', dismissedUntil: fourth.getTime() + 30 * DAY });
    expect(resting.dismissedUntil).toBe(new Date(2027, 0, 12, 10).getTime());
    // Pure: the visits counted are still there in the state it was given.
    expect(state.shownVisits).toBe(3);

    expect(shouldShow(resting, new Date(2027, 0, 12, 9, 59), '/', 'windows')).toBe(false);
    // Already resting: a later visit in those 30 days changes nothing.
    expect(restIfIgnored(resting, dec(20))).toBe(resting);

    // After 30 days it comes back, and the count starts again.
    const back = new Date(2027, 0, 12, 10);
    expect(shouldShow(resting, back, '/', 'windows')).toBe(true);
    expect(restIfIgnored(resting, back)).toBe(resting);
    const again = recordShown(resting, back);
    expect(again.shownVisits).toBe(1);
    expect(shouldShow(again, new Date(2027, 0, 13, 10), '/', 'windows')).toBe(true);

    // Fewer than 3 visits leaves the state alone.
    expect(restIfIgnored(recordShown(fresh, dec(10)), dec(11))).toEqual({ shownVisits: 1, lastVisitDay: '2026-12-10' });
  });

  it('not now hides 30 days', () => {
    const now = dec(10, 15, 30);
    const seen = recordShown(recordShown(fresh, dec(9)), now);
    const later = dismiss(seen, now, 'not-now');
    expect(later).toEqual({ shownVisits: 0, lastVisitDay: '2026-12-10', dismissedUntil: now.getTime() + 30 * DAY });
    expect(later.dismissedUntil).toBe(new Date(2027, 0, 9, 15, 30).getTime());

    expect(shouldShow(later, new Date(2026, 11, 25), '/', 'windows')).toBe(false);
    expect(shouldShow(later, new Date(2027, 0, 9, 15, 29), '/', 'windows')).toBe(false);
    expect(shouldShow(later, new Date(2027, 0, 9, 15, 30), '/', 'windows')).toBe(true);
    // The same rule covers the product page's card.
    expect(shouldShow(later, new Date(2026, 11, 25), '/product/9NKSQGP7F2NH', 'windows')).toBe(false);
  });

  it('download hides 90 days', () => {
    const now = dec(10, 15, 30);
    const later = dismiss(recordShown(fresh, now), now, 'download');
    expect(later).toEqual({ shownVisits: 0, lastVisitDay: '2026-12-10', dismissedUntil: now.getTime() + 90 * DAY });
    expect(later.dismissedUntil).toBe(new Date(2027, 2, 10, 15, 30).getTime());

    expect(shouldShow(later, new Date(2027, 0, 9, 15, 30), '/', 'windows')).toBe(false);
    expect(shouldShow(later, new Date(2027, 2, 10, 15, 29), '/', 'windows')).toBe(false);
    expect(shouldShow(later, new Date(2027, 2, 10, 15, 30), '/', 'windows')).toBe(true);
  });

  it('opens an app page in DanStore only for a real product ID', () => {
    expect(productIdFromPath('/product/9NKSQGP7F2NH')).toBe('9NKSQGP7F2NH');
    expect(productIdFromPath('/product/xp9khm4bk9fz7q/')).toBe('XP9KHM4BK9FZ7Q');
    expect(productIdFromPath('/product/not-an-app')).toBeNull();
    expect(productIdFromPath('/packages/9NKSQGP7F2NH')).toBeNull();
    expect(productIdFromPath('/')).toBeNull();
    expect(openInAppLink('9NKSQGP7F2NH')).toBe('danstore://app/9NKSQGP7F2NH');
  });
});
