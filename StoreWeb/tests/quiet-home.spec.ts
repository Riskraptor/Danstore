import { readFileSync } from 'node:fs';
import { expect, test, type Page } from './fixtures';

/**
 * A first visit downloads almost nothing: the home page is the heading, the
 * search box and plain links, with the Store's charts one click away, and an
 * app page loads its related apps only when the visitor scrolls to them. API
 * responses are stubbed.
 */

const card = (productId: string, title: string, publisher: string) => ({
  productId,
  title,
  publisher,
  developer: publisher,
  thumbnail: `https://store-images.s-microsoft.com/image/apps.${productId}`,
  productKind: 'Application',
  displayPrice: 'Free',
});

const terminal = {
  found: true,
  productId: '9N0DX20HK701',
  title: 'Windows Terminal',
  shortDescription: 'The new Windows Terminal.',
  description: 'The Windows Terminal is a modern terminal application.',
  developer: 'Microsoft Corporation',
  publisher: 'Microsoft Corporation',
  productKind: 'Application',
  displayPrice: 'Free',
  packageFamilyName: 'Microsoft.WindowsTerminal_8wekyb3d8bbwe',
  hasAddons: false,
};

// A 1x1 PNG, served for every Store image.
const PNG = Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==', 'base64');

/** Stubs the API and Store images; returns every URL the page requested. */
const watchRequests = async (page: Page) => {
  const requested: string[] = [];
  page.on('request', (request) => requested.push(request.url()));
  await page.route('**/api/**', (route) => {
    const url = new URL(route.request().url());
    if (url.pathname === '/api/charts') {
      const games = url.searchParams.get('media') === 'games';
      const results = games
        ? [{ ...card('9NBLGGH2JHXJ', 'Minecraft Launcher', 'Mojang'), productKind: 'Game' }]
        : [card('9NKSQGP7F2NH', 'WhatsApp', 'WhatsApp Inc.'), card('9NCBCSZSJRSB', 'Spotify', 'Spotify AB')];
      return route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify({ chart: 'top-free', totalResults: results.length, results }) });
    }
    if (url.pathname === '/api/query') {
      return route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify(terminal) });
    }
    return route.fulfill({ status: 404, contentType: 'application/json', body: '{"error":"not stubbed"}' });
  });
  await page.route('**/store-images.s-microsoft.com/**', (route) => route.fulfill({ status: 200, contentType: 'image/png', body: PNG }));
  return requested;
};

const apiCalls = (urls: string[]) => urls.filter((u) => new URL(u).pathname.startsWith('/api/'));
const appIcons = (urls: string[]) => urls.filter((u) => u.includes('store-images.s-microsoft.com'));

test.describe('A quiet home page', () => {
  test('first visit to / makes no /api calls and loads no app icons', async ({ page }) => {
    const requested = await watchRequests(page);
    await page.goto('/');
    await page.waitForLoadState('load');
    await page.waitForTimeout(4000);

    expect(apiCalls(requested)).toEqual([]);
    expect(appIcons(requested)).toEqual([]);
    // The page is the heading, one sentence and the search box, then quiet content.
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Download Microsoft Store apps as package files');
    await expect(page.getByRole('searchbox', { name: 'Search Windows apps' })).toBeVisible();
    await expect(page.getByRole('button', { name: 'Show top apps' })).toBeVisible();
    await expect(page.getByRole('heading', { name: 'Top free apps' })).toHaveCount(0);
    await expect(page.getByRole('list', { name: 'How DanStore works' })).toHaveCount(0);
  });

  test('Show top apps loads both charts', async ({ page }) => {
    const requested = await watchRequests(page);
    await page.goto('/');
    await expect(page.locator('html')).toHaveClass(/\b(light|dark)\b/);
    expect(apiCalls(requested)).toEqual([]);

    await page.getByRole('button', { name: 'Show top apps' }).click();
    const top = page.locator('section[aria-labelledby="top-free-heading"]');
    const games = page.locator('section[aria-labelledby="trending-games-heading"]');
    await expect(top.getByRole('link', { name: /WhatsApp/ })).toHaveAttribute('href', '/product/9NKSQGP7F2NH');
    await expect(top.getByRole('link', { name: /Spotify/ })).toBeVisible();
    await expect(games.getByRole('link', { name: /Minecraft Launcher/ })).toHaveAttribute('href', '/product/9NBLGGH2JHXJ');
    await expect(page.getByRole('button', { name: 'Show top apps' })).toHaveCount(0);

    const charts = apiCalls(requested).map((u) => new URL(u).searchParams);
    expect(charts.map((p) => `${p.get('chart')}/${p.get('media')}`).sort()).toEqual(['top-free/apps', 'trending/games']);
    // Their icons come with them.
    await expect.poll(() => appIcons(requested).length).toBeGreaterThan(0);
  });

  test('recent searches still show', async ({ page }) => {
    await page.addInitScript(() => localStorage.setItem('danstore:recent-searches', JSON.stringify(['whatsapp', 'terminal'])));
    const requested = await watchRequests(page);
    await page.goto('/');

    await expect(page.getByRole('heading', { name: 'Recent searches' })).toBeVisible();
    await expect(page.getByRole('button', { name: 'whatsapp', exact: true })).toBeVisible();
    await expect(page.getByRole('button', { name: 'Remove terminal from recent searches' })).toBeVisible();
    await page.waitForTimeout(1000);
    expect(apiCalls(requested)).toEqual([]);
  });

  test('prerendered index.html has no popup and no chart rows', async () => {
    const html = readFileSync(new URL('../dist/index.html', import.meta.url), 'utf8');
    const root = html.slice(html.indexOf('<div id="root"'));

    // It is the prerendered home page, heading kept.
    expect(root).toContain('data-prerendered="/"');
    expect(root).toContain('Download Microsoft Store apps as package files</h1>');
    expect(root).toContain('Show top apps');
    // No popup: it only appears in the browser, after the page has started.
    expect(root).not.toContain('Get DanStore for Windows');
    expect(root).not.toContain('aria-modal');
    expect(root).not.toContain('role="dialog"');
    // No charts, no app icons, no numbered steps.
    expect(root).not.toContain('top-free-heading');
    expect(root).not.toContain('trending-games-heading');
    expect(root).not.toContain('Popular downloads');
    expect(root).not.toContain('store-images.s-microsoft.com');
    expect(root).not.toContain('How DanStore works');
  });
});

test.describe('A quiet app page', () => {
  test('related apps load only once they are in view', async ({ page }) => {
    // A short window, so the related apps start well below it.
    await page.setViewportSize({ width: page.viewportSize()!.width, height: 400 });
    const requested = await watchRequests(page);
    await page.goto('/product/9N0DX20HK701');
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Windows Terminal');
    const related = page.locator('section[aria-labelledby="related-apps"]');
    // In its place, waiting, without asking for the chart or any icon.
    await expect(related).toBeAttached();
    await page.waitForTimeout(1500);
    expect(apiCalls(requested).map((u) => new URL(u).pathname)).toEqual(['/api/query']);
    expect(appIcons(requested)).toEqual([]);

    await related.scrollIntoViewIfNeeded();
    await expect(related.getByRole('link', { name: /WhatsApp/ })).toHaveAttribute('href', '/product/9NKSQGP7F2NH');
    expect(apiCalls(requested).filter((u) => new URL(u).pathname === '/api/charts')).toHaveLength(1);
  });
});
