import { expect, test, type Page } from '@playwright/test';

/**
 * The card that offers the DanStore Windows app. It appears about a second
 * after the page has started, in the bottom-right corner (a bottom sheet on
 * narrow screens), without blocking anything, and only for visitors who may
 * be on Windows. This spec doesn't use ./fixtures, which puts the card away
 * for every other spec. API responses are stubbed.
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
    await expect(popup).toBeVisible({ timeout: 1500 });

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

    const until = (await saved(page))?.dismissedUntil ?? 0;
    expect(Math.abs(until - (Date.now() + 30 * DAY))).toBeLessThan(60 * 1000);

    await page.reload();
    await expect(page.locator('html')).toHaveClass(/\b(light|dark)\b/);
    await page.waitForTimeout(2000);
    await expect(page.getByRole('dialog')).toHaveCount(0);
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
    expect((await saved(page))?.dismissedUntil ?? 0).toBeGreaterThan(Date.now() + 29 * DAY);
    await page.reload();
    await page.waitForTimeout(2000);
    await expect(page.getByRole('dialog')).toHaveCount(0);
  });

  test('product page offers Open in DanStore with a danstore link', async ({ page }) => {
    await page.goto('/product/9N0DX20HK701');
    const popup = page.getByRole('dialog', { name: 'Open this app in DanStore' });
    await expect(popup).toBeVisible({ timeout: 1500 });
    await expect(popup.getByRole('link', { name: 'Open in DanStore' })).toHaveAttribute('href', 'danstore://app/9N0DX20HK701');
    await expect(popup.getByRole('link', { name: 'Don’t have it? Get DanStore' })).toHaveAttribute('href', '/windows');
    await expect(popup.getByRole('button', { name: 'Not now' })).toBeVisible();
  });

  test('not shown on /windows', async ({ page }) => {
    await page.goto('/windows');
    await expect(page.locator('html')).toHaveClass(/\b(light|dark)\b/);
    await page.waitForTimeout(2000);
    await expect(page.getByRole('dialog')).toHaveCount(0);

    // Nor does it follow a visitor there from another page.
    await page.goto('/');
    const popup = page.getByRole('dialog', { name: 'Get DanStore for Windows' });
    await popup.getByRole('link', { name: 'Download' }).click();
    await expect(page).toHaveURL(/\/windows$/);
    await expect(page.getByRole('dialog')).toHaveCount(0);
    // Download puts it away for 90 days.
    expect((await saved(page))?.dismissedUntil ?? 0).toBeGreaterThan(Date.now() + 89 * DAY);
  });

  test.describe('on a phone', () => {
    test.use({ userAgent: ANDROID_UA });

    test('not shown with an Android user agent', async ({ page }) => {
      await page.goto('/');
      await expect(page.locator('html')).toHaveClass(/\b(light|dark)\b/);
      await page.waitForTimeout(2000);
      await expect(page.getByRole('dialog')).toHaveCount(0);
      expect(await saved(page)).toBeNull();
    });
  });
});
