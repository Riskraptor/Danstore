import { expect, test, type Page } from '@playwright/test';

/**
 * Fixes from a full review of the site: navigation that always reaches the
 * home page, honest search wording, descriptions that keep their paragraphs,
 * and a package list that merges duplicate installers and groups
 * dependencies. API responses are stubbed.
 */

const WINDOWS_X64_UA =
  'Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/129.0 Safari/537.36';

const card = (productId: string, title: string, publisher: string) => ({
  productId,
  title,
  publisher,
  developer: publisher,
  thumbnail: null,
  productKind: 'Application',
  displayPrice: 'Free',
});

const stubSearch = async (page: Page) => {
  await page.route('**/api/search**', (route) => {
    const query = new URL(route.request().url()).searchParams.get('query') ?? '';
    const results = /whatsapp/i.test(query)
      ? [card('9NKSQGP7F2NH', 'WhatsApp', 'WhatsApp Inc.')]
      : // The Store answers gibberish with its nearest titles.
        [card('9NT1R1C2HH7J', 'ChatGPT', 'OpenAI'), card('9NBLGGH2JHXJ', 'TradingView', 'TradingView')];
    return route.fulfill({
      status: 200,
      contentType: 'application/json',
      body: JSON.stringify({ totalResults: results.length, results, nextCursor: null }),
    });
  });
  await page.route('**/api/charts**', (route) =>
    route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify({ chart: 'top-free', media: 'apps', totalResults: 0, results: [] }) })
  );
};

test.describe('Home and search', () => {
  test('the logo always leads to the home page, not the last search', async ({ page }) => {
    await stubSearch(page);
    await page.goto('/?q=whatsapp');
    await expect(page.getByRole('heading', { name: 'WhatsApp' })).toBeVisible({ timeout: 15000 });

    await page.getByRole('link', { name: 'DanStore home' }).click();
    await expect(page).toHaveURL(/\/$/);
    await expect(page.getByRole('searchbox', { name: 'Search Windows apps' })).toHaveValue('');
    await expect(page.getByRole('heading', { name: 'WhatsApp' })).toHaveCount(0);

    // A fresh visit to / starts clean too.
    await page.goto('/');
    await expect(page.getByRole('searchbox', { name: 'Search Windows apps' })).toHaveValue('');
  });

  test('loose matches are labelled as closest matches', async ({ page }) => {
    await stubSearch(page);
    await page.goto('/?q=qwxzjvkpltrbn');
    await expect(page.getByText('Nothing matches “qwxzjvkpltrbn”. Closest matches:')).toBeVisible({ timeout: 15000 });
  });

  test('the command palette offers a Store search instead of “no matching commands”', async ({ page }) => {
    await stubSearch(page);
    await page.goto('/');
    // The prerendered page shows before React has started; shortcuts work
    // once it has (ThemeProvider, outermost, sets the class last).
    await expect(page.locator('html')).toHaveClass(/\b(light|dark)\b/);
    await page.keyboard.press('Control+k');
    await page.getByPlaceholder(/type a command/i).fill('whatsapp');
    await expect(page.getByRole('option', { name: /Search the Store for “whatsapp”/ })).toBeVisible();
    await expect(page.getByText('No matching commands.')).toHaveCount(0);
  });
});

test.describe('App page', () => {
  test('keeps the description’s paragraphs and drops divider lines', async ({ page }) => {
    await page.route('**/api/query**', (route) =>
      route.fulfill({
        status: 200,
        contentType: 'application/json',
        body: JSON.stringify({
          found: true,
          productId: '9NKSQGP7F2NH',
          title: 'WhatsApp',
          description: 'No subscription fees*.\r\n\r\nPrivate messaging across the world\r\n\r\n-----------------\r\n\r\nFeedback: Settings > Help',
        }),
      })
    );
    await page.goto('/product/9NKSQGP7F2NH');
    const description = page.getByText(/No subscription fees/);
    await expect(description).toBeVisible({ timeout: 15000 });
    expect(await description.innerText()).toBe('No subscription fees*.\n\nPrivate messaging across the world\n\nFeedback: Settings > Help');
  });
});

test.describe('Package list', () => {
  test.use({ userAgent: WINDOWS_X64_UA });

  const file = (n: number) => `http://tlu.dl.delivery.mp.microsoft.com/filestreamingservice/files/file-${n}?P1=4102444800&P2=sig`;

  test('lists a duplicated installer once, with its languages, scope and file name', async ({ page }) => {
    const hash = '20ad191348684b470ddc4e05204316f3d8e39655f412b3e392a0eef97639daaf';
    const installer = (locale: string, arch: string, digestHex: string, n: number) => ({
      name: 'VLC',
      fileName: `VLC_3.0.23_${arch}_${locale}.exe`,
      type: 'exe',
      architecture: arch,
      version: '3.0.23',
      url: file(n),
      digestAlgorithm: 'SHA256',
      digestHex,
      installerType: 'exe',
      scope: arch === 'x64' ? 'machine' : null,
      locale,
      silentSwitch: '/S',
    });
    await page.route('**/api/packages**', (route) =>
      route.fulfill({
        status: 200,
        contentType: 'application/json',
        body: JSON.stringify({
          productId: 'XPDM1ZW6815MQM',
          name: 'VLC',
          source: 'storefront',
          totalPackages: 3,
          packages: [installer('en-um', 'x64', hash, 1), installer('en-gb', 'x64', hash, 1), installer('en', 'arm64', 'f1fe', 2)],
        }),
      })
    );
    await page.goto('/packages/XPDM1ZW6815MQM?type=ProductId');

    await expect(page.locator('#package-list li:has(a[href*="file-1"])')).toHaveCount(1, { timeout: 15000 });
    const row = page.locator('#package-list li:has(a[href*="file-1"])');
    await expect(row.getByText('en-UM, en-GB')).toBeVisible();
    await expect(row.getByText('All users')).toBeVisible();
    await expect(row.getByText('VLC_3.0.23_x64_en-um.exe')).toBeVisible();
    await expect(page.getByText('MSIX / APPX · 2 files').or(page.getByText('Win32 installer · 2 files'))).toBeVisible();
  });

  test('groups dependencies by package and shows this PC’s builds first', async ({ page }) => {
    const dep = (name: string, arch: string, n: number) => ({
      name,
      fileName: `${name}_14.0.33728.0_${arch}__8wekyb3d8bbwe.appx`,
      type: 'appx',
      architecture: arch,
      url: file(n),
      version: '14.0.33728.0',
      digestHex: `${n}`.padStart(40, 'a'),
      isFramework: true,
    });
    await page.route('**/api/packages**', (route) =>
      route.fulfill({
        status: 200,
        contentType: 'application/json',
        body: JSON.stringify({
          productId: '9N0DX20HK701',
          name: 'Windows Terminal',
          mainPackageName: 'Microsoft.WindowsTerminal',
          source: 'windowsupdate',
          totalPackages: 5,
          packages: [
            dep('Microsoft.VCLibs.140.00.UWPDesktop', 'arm64', 1),
            dep('Microsoft.UI.Xaml.2.8', 'x64', 2),
            dep('Microsoft.VCLibs.140.00.UWPDesktop', 'x64', 3),
            dep('Microsoft.UI.Xaml.2.8', 'arm64', 4),
            { ...dep('Microsoft.WindowsTerminal', 'neutral', 5), isFramework: false, type: 'msixbundle', isBundle: true, bundledArchitectures: ['x64', 'arm64'] },
          ],
        }),
      })
    );
    await page.goto('/packages/9N0DX20HK701?type=ProductId');

    const deps = page.locator('section[aria-label="Dependencies"]');
    await expect(deps.locator('a[href*="file-"]').first()).toBeVisible({ timeout: 15000 });
    // Only this PC's (x64) builds at first, in package name order.
    const links = deps.locator('a[href*="file-"]');
    await expect(links).toHaveCount(2);
    expect(await links.evaluateAll((els) => els.map((el) => el.getAttribute('href')?.match(/file-(\d)/)?.[1]))).toEqual(['2', '3']);

    // Every processor: each package gets a heading over its files.
    await deps.getByRole('button', { name: 'Show all processors (2 more)' }).click();
    await expect(links).toHaveCount(4);
    expect(await deps.locator('li.bg-muted\\/50').allInnerTexts()).toEqual(['UI.Xaml.2.8', 'VCLibs.140.00.UWPDesktop']);
  });
});
