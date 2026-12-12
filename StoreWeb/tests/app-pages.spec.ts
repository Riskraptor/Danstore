import { expect, test, type Page } from './fixtures';
import { renderAppArticle } from '../api/_appPage.js';
import { contrast } from '../src/lib/heroColor.js';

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

/** A listing as the Store gives it: white is the colour nearly every app has. */
const whatsapp = {
  found: true,
  productId: '9NKSQGP7F2NH',
  title: 'WhatsApp',
  description: 'WhatsApp from Meta is a free messaging app.',
  developer: 'WhatsApp Inc.',
  publisher: 'WhatsApp Inc.',
  productKind: 'Application',
  rating: 4.4,
  ratingCount: 2570894,
  category: 'Social',
  price: { amount: 0, currency: 'USD' },
  displayPrice: 'Free',
  releaseDate: '2019-03-13T00:00:00Z',
  lastUpdated: '2026-12-02T10:00:00Z',
  downloadSize: 220200960,
  minWindowsVersion: '10.0.19041.0',
  architectures: ['x64', 'arm64'],
  packageFamilyName: '5319275A.WhatsAppDesktop_cv1g1gvanyjgm',
  websiteUrl: 'https://www.whatsapp.com/',
  backgroundColor: '#FFFFFF',
};

const PRODUCT_URL = 'https://danstore.kavangi.co.ke/product/9NKSQGP7F2NH';

/** "rgb(37, 211, 102)" or "rgba(...)" as "#25D366". */
const hex = (css: string) =>
  `#${(css.match(/\d+(\.\d+)?/g) ?? [])
    .slice(0, 3)
    .map((v) => Math.round(Number(v)).toString(16).padStart(2, '0'))
    .join('')
    .toUpperCase()}`;

/** Takes navigator.share away (or replaces it), before the page's script runs. */
const withShare = (page: Page, mode: 'none' | 'sheet') =>
  page.addInitScript((m) => {
    const share =
      m === 'sheet'
        ? (data: ShareData) => {
            (window as unknown as { shared: ShareData[] }).shared.push(data);
            return Promise.resolve();
          }
        : undefined;
    (window as unknown as { shared: ShareData[] }).shared = [];
    Object.defineProperty(Navigator.prototype, 'share', { value: share, configurable: true, writable: true });
  }, mode);

test.describe('The Store-style app page', () => {
  test('product page leads with Open in DanStore', async ({ page }) => {
    await stubApi(page, { product: whatsapp });
    await page.goto('/product/9NKSQGP7F2NH');

    const actions = page.getByTestId('app-actions');
    const first = actions.getByRole('link').first();
    await expect(first).toHaveAccessibleName('Open in DanStore');
    await expect(first).toHaveAttribute('href', /^danstore:\/\/app\/9NKSQGP7F2NH/);
    // Then Get packages, Share and the "…" menu, in that order.
    const order = await actions
      .locator('a, button')
      .evaluateAll((els) => els.map((el) => el.getAttribute('aria-label') ?? el.textContent?.trim()));
    expect(order).toEqual(['Open in DanStore', 'Get packages', 'Share', 'More options']);
    await expect(actions.getByRole('link', { name: 'Get packages' })).toHaveAttribute('href', '/packages/9NKSQGP7F2NH?type=ProductId');
  });

  test('Report this app links to feedback with the id', async ({ page }) => {
    await stubApi(page);
    await page.goto('/product/9N0DX20HK701');
    await expect(page.getByRole('link', { name: 'Report this app' })).toHaveAttribute(
      'href',
      '/feedback?type=app&id=9N0DX20HK701&name=Windows%20Terminal'
    );
  });

  test('hero uses the app’s colour', async ({ page }) => {
    // WhatsApp's own green: a real colour, not the plain white most listings give.
    await stubApi(page, { product: { ...whatsapp, backgroundColor: '#25D366' } });
    await page.goto('/product/9NKSQGP7F2NH');
    const hero = page.getByTestId('app-hero');
    await expect(hero).toBeVisible();
    expect(hex(await hero.evaluate((el) => getComputedStyle(el).backgroundColor))).toBe('#25D366');
  });

  test('a listing’s plain white keeps the theme’s card, so the dark theme doesn’t glare', async ({ page }) => {
    await page.emulateMedia({ colorScheme: 'dark' });
    await stubApi(page, { product: whatsapp });
    await page.goto('/product/9NKSQGP7F2NH');
    const hero = page.getByTestId('app-hero');
    await expect(hero).toBeVisible();
    const look = await hero.evaluate((el) => ({
      hero: getComputedStyle(el).backgroundColor,
      card: getComputedStyle(document.querySelector('section[aria-labelledby="additional-info-heading"]')!).backgroundColor,
    }));
    expect(look.hero).toBe(look.card);
    expect(look.hero).not.toBe('rgb(255, 255, 255)');
  });

  for (const colour of ['#25D366', '#000000', '#767676'] as const) {
    test(`a coloured app’s hero gets that exact colour, and its text reads on it (${colour})`, async ({ page }) => {
      await stubApi(page, { product: { ...whatsapp, backgroundColor: colour } });
      await page.goto('/product/9NKSQGP7F2NH');
      const hero = page.getByTestId('app-hero');
      await expect(hero).toBeVisible();
      const look = await hero.evaluate((el) => {
        const style = (sel: string, prop: 'color' | 'backgroundColor' | 'fill') =>
          getComputedStyle(el.querySelector(sel) as Element)[prop];
        return {
          hero: getComputedStyle(el).backgroundColor,
          name: style('h1', 'color'),
          publisher: style('[data-testid="app-publisher"]', 'color'),
          publisherLine: getComputedStyle(el.querySelector('[data-testid="app-publisher"]') as Element).textDecorationLine,
          rating: style('[data-testid="app-rating"]', 'color'),
          star: style('[data-testid="app-rating"] svg', 'fill'),
          main: style('[data-testid="app-actions"] a', 'backgroundColor'),
          mainText: style('[data-testid="app-actions"] a', 'color'),
          packages: style('[data-testid="app-actions"] a + a', 'backgroundColor'),
          packagesText: style('[data-testid="app-actions"] a + a', 'color'),
        };
      });
      expect(hex(look.hero)).toBe(colour);
      // Pulled towards the text colour to read, a link keeps its underline.
      expect(look.publisherLine).toBe('underline');
      for (const key of ['name', 'publisher', 'rating'] as const) {
        expect(contrast(hex(look[key]), colour), key).toBeGreaterThanOrEqual(4.5);
      }
      expect(contrast(hex(look.star), colour), 'star').toBeGreaterThanOrEqual(3);
      expect(contrast(hex(look.main), colour), 'Open in DanStore against the colour').toBeGreaterThanOrEqual(3);
      expect(contrast(hex(look.mainText), hex(look.main)), 'Open in DanStore text').toBeGreaterThanOrEqual(4.5);
      expect(contrast(hex(look.packagesText), hex(look.packages)), 'Get packages text').toBeGreaterThanOrEqual(4.5);
    });
  }

  test('Share copies the app’s link when there is no share sheet', async ({ page }) => {
    // What the page puts on the clipboard, caught as it is written: no browser permission needed, so every browser runs this.
    await withShare(page, 'none');
    await page.addInitScript(() => {
      const w = window as unknown as { copied: string[] };
      w.copied = [];
      Object.defineProperty(navigator, 'clipboard', {
        value: {
          writeText: (text: string) => {
            w.copied.push(text);
            return Promise.resolve();
          },
        },
        configurable: true,
      });
    });
    await stubApi(page, { product: whatsapp });
    await page.goto('/product/9NKSQGP7F2NH');

    await page.getByRole('button', { name: 'Share' }).click();
    await expect(page.getByRole('status').filter({ hasText: 'Link copied' })).toBeVisible();
    expect(await page.evaluate(() => (window as unknown as { copied: string[] }).copied)).toEqual([PRODUCT_URL]);
  });

  test('Share says so when the link can’t be copied, without an error', async ({ page }) => {
    const errors: string[] = [];
    page.on('pageerror', (error) => errors.push(error.message));
    await withShare(page, 'none');
    await page.addInitScript(() => {
      Object.defineProperty(navigator, 'clipboard', {
        value: { writeText: () => Promise.reject(new DOMException('Refused', 'NotAllowedError')) },
        configurable: true,
      });
      document.execCommand = () => false;
    });
    await stubApi(page, { product: whatsapp });
    await page.goto('/product/9NKSQGP7F2NH');

    await page.getByRole('button', { name: 'Share' }).click();
    await expect(page.getByRole('status').filter({ hasText: 'Couldn’t copy the link' })).toBeVisible();
    expect(errors).toEqual([]);
  });

  test('Share opens the system’s share sheet when there is one', async ({ page }) => {
    await withShare(page, 'sheet');
    await stubApi(page, { product: whatsapp });
    await page.goto('/product/9NKSQGP7F2NH');

    await page.getByRole('button', { name: 'Share' }).click();
    await expect.poll(() => page.evaluate(() => (window as unknown as { shared: ShareData[] }).shared.map((s) => s.url))).toEqual([PRODUCT_URL]);
    await expect(page.getByText('Link copied')).toHaveCount(0);
  });

  test('the “…” menu opens the Microsoft Store page and works from the keyboard', async ({ page }) => {
    await stubApi(page, { product: whatsapp });
    await page.goto('/product/9NKSQGP7F2NH');

    const more = page.getByRole('button', { name: 'More options' });
    await expect(more).toHaveAttribute('aria-haspopup', 'menu');
    await expect(more).toHaveAttribute('aria-expanded', 'false');
    await more.focus();
    await page.keyboard.press('Enter');

    const menu = page.getByRole('menu', { name: 'More options' });
    await expect(menu).toBeVisible();
    await expect(more).toHaveAttribute('aria-expanded', 'true');
    const store = menu.getByRole('menuitem', { name: /Microsoft Store/ });
    await expect(store).toBeFocused();
    await expect(store).toHaveAttribute('href', 'https://apps.microsoft.com/detail/9NKSQGP7F2NH');
    await expect(store).toHaveAttribute('target', '_blank');

    // Arrow keys move through the items and wrap round; Home and End jump.
    const items = menu.getByRole('menuitem');
    const count = await items.count();
    await page.keyboard.press('ArrowUp');
    await expect(items.nth(count - 1)).toBeFocused();
    await page.keyboard.press('ArrowDown');
    await expect(items.first()).toBeFocused();
    await page.keyboard.press('End');
    await expect(items.nth(count - 1)).toBeFocused();
    await page.keyboard.press('Home');
    await expect(items.first()).toBeFocused();

    // Escape closes it and puts focus back on the button.
    await page.keyboard.press('Escape');
    await expect(menu).toHaveCount(0);
    await expect(more).toBeFocused();
    await expect(more).toHaveAttribute('aria-expanded', 'false');

    // Arrow down on the button opens it too; Tab leaves it closed.
    await page.keyboard.press('ArrowDown');
    await expect(store).toBeFocused();
    await page.keyboard.press('Tab');
    await expect(menu).toHaveCount(0);

    // A click elsewhere closes it.
    await more.click();
    await expect(menu).toBeVisible();
    await page.getByRole('heading', { level: 1 }).click();
    await expect(menu).toHaveCount(0);
  });

  test('the “…” menu: a chosen link closes it, Escape stays in it, leaving closes it, and focus shows', async ({ page }) => {
    await page.context().route('https://apps.microsoft.com/**', (route) =>
      route.fulfill({ status: 200, contentType: 'text/html', body: '<title>Microsoft Store</title>' })
    );
    await stubApi(page, { product: whatsapp });
    await page.goto('/product/9NKSQGP7F2NH');
    const more = page.getByRole('button', { name: 'More options' });
    const menu = page.getByRole('menu', { name: 'More options' });

    // The item with focus has a clear ring, not just a slightly different background.
    await more.focus();
    await page.keyboard.press('Enter');
    const store = menu.getByRole('menuitem', { name: /Microsoft Store/ });
    await expect(store).toBeFocused();
    const ring = await store.evaluate((el) => getComputedStyle(el).boxShadow);
    expect(ring).not.toBe('none');

    // Choosing a link closes the menu and puts focus back on the button.
    const opened = page.waitForEvent('popup');
    await page.keyboard.press('Enter');
    await (await opened).close();
    await expect(menu).toHaveCount(0);
    await expect(more).toBeFocused();

    // Escape closes the menu and goes no further: nothing around it closes too.
    await page.evaluate(() => {
      const w = window as unknown as { escapes: number };
      w.escapes = 0;
      document.addEventListener('keydown', (e) => {
        if (e.key === 'Escape') w.escapes += 1;
      });
    });
    await page.keyboard.press('ArrowDown');
    await expect(store).toBeFocused();
    await page.keyboard.press('Escape');
    await expect(menu).toHaveCount(0);
    await expect(more).toBeFocused();
    expect(await page.evaluate(() => (window as unknown as { escapes: number }).escapes)).toBe(0);

    // Focus that leaves both the menu and its button some other way closes it, and stays where it went.
    await page.keyboard.press('ArrowDown');
    await expect(store).toBeFocused();
    const share = page.getByRole('button', { name: 'Share' });
    await share.focus();
    await expect(menu).toHaveCount(0);
    await expect(share).toBeFocused();
  });

  test('Additional information shows only what the listing gives, with a selectable Product ID', async ({ page }) => {
    await stubApi(page, { product: whatsapp });
    await page.goto('/product/9NKSQGP7F2NH');

    const info = page.locator('section[aria-labelledby="additional-info-heading"]');
    await expect(info.getByRole('heading', { name: 'Additional information' })).toBeVisible();
    for (const [label, value] of [
      ['Published by', 'WhatsApp Inc.'],
      ['Release date', '13 Mar 2019'],
      ['Last updated', '2 Dec 2026'],
      ['Approximate size', '210 MB'],
      ['Category', 'Social'],
      ['Works on', 'Windows 10 2004 or later'],
    ]) {
      const term = info.locator('dt', { hasText: label });
      await expect(term).toBeVisible();
      await expect(term.locator('xpath=following-sibling::dd[1]')).toHaveText(value);
    }
    // Not in this listing, so not on the page.
    await expect(info.locator('dt', { hasText: 'Installed size' })).toHaveCount(0);
    await expect(info.locator('dt', { hasText: 'Developed by' })).toHaveCount(0);
    await expect(info.getByRole('link', { name: 'Website' })).toHaveAttribute('href', 'https://www.whatsapp.com/');

    const id = info.getByTestId('product-id');
    await expect(id).toHaveText('9NKSQGP7F2NH');
    expect(await id.evaluate((el) => getComputedStyle(el).userSelect)).not.toBe('none');
    await id.selectText();
    expect(await page.evaluate(() => window.getSelection()?.toString())).toBe('9NKSQGP7F2NH');
  });

  test('a listing with almost nothing in it shows no empty rows', async ({ page }) => {
    await stubApi(page, { product: { found: true, productId: '9NKSQGP7F2NH', title: 'Sparse', rating: 0, releaseDate: '0001-01-01T00:00:00Z' } });
    await page.goto('/product/9NKSQGP7F2NH');
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Sparse');

    const info = page.locator('section[aria-labelledby="additional-info-heading"]');
    await expect(info.locator('dt')).toHaveText(['Product ID']);
    await expect(page.getByTestId('app-rating')).toHaveCount(0);
    await expect(page.locator('main')).not.toContainText(/undefined|N\/A|NaN|null/);
  });

  test('the lookup card stays off app pages and on the details tool', async ({ page }) => {
    await stubApi(page);
    await page.goto('/product/9N0DX20HK701');
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Windows Terminal');
    await expect(page.getByLabel('App, link or identifier')).toHaveCount(0);

    await page.goto('/query');
    await expect(page.getByLabel('App, link or identifier')).toBeVisible();
  });

  test('the server-rendered copy says what the page says', async ({ page }) => {
    const product = { ...whatsapp, backgroundColor: '#25D366', supportUrl: 'https://faq.whatsapp.com/', capabilities: ['runFullTrust'] };
    // What crawlers get, as text: one line per piece of text between tags.
    const served = renderAppArticle(product, [])
      .replace(/<[^>]+>/g, '\n')
      .replace(/&lt;/g, '<')
      .replace(/&gt;/g, '>')
      .replace(/&quot;/g, '"')
      .replace(/&#39;/g, "'")
      .replace(/&amp;/g, '&')
      .split('\n')
      .map((line) => line.replace(/\s+/g, ' ').trim())
      .filter(Boolean);
    expect(served).toContain('Open in DanStore');
    expect(served).toContain('Additional information');
    expect(served).toContain('Technical details');

    await stubApi(page, { product });
    await page.goto('/product/9NKSQGP7F2NH');
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('WhatsApp');
    // Both copies keep the other IDs in a closed "Technical details"; open it to read them.
    await page.locator('main details').getByText('Technical details', { exact: true }).click();
    const shown = (await page.locator('main').innerText()).replace(/\s+/g, ' ');
    const missing = served.filter((line) => !shown.includes(line));
    expect(missing).toEqual([]);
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

    await viewer.getByRole('button', { name: 'Next picture' }).click();
    await expect(viewer.getByRole('img', { name: 'Windows Terminal screenshot 3' })).toBeVisible();
    await expect(viewer.getByRole('button', { name: 'Next picture' })).toHaveCount(0);

    await page.keyboard.press('ArrowLeft');
    await page.keyboard.press('ArrowLeft');
    await expect(viewer.getByRole('img', { name: 'Windows Terminal screenshot 1' })).toBeVisible();
    await expect(viewer.getByRole('button', { name: 'Previous picture' })).toHaveCount(0);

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

  test('A screenshot that fails while the viewer is open leaves the viewer on the same picture', async ({ page }) => {
    // Screenshot 1 is held back until the test lets it fail (its small and full-size copies alike).
    let fail = () => {};
    const failed = new Promise<void>((resolve) => (fail = resolve));
    await page.route('**/store-images.s-microsoft.com/image/apps.shot1*', async (route) => {
      await failed;
      await route.fulfill({ status: 404, body: '' });
    });
    await page.goto('/product/9N0DX20HK701');
    const viewer = page.getByTestId('screenshot-viewer');
    const shown = viewer.locator('img[alt^="Windows Terminal screenshot"]').first();

    await page.getByRole('button', { name: 'Open screenshot 2 of 3' }).click();
    await expect(shown).toHaveAttribute('src', /apps\.shot2/);
    fail();
    await expect(page.locator('button[data-shot]')).toHaveCount(2);
    // The same picture, now number 1 of 2.
    await expect(viewer).toBeVisible();
    await expect(shown).toHaveAttribute('src', /apps\.shot2/);
    await expect(viewer.getByText('1 / 2')).toBeVisible();

    // The last one stays open too when one before it drops out.
    await page.keyboard.press('Escape');
    await page.getByRole('button', { name: 'Open screenshot 2 of 2' }).click();
    await expect(shown).toHaveAttribute('src', /apps\.shot3/);
    await expect(viewer.getByText('2 / 2')).toBeVisible();
  });

  test('the last screenshot stays open when one before it fails', async ({ page }) => {
    let fail = () => {};
    const failed = new Promise<void>((resolve) => (fail = resolve));
    await page.route('**/store-images.s-microsoft.com/image/apps.shot1*', async (route) => {
      await failed;
      await route.fulfill({ status: 404, body: '' });
    });
    await page.goto('/product/9N0DX20HK701');
    const viewer = page.getByTestId('screenshot-viewer');

    await page.getByRole('button', { name: 'Open screenshot 3 of 3' }).click();
    await expect(viewer.locator('img[alt^="Windows Terminal screenshot"]').first()).toHaveAttribute('src', /apps\.shot3/);
    fail();
    await expect(page.locator('button[data-shot]')).toHaveCount(2);
    await expect(viewer).toBeVisible();
    await expect(viewer.locator('img[alt^="Windows Terminal screenshot"]').first()).toHaveAttribute('src', /apps\.shot3/);
    await expect(viewer.getByText('2 / 2')).toBeVisible();
  });

  test('a full-size picture that won’t load shows the small one, says so, and can try again', async ({ page }) => {
    // The small copies (640 pixels wide or less) load; screenshot 2's full-size copy never does.
    const bigAsked: string[] = [];
    await page.route('**/store-images.s-microsoft.com/image/apps.shot2*', (route) => {
      const width = Number(new URL(route.request().url()).searchParams.get('w'));
      if (width > 0 && width <= 640) return route.fulfill({ status: 200, contentType: 'image/png', body: PNG });
      bigAsked.push(route.request().url());
      return route.fulfill({ status: 404, body: '' });
    });
    await page.goto('/product/9N0DX20HK701');
    await page.getByRole('button', { name: 'Open screenshot 2 of 3' }).click();
    const viewer = page.getByTestId('screenshot-viewer');

    const status = viewer.getByRole('status');
    await expect(status).toContainText('Couldn’t load the full-size picture.');
    await expect(viewer.getByRole('img', { name: 'Windows Terminal screenshot 2' })).toHaveAttribute('src', /w=640/);
    await expect(viewer.getByRole('img', { name: 'Windows Terminal screenshot 2' })).toBeVisible();
    const asked = bigAsked.length;
    expect(asked).toBeGreaterThan(0);

    await status.getByRole('button', { name: 'Try again' }).click();
    await expect.poll(() => bigAsked.length).toBeGreaterThan(asked);
    await expect(viewer.getByRole('status')).toContainText('Couldn’t load the full-size picture.');
  });

  test('the spinner says a picture is loading', async ({ page }) => {
    let release = () => {};
    const released = new Promise<void>((resolve) => (release = resolve));
    await page.route('**/store-images.s-microsoft.com/image/apps.shot1*', async (route) => {
      const width = Number(new URL(route.request().url()).searchParams.get('w'));
      if (width > 640) await released;
      await route.fulfill({ status: 200, contentType: 'image/png', body: PNG });
    });
    await page.goto('/product/9N0DX20HK701');
    await page.getByRole('button', { name: 'Open screenshot 1 of 3' }).click();
    const viewer = page.getByTestId('screenshot-viewer');
    await expect(viewer.getByRole('status')).toHaveText('Loading picture');
    release();
    await expect(viewer.getByRole('status')).toHaveCount(0);
  });

  test('every screenshot is in the row, and the viewer fetches only the one shown and its neighbours', async ({ page }) => {
    await stubApi(page, {
      product: {
        ...terminal,
        images: Array.from({ length: 12 }, (_, i) => ({ purpose: 'Screenshot', url: `//store-images.s-microsoft.com/image/apps.shot${i + 1}`, width: 1920, height: 1080 })),
      },
    });
    const fullSize = new Set<string>();
    page.on('request', (request) => {
      const url = new URL(request.url());
      if (!url.hostname.endsWith('store-images.s-microsoft.com')) return;
      const width = Number(url.searchParams.get('w'));
      // The viewer asks for 960 pixels or more; the row 640 and the viewer's strip 160.
      if (width >= 960) fullSize.add(url.pathname.split('.').pop()!);
    });
    await page.goto('/product/9N0DX20HK701');
    await expect(page.locator('button[data-shot]')).toHaveCount(12);
    await expect(page.getByRole('button', { name: 'Open screenshot 12 of 12' })).toBeAttached();

    await page.getByRole('button', { name: 'Open screenshot 1 of 12' }).click();
    await expect(page.getByTestId('screenshot-viewer').getByRole('img', { name: 'Windows Terminal screenshot 1' })).toBeVisible();
    await page.waitForTimeout(500);
    expect([...fullSize].sort()).toEqual(['shot1', 'shot2']);
  });

  test('closing the viewer fetches no other full-size picture on its way out', async ({ page }) => {
    const fullSize: string[] = [];
    page.on('request', (request) => {
      const url = new URL(request.url());
      if (url.hostname.endsWith('store-images.s-microsoft.com') && Number(url.searchParams.get('w')) >= 960) fullSize.push(url.pathname.split('.').pop()!);
    });
    await page.goto('/product/9N0DX20HK701');
    await page.getByRole('button', { name: 'Open screenshot 3 of 3' }).click();
    const viewer = page.getByTestId('screenshot-viewer');
    await expect(viewer.getByRole('img', { name: 'Windows Terminal screenshot 3' })).toBeVisible();
    await page.waitForTimeout(500);
    const before = fullSize.length;

    await page.keyboard.press('Escape');
    await expect(viewer).toHaveCount(0);
    await page.waitForTimeout(500);
    // While it fades out, the viewer keeps showing screenshot 3 rather than fetching screenshot 1.
    expect(fullSize.slice(before)).toEqual([]);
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

// A game with two trailers and three screenshots. The trailer server answers
// with a playlist in the Store's shape; its pieces never arrive.
const TRAILERS = 'https://cdn.trailers.xboxservices.com/trailers/53D0C6AE/is/content/microsoftassets/';
const withTrailers = {
  ...withScreenshots,
  productId: '9PP5G1F0C2B6',
  title: 'Halo Infinite',
  productKind: 'Game',
  trailers: [
    { title: 'Halo Infinite - Campaign', image: 'https://store-images.s-microsoft.com/image/apps.campaign', width: 1920, height: 1080, hls: `${TRAILERS}e6307196-AVS.m3u8` },
    { title: 'Operation Infinite', image: 'https://store-images.s-microsoft.com/image/apps.operation', width: 1920, height: 1080, hls: `${TRAILERS}d8418c63-AVS.m3u8` },
  ],
};
const TRAILER_MASTER = `#EXTM3U
#EXT-X-VERSION:7
#EXT-X-MEDIA:TYPE=AUDIO,GROUP-ID="audio",LANGUAGE="en",NAME="[Original]",DEFAULT=YES,AUTOSELECT=YES,URI="audio-en.mp4.m3u8"
#EXT-X-STREAM-INF:BANDWIDTH=1200000,RESOLUTION=640x360,CODECS="avc1.64001e,mp4a.40.2",AUDIO="audio"
v360.mp4.m3u8
#EXT-X-STREAM-INF:BANDWIDTH=4000000,RESOLUTION=1280x720,CODECS="avc1.64001f,mp4a.40.2",AUDIO="audio"
v720.mp4.m3u8
`;

test.describe('Trailers on the app page', () => {
  test.beforeEach(async ({ page }) => {
    await stubApi(page, { product: withTrailers });
    await page.route('**/store-images.s-microsoft.com/**', (route) => route.fulfill({ status: 200, contentType: 'image/png', body: PNG }));
  });

  const stubTrailerServer = async (page: Page) => {
    const asked: string[] = [];
    await page.route('https://cdn.trailers.xboxservices.com/**', (route) => {
      const file = new URL(route.request().url()).pathname.split('/').pop()!;
      asked.push(file);
      const headers = { 'Access-Control-Allow-Origin': '*' };
      if (file.endsWith('-AVS.m3u8')) return route.fulfill({ status: 200, contentType: 'application/x-mpegURL', headers, body: TRAILER_MASTER });
      if (file.endsWith('.m3u8')) {
        const name = file.replace(/\.m3u8$/, '');
        return route.fulfill({
          status: 200,
          contentType: 'application/x-mpegURL',
          headers,
          body: `#EXTM3U\n#EXT-X-VERSION:7\n#EXT-X-TARGETDURATION:35\n#EXT-X-PLAYLIST-TYPE:VOD\n#EXT-X-MAP:URI="${name}-init.mp4"\n#EXTINF:34.0,\n${name}-1.m4s\n#EXT-X-ENDLIST\n`,
        });
      }
      // Pieces of video never arrive: the player stays waiting.
      return new Promise<void>(() => {});
    });
    return asked;
  };

  test('come first in the row, under “Trailers and screenshots”, each with a play badge', async ({ page }) => {
    await page.goto('/product/9PP5G1F0C2B6');
    await expect(page.getByRole('heading', { level: 2, name: 'Trailers and screenshots' })).toBeVisible();
    const row = page.locator('section[aria-labelledby="screenshots-heading"] ul > li button');
    await expect(row).toHaveCount(5);
    expect(await row.evaluateAll((buttons) => buttons.map((b) => b.getAttribute('aria-label')))).toEqual([
      'Play trailer 1 of 2: Halo Infinite',
      'Play trailer 2 of 2: Halo Infinite',
      'Open screenshot 1 of 3',
      'Open screenshot 2 of 3',
      'Open screenshot 3 of 3',
    ]);
    await expect(row.nth(0).locator('[data-play-badge]')).toBeVisible();
    await expect(row.nth(2).locator('[data-play-badge]')).toHaveCount(0);
  });

  test('a trailer plays in the viewer with the trailer player, with sound, and steps on to the screenshots', async ({ page }) => {
    const scripts: string[] = [];
    page.on('request', (request) => {
      if (request.resourceType() === 'script') scripts.push(new URL(request.url()).pathname);
    });
    const asked = await stubTrailerServer(page);
    await page.goto('/product/9PP5G1F0C2B6');
    await expect(page.getByRole('button', { name: 'Play trailer 1 of 2: Halo Infinite' })).toBeVisible();
    // Nothing of the player until a trailer is opened.
    expect(scripts.filter((s) => /\/assets\/hls[-.]/.test(s))).toEqual([]);
    expect(asked).toEqual([]);

    await page.getByRole('button', { name: 'Play trailer 1 of 2: Halo Infinite' }).click();
    const viewer = page.getByTestId('screenshot-viewer');
    await expect(viewer.getByText('Trailer 1 of 2')).toBeVisible();
    const video = viewer.locator('video');
    await expect(video).toHaveAttribute('aria-label', 'Halo Infinite: Trailer 1 of 2');
    await expect.poll(() => asked.find((f) => /^v\d+\.mp4\.m3u8$/.test(f))).toBe('v720.mp4.m3u8');
    expect(await video.evaluate((v: HTMLVideoElement) => v.muted)).toBe(false);
    await expect(viewer.getByRole('button', { name: 'Show trailer 2' })).toBeVisible();

    await viewer.getByRole('button', { name: 'Next picture' }).click();
    await expect(viewer.getByText('Trailer 2 of 2')).toBeVisible();
    await expect(viewer.locator('video')).toHaveAttribute('aria-label', 'Halo Infinite: Trailer 2 of 2');

    await viewer.getByRole('button', { name: 'Next picture' }).click();
    await expect(viewer.getByRole('img', { name: 'Halo Infinite screenshot 1' })).toBeVisible();
    await expect(viewer.getByText('1 / 3')).toBeVisible();
    await expect(viewer.locator('video')).toHaveCount(0);

    await page.keyboard.press('Escape');
    await expect(page.getByRole('button', { name: 'Open screenshot 1 of 3' })).toBeFocused();
  });

  test('closing the viewer starts no trailer and loads no player, and the trailer playing stops at once', async ({ page }) => {
    type Frame = { videos: (string | null)[]; trailerPaused: boolean | null };
    await page.addInitScript(() => {
      const w = window as unknown as { __plays: string[]; __closing: Frame[]; __trailer?: HTMLMediaElement };
      // Every play() asked for, by the video's name.
      w.__plays = [];
      const play = HTMLMediaElement.prototype.play;
      HTMLMediaElement.prototype.play = function (this: HTMLMediaElement) {
        w.__plays.push(this.getAttribute('aria-label') ?? '');
        return play.call(this);
      };
      // From Escape until the viewer has gone: each frame's videos, and whether the trailer was playing.
      w.__closing = [];
      document.addEventListener(
        'keydown',
        (event) => {
          if (event.key !== 'Escape') return;
          const frames: Frame[] = (w.__closing = []);
          const tick = () => {
            const viewer = document.querySelector('[data-testid="screenshot-viewer"]');
            frames.push({
              videos: viewer ? [...viewer.querySelectorAll('video')].map((v) => v.getAttribute('aria-label')) : [],
              trailerPaused: w.__trailer ? w.__trailer.paused : null,
            });
            if (viewer && frames.length < 300) requestAnimationFrame(tick);
          };
          requestAnimationFrame(tick);
        },
        true,
      );
    });
    const scripts: string[] = [];
    page.on('request', (request) => {
      if (request.resourceType() === 'script') scripts.push(new URL(request.url()).pathname);
    });
    const asked = await stubTrailerServer(page);
    const closing = () => page.evaluate(() => (window as unknown as { __closing: Frame[] }).__closing);
    const plays = () => page.evaluate(() => (window as unknown as { __plays: string[] }).__plays);
    await page.goto('/product/9PP5G1F0C2B6');
    const viewer = page.getByTestId('screenshot-viewer');

    // Closed from a screenshot: nothing of the player, during the fade or after it.
    await page.getByRole('button', { name: 'Open screenshot 1 of 3' }).click();
    await expect(viewer.getByRole('img', { name: 'Halo Infinite screenshot 1' })).toBeVisible();
    await page.keyboard.press('Escape');
    await expect(viewer).toHaveCount(0);
    await page.waitForTimeout(1000);
    expect((await closing()).flatMap((frame) => frame.videos)).toEqual([]);
    expect(scripts.filter((s) => /\/assets\/hls[-.]/.test(s))).toEqual([]);
    expect(asked).toEqual([]);
    expect(await plays()).toEqual([]);

    // Closed from trailer 2: it stops at once, with no sound during the fade, and trailer 1 never starts.
    await page.getByRole('button', { name: 'Play trailer 2 of 2: Halo Infinite' }).click();
    const video = viewer.locator('video');
    await expect(video).toHaveAttribute('aria-label', 'Halo Infinite: Trailer 2 of 2');
    await expect.poll(() => asked.includes('v720.mp4.m3u8')).toBe(true);
    await expect.poll(() => video.evaluate((v: HTMLVideoElement) => v.paused)).toBe(false);
    await video.evaluate((v: HTMLVideoElement) => ((window as unknown as { __trailer: HTMLMediaElement }).__trailer = v));
    await page.keyboard.press('Escape');
    await expect(viewer).toHaveCount(0);
    await page.waitForTimeout(1000);
    const frames = await closing();
    expect(frames.length).toBeGreaterThan(0);
    expect(frames.flatMap((frame) => frame.videos)).toEqual([]);
    expect(frames.map((frame) => frame.trailerPaused)).not.toContain(false);
    expect(asked).not.toContain('e6307196-AVS.m3u8');
    expect((await plays()).filter((label) => label !== 'Halo Infinite: Trailer 2 of 2')).toEqual([]);
  });

  test('only trailers: the row is titled “Trailers”', async ({ page }) => {
    await page.unrouteAll({ behavior: 'ignoreErrors' });
    await stubApi(page, { product: { ...withTrailers, images: [] } });
    await page.goto('/product/9PP5G1F0C2B6');
    await expect(page.getByRole('heading', { level: 2, name: 'Trailers', exact: true })).toBeVisible();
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
