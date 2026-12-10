import { expect, test, type Page } from './fixtures';

// App pages, the Store charts and the region picker, with the API stubbed.

const terminal = {
  found: true,
  productId: '9N0DX20HK701',
  title: 'Windows Terminal',
  shortDescription: 'The new Windows Terminal.',
  description: 'The Windows Terminal is a modern, fast, efficient, powerful, and productive terminal application.',
  developer: 'Microsoft Corporation',
  publisher: 'Microsoft Corporation',
  productKind: 'Application',
  rating: 4.5,
  ratingCount: 51000,
  category: 'Developer tools',
  price: { amount: 0, currency: 'USD' },
  displayPrice: 'Free',
  logoImage: 'http://store-images.s-microsoft.com/image/apps.terminal.logo',
  currentPackage: 'Microsoft.WindowsTerminal_3001.24.12741.0_neutral_~_8wekyb3d8bbwe',
  packageFamilyName: 'Microsoft.WindowsTerminal_8wekyb3d8bbwe',
  hasAddons: false,
};

const card = (productId: string, title: string, publisher: string) => ({
  productId,
  title,
  publisher,
  developer: publisher,
  thumbnail: null,
  productKind: 'Application',
  displayPrice: 'Free',
});

const chart = (media: string) => ({
  chart: 'top-free',
  media,
  totalResults: 3,
  results:
    media === 'games'
      ? [{ ...card('9NBLGGH2JHXJ', 'Minecraft Launcher', 'Mojang'), productKind: 'Game' }]
      : [card('9NKSQGP7F2NH', 'WhatsApp', 'WhatsApp Inc.'), card('9N0DX20HK701', 'Windows Terminal', 'Microsoft'), card('9NCBCSZSJRSB', 'Spotify', 'Spotify AB')],
});

/** Stubs the API; returns every /api URL the page requested. */
const stubApi = async (page: Page, options: { chartsFail?: boolean; product?: object } = {}) => {
  const requested: string[] = [];
  await page.route('**/api/**', (route) => {
    const url = new URL(route.request().url());
    requested.push(url.pathname + url.search);
    if (url.pathname === '/api/query') {
      return route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify(options.product ?? terminal) });
    }
    if (url.pathname === '/api/charts') {
      if (options.chartsFail) return route.fulfill({ status: 503, contentType: 'application/json', body: '{}' });
      return route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify(chart(url.searchParams.get('media') ?? 'apps')) });
    }
    return route.fulfill({ status: 404, contentType: 'application/json', body: '{"error":"not stubbed"}' });
  });
  return requested;
};

/** Related apps load once the visitor scrolls down to them. */
const scrollToRelatedApps = (page: Page) => page.locator('section[aria-labelledby="related-apps"]').scrollIntoViewIfNeeded();

test.describe('App page', () => {
  test('is the app’s own page: one heading, canonical address, structured data', async ({ page }) => {
    await stubApi(page);
    await page.goto('/product/9N0DX20HK701');

    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Windows Terminal');
    await expect(page.getByRole('heading', { level: 1 })).toHaveCount(1);
    await expect(page).toHaveTitle(/^Windows Terminal for Windows: packages, installer & Product ID \| DanStore$/);
    await expect(page.locator('link[rel="canonical"]')).toHaveAttribute('href', 'https://danstore.kavangi.co.ke/product/9N0DX20HK701');
    await expect(page.locator('link[rel="canonical"]')).toHaveCount(1);
    await expect(page.locator('meta[name="description"]')).toHaveAttribute('content', 'The new Windows Terminal.');
    await expect(page.locator('meta[property="og:image"]')).toHaveAttribute('content', 'https://store-images.s-microsoft.com/image/apps.terminal.logo');

    const ld = await page.locator('script[type="application/ld+json"]').allTextContents();
    const app = ld.map((t) => JSON.parse(t)).find((n) => n['@type'] === 'SoftwareApplication');
    expect(app).toMatchObject({ name: 'Windows Terminal', operatingSystem: 'Windows', applicationCategory: 'DeveloperApplication' });
    expect(app).not.toHaveProperty('aggregateRating');
  });

  test('offers the winget command, copied in one click', async ({ page, context, browserName }) => {
    test.skip(browserName !== 'chromium', 'clipboard permissions are Chromium-only');
    await context.grantPermissions(['clipboard-read', 'clipboard-write']);
    await stubApi(page);
    await page.goto('/product/9N0DX20HK701');

    await expect(page.getByTestId('winget-command')).toHaveText('winget install --id 9N0DX20HK701 --source msstore');
    await page.getByRole('button', { name: 'Copy winget command' }).click();
    expect(await page.evaluate(() => navigator.clipboard.readText())).toBe('winget install --id 9N0DX20HK701 --source msstore');
  });

  test('lists popular apps, leaving out the app itself', async ({ page }) => {
    const requested = await stubApi(page);
    await page.goto('/product/9N0DX20HK701');
    await scrollToRelatedApps(page);

    const related = page.locator('section[aria-labelledby="related-apps"]');
    await expect(related.getByRole('link', { name: /WhatsApp/ })).toHaveAttribute('href', '/product/9NKSQGP7F2NH');
    await expect(related.getByRole('link')).toHaveCount(2);
    expect(requested.some((u) => u.startsWith('/api/charts?chart=top-free&media=apps'))).toBe(true);
  });

  test('a search result links to the canonical app page', async ({ page }) => {
    await stubApi(page);
    await page.route('**/api/search**', (route) =>
      route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify({ totalResults: 1, results: [terminal], nextCursor: null }) })
    );
    await page.goto('/?q=terminal');
    await expect(page.locator('article').getByRole('link', { name: 'Details' })).toHaveAttribute('href', '/product/9N0DX20HK701');
  });
});

// A 16x9 PNG, served for every Store image.
const PNG = Buffer.from('iVBORw0KGgoAAAANSUhEUgAAABAAAAAJCAIAAAC0SDtlAAAAFElEQVR4nGOo6FlFEmIY1TAoNAAARznx4d70gYYAAAAASUVORK5CYII=', 'base64');
const withScreenshots = {
  ...terminal,
  images: [1, 2, 3].map((n) => ({ purpose: 'Screenshot', url: `//store-images.s-microsoft.com/image/apps.shot${n}`, width: 1920, height: 1080 })),
};

test.describe('Screenshots', () => {
  test.beforeEach(async ({ page }) => {
    await stubApi(page, { product: withScreenshots });
    await page.route('**/store-images.s-microsoft.com/**', (route) => route.fulfill({ status: 200, contentType: 'image/png', body: PNG }));
  });

  test('open in a viewer on the page and move between screenshots', async ({ page, context }) => {
    let newTabs = 0;
    context.on('page', () => newTabs++);
    await page.goto('/product/9N0DX20HK701');

    await page.getByRole('button', { name: 'Open screenshot 2 of 3' }).click();
    const viewer = page.getByTestId('screenshot-viewer');
    await expect(viewer.getByRole('img', { name: 'Windows Terminal screenshot 2' })).toBeVisible();
    await expect(viewer.getByText('2 / 3')).toBeVisible();
    await expect(viewer.getByText('Screenshot 2 of 3')).toBeAttached();
    await expect(page).toHaveURL(/\/product\/9N0DX20HK701$/);

    await viewer.getByRole('button', { name: 'Next screenshot' }).click();
    await expect(viewer.getByRole('img', { name: 'Windows Terminal screenshot 3' })).toBeVisible();
    await expect(viewer.getByRole('button', { name: 'Next screenshot' })).toHaveCount(0);

    await page.keyboard.press('ArrowLeft');
    await page.keyboard.press('ArrowLeft');
    await expect(viewer.getByRole('img', { name: 'Windows Terminal screenshot 1' })).toBeVisible();
    await expect(viewer.getByRole('button', { name: 'Previous screenshot' })).toHaveCount(0);

    await viewer.getByRole('button', { name: 'Show screenshot 3' }).click();
    await expect(viewer.getByRole('img', { name: 'Windows Terminal screenshot 3' })).toBeVisible();

    await page.keyboard.press('Escape');
    await expect(viewer).toHaveCount(0);
    // Focus returns to the screenshot last viewed.
    await expect(page.getByRole('button', { name: 'Open screenshot 3 of 3' })).toBeFocused();
    expect(newTabs).toBe(0);
  });

  test('swiping moves between screenshots', async ({ page }) => {
    await page.goto('/product/9N0DX20HK701');
    await page.getByRole('button', { name: 'Open screenshot 1 of 3' }).click();
    const viewer = page.getByTestId('screenshot-viewer');
    const shot = viewer.getByRole('img', { name: 'Windows Terminal screenshot 1' });
    await expect(shot).toBeVisible();

    // A finger dragged right to left across the middle of the screen.
    const { width, height } = page.viewportSize()!;
    await page.mouse.move(width * 0.75, height / 2);
    await page.mouse.down();
    await page.mouse.move(width * 0.3, height / 2, { steps: 5 });
    await page.mouse.up();
    await expect(viewer.getByRole('img', { name: 'Windows Terminal screenshot 2' })).toBeVisible();
    await expect(viewer).toBeVisible();
  });

  test('Back closes the viewer and keeps the app page', async ({ page }) => {
    await page.goto('/about');
    await page.goto('/product/9N0DX20HK701');

    await page.getByRole('button', { name: 'Open screenshot 1 of 3' }).click();
    await expect(page.getByTestId('screenshot-viewer')).toBeVisible();
    await page.goBack();
    await expect(page.getByTestId('screenshot-viewer')).toHaveCount(0);
    await expect(page).toHaveURL(/\/product\/9N0DX20HK701$/);
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Windows Terminal');

    // Closed with the X, the viewer leaves no extra history entry behind.
    await page.getByRole('button', { name: 'Open screenshot 1 of 3' }).click();
    await page.getByTestId('screenshot-viewer').getByRole('button', { name: 'Close' }).click();
    await expect(page.getByTestId('screenshot-viewer')).toHaveCount(0);
    await page.goBack();
    await expect(page).toHaveURL(/\/about$/);
  });
});

test.describe('Moving between pages', () => {
  test('an app picked at the bottom of a page opens at the top', async ({ page }) => {
    await stubApi(page);
    await page.goto('/product/9N0DX20HK701');
    await scrollToRelatedApps(page);
    const link = page.locator('section[aria-labelledby="related-apps"]').getByRole('link', { name: /WhatsApp/ });
    await link.scrollIntoViewIfNeeded();
    expect(await page.evaluate(() => window.scrollY)).toBeGreaterThan(200);

    await link.click();
    await expect(page).toHaveURL(/\/product\/9NKSQGP7F2NH$/);
    await expect.poll(() => page.evaluate(() => window.scrollY)).toBe(0);
  });

  test('the legal pages link to the contact page without reloading', async ({ page }) => {
    await page.goto('/terms');
    await page.evaluate(() => ((window as unknown as { __sameDocument: boolean }).__sameDocument = true));
    await page.getByRole('link', { name: 'contact page' }).click();
    await expect(page).toHaveURL(/\/contact$/);
    expect(await page.evaluate(() => (window as unknown as { __sameDocument?: boolean }).__sameDocument)).toBe(true);
  });
});

test.describe('Store app link', () => {
  test.describe('on Windows', () => {
    test.use({ userAgent: 'Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/129.0 Safari/537.36' });
    test('opens the app in the Microsoft Store app', async ({ page }) => {
      await stubApi(page);
      await page.goto('/product/9N0DX20HK701');
      await expect(page.getByRole('link', { name: 'Open in Store app' })).toHaveAttribute('href', 'ms-windows-store://pdp/?ProductId=9N0DX20HK701');
    });
  });

  test.describe('elsewhere', () => {
    test.use({ userAgent: 'Mozilla/5.0 (Macintosh; Intel Mac OS X 14_0) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/17.0 Safari/605.1.15' });
    test('is not offered', async ({ page }) => {
      await stubApi(page);
      await page.goto('/product/9N0DX20HK701');
      await expect(page.getByTestId('winget-command')).toBeVisible();
      await expect(page.getByRole('link', { name: 'Open in Store app' })).toHaveCount(0);
    });
  });
});

/** The home page shows the Store's charts only when asked to. */
const showTopApps = (page: Page) => page.getByRole('button', { name: 'Show top apps' }).click();

test.describe('Home charts', () => {
  test('show the Store’s top free apps and trending games', async ({ page }) => {
    await stubApi(page);
    await page.goto('/');
    await showTopApps(page);
    const top = page.locator('section[aria-labelledby="top-free-heading"]');
    await expect(top.getByRole('link', { name: /WhatsApp/ })).toHaveAttribute('href', '/product/9NKSQGP7F2NH');
    await expect(page.locator('section[aria-labelledby="trending-games-heading"]').getByRole('link', { name: /Minecraft Launcher/ })).toBeVisible();
  });

  test('fall back to the curated list when the Store is unavailable', async ({ page }) => {
    await stubApi(page, { chartsFail: true });
    await page.goto('/');
    await showTopApps(page);
    await expect(page.getByRole('heading', { name: 'Popular downloads' })).toBeVisible({ timeout: 15000 });
    await expect(page.getByRole('link', { name: /Windows Terminal/ })).toHaveAttribute('href', '/packages/9N0DX20HK701?type=ProductId');
  });
});

test.describe('Store region', () => {
  test.use({ locale: 'de-DE' });

  test('starts from the browser locale and follows the visitor’s choice', async ({ page }) => {
    const requested = await stubApi(page);
    await page.goto('/');
    await showTopApps(page);
    await expect(page.locator('section[aria-labelledby="top-free-heading"]').getByRole('link').first()).toBeVisible();
    expect(requested.find((u) => u.startsWith('/api/charts'))).toContain('market=DE&lang=de');

    await page.getByRole('button', { name: /Store region: Germany, Deutsch/ }).click();
    await page.getByLabel('Store region', { exact: true }).click();
    await page.getByRole('option', { name: 'Kenya' }).click();
    // Picking from the list leaves the panel open for the next choice.
    await page.getByLabel('Language', { exact: true }).click();
    await page.getByRole('option', { name: 'English', exact: true }).click();
    await expect.poll(() => requested.some((u) => u.includes('market=KE&lang=en'))).toBe(true);
    await page.keyboard.press('Escape');
    await expect(page.getByRole('button', { name: /Store region: Kenya, English/ })).toBeVisible();

    // Remembered across visits.
    requested.length = 0;
    await page.reload();
    await expect(page.getByRole('button', { name: /Store region: Kenya, English/ })).toBeVisible();
    await showTopApps(page);
    await expect.poll(() => requested.find((u) => u.startsWith('/api/charts')) ?? '').toContain('market=KE&lang=en');
  });

  test('the header still fits a phone screen', async ({ page }) => {
    await page.setViewportSize({ width: 360, height: 740 });
    await stubApi(page);
    await page.goto('/');
    await expect(page.getByRole('button', { name: /Store region/ })).toBeVisible();
    expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(360);
  });
});

test.describe('Packages page', () => {
  test('offers winget next to the files and links to the app page', async ({ page }) => {
    await stubApi(page);
    await page.route('**/api/packages**', (route) =>
      route.fulfill({
        status: 200,
        contentType: 'application/json',
        body: JSON.stringify({ productId: '9N0DX20HK701', name: 'Windows Terminal', source: 'windowsupdate', totalPackages: 0, packages: [] }),
      })
    );
    await page.goto('/packages/9N0DX20HK701?type=ProductId');
    await expect(page.getByTestId('winget-command')).toHaveText('winget install --id 9N0DX20HK701 --source msstore');
    await expect(page.getByRole('link', { name: 'Windows Terminal' }).first()).toHaveAttribute('href', '/product/9N0DX20HK701');
  });
});
