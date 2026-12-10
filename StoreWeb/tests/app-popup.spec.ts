import { expect, test, type Page } from '@playwright/test';

/**
 * The card that offers the DanStore Windows app. It appears as soon as the
 * page has started, in the bottom-right corner (a bottom sheet on narrow
 * screens), without blocking anything, and only for visitors who may be on
 * Windows. This spec doesn't use ./fixtures, which puts the card away for
 * every other spec. API responses are stubbed.
 */

const WINDOWS_UA = 'Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/129.0 Safari/537.36';
const ANDROID_UA = 'Mozilla/5.0 (Linux; Android 14; Pixel 8) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/129.0 Mobile Safari/537.36';
const DAY = 24 * 60 * 60 * 1000;

const terminal = {
  found: true,
  productId: '9N0DX20HK701',
  title: 'Windows Terminal',
  shortDescription: 'The new Windows Terminal.',
  developer: 'Microsoft Corporation',
  publisher: 'Microsoft Corporation',
  productKind: 'Application',
  displayPrice: 'Free',
  hasAddons: false,
};

const stubApi = (page: Page) =>
  page.route('**/api/**', (route) => {
    const url = new URL(route.request().url());
    if (url.pathname === '/api/query') return route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify(terminal) });
    return route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify({ totalResults: 0, results: [], nextCursor: null }) });
  });

// React's own words for a failed hydration (as in hydration.spec.ts).
const HYDRATION_PROBLEM = /hydrat|did not match|server rendered HTML|Minified React error #4(1[89]|2[0-5])/i;

const saved = (page: Page) =>
  page.evaluate(() => JSON.parse(localStorage.getItem('danstore-app-popup') ?? 'null') as { dismissedUntil?: number; shownVisits: number } | null);

/** Whether the saved state puts the card away for about `days` days from now. */
const putAwayFor = async (page: Page, days: number) => {
  const until = (await saved(page))?.dismissedUntil ?? 0;
  return Math.abs(until - (Date.now() + days * DAY)) < 60 * 1000;
};

/** Waits as long as the card could take to appear, then checks it didn't. */
const expectNoCard = async (page: Page) => {
  await expect(page.locator('html')).toHaveClass(/\b(light|dark)\b/);
  await page.waitForTimeout(1500);
  await expect(page.getByRole('dialog')).toHaveCount(0);
};

test.describe('The DanStore app popup', () => {
  test.use({ userAgent: WINDOWS_UA });

  test.beforeEach(async ({ page }) => {
    await stubApi(page);
  });

  test('shows at once on first visit', async ({ page }) => {
    const problems: string[] = [];
    page.on('console', (m) => {
      if (m.type() === 'error' && HYDRATION_PROBLEM.test(m.text())) problems.push(m.text());
    });
    page.on('pageerror', (e) => problems.push(e.message));

    await page.goto('/');
    const popup = page.getByRole('dialog', { name: 'Get DanStore for Windows' });
    // No delay: it is up within a second of the page loading.
    await expect(popup).toBeVisible({ timeout: 1000 });

    await expect(popup).toHaveAttribute('aria-modal', 'false');
    await expect(popup).toContainText('Install Store apps in one click, no sign-in.');
    await expect(popup.getByRole('link', { name: 'Download' })).toHaveAttribute('href', '/windows');
    await expect(popup.getByRole('button', { name: 'Not now' })).toBeVisible();
    await expect(popup.getByRole('button', { name: 'Close' })).toBeVisible();

    // It doesn't block the page: the search box stays uncovered and usable.
    const card = (await popup.boundingBox())!;
    const search = (await page.getByRole('searchbox', { name: 'Search Windows apps' }).boundingBox())!;
    expect(card.y >= search.y + search.height || card.x >= search.x + search.width, 'the card covers the search box').toBe(true);
    await page.getByRole('searchbox', { name: 'Search Windows apps' }).fill('whatsapp');
    await expect(popup).toBeVisible();

    // In the bottom-right corner, or along the bottom on a narrow screen.
    const { width, height } = page.viewportSize()!;
    expect(Math.round(card.y + card.height)).toBeGreaterThanOrEqual(height - 16);
    expect(Math.round(card.x + card.width)).toBeGreaterThanOrEqual(width - 16);

    // Counted as one visit.
    expect(await saved(page)).toMatchObject({ shownVisits: 1 });
    expect(problems).toEqual([]);
  });

  test('Not now hides it on reload', async ({ page }) => {
    await page.goto('/');
    const popup = page.getByRole('dialog', { name: 'Get DanStore for Windows' });
    await popup.getByRole('button', { name: 'Not now' }).click();
    await expect(popup).toHaveCount(0);
    // The focus goes to the page, not back to <body>.
    await expect(page.locator('main')).toBeFocused();

    expect(await putAwayFor(page, 30)).toBe(true);

    await page.reload();
    await expectNoCard(page);
  });

  test('the close button counts as Not now', async ({ page }) => {
    await page.goto('/');
    const popup = page.getByRole('dialog', { name: 'Get DanStore for Windows' });
    await popup.getByRole('button', { name: 'Close' }).click();
    await expect(popup).toHaveCount(0);
    await expect(page.locator('main')).toBeFocused();
    expect(await putAwayFor(page, 30)).toBe(true);
  });

  test('Escape counts as Not now, and Tab reaches it', async ({ page }) => {
    await page.goto('/');
    const popup = page.getByRole('dialog', { name: 'Get DanStore for Windows' });
    await expect(popup).toBeVisible();

    // First in the tab order, without taking the focus by itself.
    await expect(popup.locator(':focus')).toHaveCount(0);
    await page.keyboard.press('Tab');
    await expect(popup.locator(':focus')).toHaveCount(1);

    await page.keyboard.press('Escape');
    await expect(popup).toHaveCount(0);
    expect(await putAwayFor(page, 30)).toBe(true);

    // The focus lands on the page, and the next Tab stays in it.
    await expect(page.locator('main')).toBeFocused();
    await page.keyboard.press('Tab');
    await expect(page.locator('main :focus')).toHaveCount(1);

    await page.reload();
    await expectNoCard(page);
  });

  test('product page offers Open in DanStore with a danstore link', async ({ page }) => {
    await page.goto('/product/9N0DX20HK701');
    const popup = page.getByRole('dialog', { name: 'Open this app in DanStore' });
    await expect(popup).toBeVisible({ timeout: 1000 });
    await expect(popup.getByRole('link', { name: 'Open in DanStore' })).toHaveAttribute('href', 'danstore://app/9N0DX20HK701');
    await expect(popup.getByRole('link', { name: 'Don’t have DanStore? Get it free' })).toHaveAttribute('href', '/windows');
    await expect(popup.getByRole('button', { name: 'Not now' })).toBeVisible();
  });

  // Here DanStore isn't installed, so the danstore: link opens nothing and
  // the page stays, as it does for a visitor without the app.
  test('after Open in DanStore, the card offers the download until the visitor leaves', async ({ page }) => {
    await page.goto('/product/9N0DX20HK701');
    await page.getByRole('dialog', { name: 'Open this app in DanStore' }).getByRole('link', { name: 'Open in DanStore' }).click();

    const fallback = page.getByRole('dialog', { name: 'Didn’t open?' });
    await expect(fallback).toBeVisible();
    const getApp = fallback.getByRole('link', { name: 'Get DanStore for Windows' });
    await expect(getApp).toHaveAttribute('href', '/windows');
    await expect(getApp).toBeFocused();
    await expect(fallback.getByRole('button', { name: 'Not now' })).toHaveCount(0);
    await expect(page).toHaveURL(/\/product\/9N0DX20HK701$/);
    // Already saved: put away for 90 days.
    expect(await putAwayFor(page, 90)).toBe(true);
    expect(await saved(page)).toMatchObject({ shownVisits: 0 });

    // Leaving the page ends it, and coming back doesn't bring it back.
    await getApp.click();
    await expect(page).toHaveURL(/\/windows$/);
    await expect(page.getByRole('dialog')).toHaveCount(0);
    await page.goBack();
    await expect(page).toHaveURL(/\/product\/9N0DX20HK701$/);
    await expectNoCard(page);
    expect(await putAwayFor(page, 90)).toBe(true);
  });

  test('the "Didn’t open?" card closes and keeps the 90 days', async ({ page }) => {
    await page.goto('/product/9N0DX20HK701');
    await page.getByRole('dialog', { name: 'Open this app in DanStore' }).getByRole('link', { name: 'Open in DanStore' }).click();
    const fallback = page.getByRole('dialog', { name: 'Didn’t open?' });
    await fallback.getByRole('button', { name: 'Close' }).click();
    await expect(fallback).toHaveCount(0);
    await expect(page.locator('main')).toBeFocused();
    // Closing it isn't a Not now: the 90 days stand.
    expect(await putAwayFor(page, 90)).toBe(true);

    await page.reload();
    await expectNoCard(page);
  });

  test('after 3 visits without an answer, it rests for 30 days', async ({ page }) => {
    // /windows never shows the card or saves anything: a page to seed from.
    await page.goto('/windows');
    await expectNoCard(page);
    expect(await saved(page)).toBeNull();
    await page.evaluate((day) => {
      const d = new Date(Date.now() - day);
      const yesterday = `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
      localStorage.setItem('danstore-app-popup', JSON.stringify({ shownVisits: 3, lastVisitDay: yesterday }));
    }, DAY);

    await page.goto('/');
    await expectNoCard(page);
    expect(await putAwayFor(page, 30)).toBe(true);
    expect(await saved(page)).toMatchObject({ shownVisits: 0 });
  });

  test('not shown when the browser can\'t save its state', async ({ page }) => {
    // As in some private modes: reading works, writing throws.
    await page.addInitScript(() => {
      const setItem = Storage.prototype.setItem;
      Storage.prototype.setItem = function (this: Storage, key: string, value: string) {
        if (this === window.localStorage) throw new DOMException('The quota has been exceeded.', 'QuotaExceededError');
        setItem.call(this, key, value);
      };
    });
    await page.goto('/');
    await expect(page.getByRole('heading', { level: 1 })).toBeVisible();
    await expectNoCard(page);
  });

  test('not shown on /windows', async ({ page }) => {
    await page.goto('/windows');
    await expectNoCard(page);

    // Nor does it follow a visitor there from another page.
    await page.goto('/');
    const popup = page.getByRole('dialog', { name: 'Get DanStore for Windows' });
    await popup.getByRole('link', { name: 'Download' }).click();
    await expect(page).toHaveURL(/\/windows$/);
    await expect(page.getByRole('dialog')).toHaveCount(0);
    // Download puts it away for 90 days.
    expect(await putAwayFor(page, 90)).toBe(true);
  });

  test.describe('on a phone', () => {
    test.use({ userAgent: ANDROID_UA });

    test('not shown with an Android user agent', async ({ page }) => {
      await page.goto('/');
      await expectNoCard(page);
      expect(await saved(page)).toBeNull();
    });
  });
});
