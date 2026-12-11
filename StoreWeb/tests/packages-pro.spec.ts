import { expect, test, type BrowserContext, type Page } from './fixtures';

/**
 * The package explorer: the files a PC needs, the download script, link
 * expiry, Win32 installers, and the shortcuts into it from search, the
 * product page and the command palette. Responses are stubbed with the shape
 * StoreAPI returns for real apps (Windows Terminal, VS Code), so the tests
 * run without the backend.
 */

const WINDOWS_X64_UA =
  'Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/129.0 Safari/537.36';

// P1 is the link's expiry (Unix seconds): far in the future, so the download page accepts it.
const url = (n: number) => `http://tlu.dl.delivery.mp.microsoft.com/filestreamingservice/files/file-${n}?P1=4102444800&P2=sig`;
const inMinutes = (m: number) => new Date(Date.now() + m * 60_000).toISOString();

const dep = (name: string, arch: string, n: number) => ({
  name,
  fileName: `${name}_14.0.33728.0_${arch}__8wekyb3d8bbwe.appx`,
  type: 'appx',
  architecture: arch,
  url: url(n),
  version: '14.0.33728.0',
  size: 6_000_000,
  digest: 'h2VpDinRGUSRY9f04ZJbJoQDWD8=',
  digestAlgorithm: 'SHA1',
  digestHex: `${n}`.padStart(40, 'a'),
  isFramework: true,
  isBundle: false,
  bundledArchitectures: [],
});

const bundle = (version: string, n: number) => ({
  name: 'Microsoft.WindowsTerminal',
  fileName: `Microsoft.WindowsTerminal_${version}_neutral_~_8wekyb3d8bbwe.msixbundle`,
  type: 'msixbundle',
  architecture: 'neutral',
  url: url(n),
  version,
  size: 22_314_574,
  digestAlgorithm: 'SHA1',
  digestHex: `${n}`.padStart(40, 'b'),
  isFramework: false,
  isBundle: true,
  bundledArchitectures: ['x64', 'x86', 'arm64'],
  minWindowsVersion: '10.0.19041.0',
});

const terminal = (expiresAt: string) => ({
  productId: '9N0DX20HK701',
  name: 'Windows Terminal',
  packageFamilyName: 'Microsoft.WindowsTerminal_8wekyb3d8bbwe',
  mainPackageName: 'Microsoft.WindowsTerminal',
  source: 'windowsupdate',
  linksExpireAt: expiresAt,
  totalPackages: 7,
  packages: [
    dep('Microsoft.VCLibs.140.00.UWPDesktop', 'x86', 1),
    dep('Microsoft.VCLibs.140.00.UWPDesktop', 'x64', 2),
    dep('Microsoft.VCLibs.140.00.UWPDesktop', 'arm64', 3),
    bundle('3001.24.10921.0', 4),
    bundle('3001.24.12741.0', 5),
    dep('Microsoft.UI.Xaml.2.8', 'x64', 6),
    dep('Microsoft.UI.Xaml.2.8', 'arm64', 7),
  ],
});

const stubPackages = async (page: Page, body: unknown) => {
  let calls = 0;
  await page.route('**/api/packages**', (route) => {
    calls++;
    return route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify(body) });
  });
  return () => calls;
};

test.describe('Packages for this PC', () => {
  test.use({ userAgent: WINDOWS_X64_UA });

  test('recommends the newest app and matching dependencies, and scripts their download', async ({ page }) => {
    await stubPackages(page, terminal(inMinutes(12)));
    await page.goto('/packages?id=9N0DX20HK701&type=ProductId');

    await expect(page.getByText('3 files install this app on your x64 PC')).toBeVisible({ timeout: 15000 });
    // The older bundle is hidden until asked for.
    await expect(page.getByText('3001.24.10921.0', { exact: true })).toHaveCount(0);
    await page.getByRole('switch', { name: 'Latest versions only' }).click();
    await expect(page.getByText('3001.24.10921.0', { exact: true })).toBeVisible();

    const [download] = await Promise.all([
      page.waitForEvent('download'),
      page.getByRole('button', { name: 'Download script' }).click(),
    ]);
    expect(download.suggestedFilename()).toBe('Windows-Terminal-download.ps1');
    const script = await (await download.createReadStream()).toArray().then((chunks) => Buffer.concat(chunks).toString('utf8'));
    expect(script).toContain('Microsoft.VCLibs.140.00.UWPDesktop_14.0.33728.0_x64__8wekyb3d8bbwe.appx');
    expect(script).toContain('Microsoft.UI.Xaml.2.8_14.0.33728.0_x64__8wekyb3d8bbwe.appx');
    expect(script).toContain('Microsoft.WindowsTerminal_3001.24.12741.0_neutral_~_8wekyb3d8bbwe.msixbundle');
    expect(script).not.toContain('_x86__');
    expect(script).not.toContain('3001.24.10921.0');
    expect(script).toContain("Algorithm = 'SHA1'");
  });

  test('selecting files enables bulk actions', async ({ page }) => {
    await stubPackages(page, terminal(inMinutes(12)));
    await page.goto('/packages?id=9N0DX20HK701&type=ProductId');
    await page.getByRole('button', { name: 'Select these' }).click({ timeout: 15000 });
    await expect(page.getByText('3 selected')).toBeVisible();
    await expect(page.getByRole('button', { name: 'PowerShell script' })).toBeEnabled();
    await page.getByRole('button', { name: 'Clear selection' }).click();
    await expect(page.getByText('3 selected')).toHaveCount(0);
  });

  test('loads the toaster with the first notice, then shows it', async ({ page, context }) => {
    await context.grantPermissions(['clipboard-read', 'clipboard-write']);
    const toaster: string[] = [];
    const stylesheets: string[] = [];
    page.on('request', (request) => {
      const { pathname } = new URL(request.url());
      if (/\/Toasts[-.][^/]*$/.test(pathname)) toaster.push(request.url());
      if (pathname.endsWith('.css')) stylesheets.push(request.url());
    });
    await stubPackages(page, terminal(inMinutes(12)));
    await page.goto('/packages?id=9N0DX20HK701&type=ProductId');
    await page.getByRole('button', { name: 'Select these' }).click({ timeout: 15000 });
    expect(toaster).toEqual([]);

    await page.getByRole('button', { name: 'Copy links' }).click();
    await expect(page.getByText('3 links copied')).toBeVisible();
    expect(toaster).toHaveLength(1);
    // The page carries its stylesheet inline; lazy chunks must not fetch it again.
    expect(stylesheets).toEqual([]);
  });
});

test.describe('Packages from a phone', () => {
  test.use({ userAgent: 'Mozilla/5.0 (iPhone; CPU iPhone OS 17_0 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/17.0 Mobile/15E148 Safari/604.1' });

  test('asks which PC the files are for', async ({ page }) => {
    await stubPackages(page, terminal(inMinutes(12)));
    await page.goto('/packages?id=9N0DX20HK701&type=ProductId');
    await expect(page.getByText('Which PC is this for?')).toBeVisible({ timeout: 15000 });
    await page.getByRole('button', { name: 'ARM64', exact: true }).click();
    await expect(page.getByText('3 files install this app on an arm64 PC')).toBeVisible();
  });
});

test.describe('Expiring download links', () => {
  test('counts down, then disables links and fetches fresh ones', async ({ page }) => {
    const calls = await stubPackages(page, terminal(new Date(Date.now() - 1000).toISOString()));
    await page.goto('/packages?id=9N0DX20HK701&type=ProductId');

    await expect(page.getByRole('status').filter({ hasText: 'Links expired' })).toBeVisible({ timeout: 15000 });
    await expect(page.getByRole('link', { name: /^Download/ })).toHaveCount(0);
    await expect(page.getByText('Link expired').first()).toBeVisible();

    const before = calls();
    await page.getByRole('button', { name: 'Get fresh links' }).click();
    await expect.poll(calls).toBeGreaterThan(before);
  });

  test('shows the time left while links are valid', async ({ page }) => {
    await stubPackages(page, terminal(inMinutes(12)));
    await page.goto('/packages?id=9N0DX20HK701&type=ProductId');
    await expect(page.getByText(/Links valid for 1[12]m/)).toBeVisible({ timeout: 15000 });
    await expect(page.getByRole('link', { name: /^Download/ }).first()).toHaveAttribute('href', url(5));
  });
});

test.describe('Download button', () => {
  // Microsoft's files are served as attachments, which the browser turns
  // into a download wherever the navigation happens.
  const serveFiles = (context: BrowserContext) =>
    context.route('http://tlu.dl.delivery.mp.microsoft.com/**', (route) =>
      route.fulfill({
        status: 200,
        contentType: 'application/octet-stream',
        headers: { 'content-disposition': 'attachment; filename=file.appx' },
        body: 'PK\u0003\u0004',
      })
    );

  test('opens a tab that starts the download and stays open, leaving this page alone', async ({ page, context }) => {
    await stubPackages(page, terminal(inMinutes(12)));
    await serveFiles(context);
    await page.goto('/packages?id=9N0DX20HK701&type=ProductId');

    const link = page.locator(`#package-list a[href="${url(5)}"]`);
    await expect(link).toBeVisible({ timeout: 15000 });
    await expect(link).toHaveAttribute('target', '_blank');
    await expect(link).not.toHaveAttribute('download', /.*/);
    const pageUrl = page.url();

    const [tab] = await Promise.all([context.waitForEvent('page'), link.click()]);
    const download = tab.waitForEvent('download');
    await expect(tab).toHaveURL(/\/download\.html\?u=/);
    await expect(tab.getByRole('heading', { name: 'Your download is starting' })).toBeVisible();
    await expect(tab.getByText('Microsoft.WindowsTerminal_3001.24.12741.0_neutral_~_8wekyb3d8bbwe.msixbundle')).toBeVisible();
    await expect(tab.getByText('· 21.3 MB')).toBeVisible();
    expect((await download).url()).toBe(url(5));

    // The tab stays, with a way to try again and the fix for a blocked download.
    await expect(tab.getByRole('link', { name: 'Start it again' })).toHaveAttribute('href', url(5));
    await expect(tab.getByText(/choose Keep/)).toBeVisible();
    expect(page.url()).toBe(pageUrl);
  });

  test('each download gets its own tab, so quick clicks never cancel each other', async ({ page, context }) => {
    await stubPackages(page, terminal(inMinutes(12)));
    await serveFiles(context);
    await page.goto('/packages?id=9N0DX20HK701&type=ProductId');

    const first = page.locator(`#package-list a[href="${url(2)}"]`);
    const second = page.locator(`#package-list a[href="${url(6)}"]`);
    await expect(first).toBeVisible({ timeout: 15000 });

    const downloads: string[] = [];
    context.on('page', (tab) => tab.on('download', (d) => downloads.push(d.url())));
    await first.click();
    await second.click();
    await expect.poll(() => [...downloads].sort(), { timeout: 15000 }).toEqual([url(2), url(6)]);
  });

  // Chrome silently drops an http download that an https page opens itself;
  // opened from a sandboxed frame it asks the visitor instead. The download
  // tab starts http files through that frame.
  test('the download tab opens http files from the sandboxed download frame', async ({ page, context }) => {
    await stubPackages(page, terminal(inMinutes(12)));
    await serveFiles(context);
    // Collect the frame's confirmations of what it opened, in every page.
    await context.addInitScript(() => {
      const w = window as unknown as { __opened: string[] };
      w.__opened = [];
      window.addEventListener('message', (e) => {
        if (e.data?.type === 'danstore:download-started') w.__opened.push(e.data.url);
      });
    });
    await page.goto('/packages?id=9N0DX20HK701&type=ProductId');

    const link = page.locator(`#package-list a[href="${url(5)}"]`);
    await expect(link).toBeVisible({ timeout: 15000 });
    const [tab] = await Promise.all([context.waitForEvent('page'), link.click()]);
    const download = await tab.waitForEvent('download');
    expect(download.url()).toBe(url(5));
    await expect(tab.locator('iframe[src="/download-frame.html"]')).toHaveAttribute('sandbox', 'allow-scripts allow-top-navigation allow-downloads');
    expect(await tab.evaluate(() => (window as unknown as { __opened: string[] }).__opened)).toEqual([url(5)]);
  });

  test('the download tab still downloads when the download frame cannot load', async ({ page, context }) => {
    await stubPackages(page, terminal(inMinutes(12)));
    await serveFiles(context);
    await context.route('**/download-frame.html', (route) => route.fulfill({ status: 404, body: '' }));
    await page.goto('/packages?id=9N0DX20HK701&type=ProductId');

    const link = page.locator(`#package-list a[href="${url(5)}"]`);
    await expect(link).toBeVisible({ timeout: 15000 });
    const [tab] = await Promise.all([context.waitForEvent('page'), link.click()]);
    expect((await tab.waitForEvent('download', { timeout: 15000 })).url()).toBe(url(5));
  });

  test('if a popup blocker stops the tab, the download starts from this page', async ({ page, context }) => {
    await stubPackages(page, terminal(inMinutes(12)));
    await serveFiles(context);
    await page.addInitScript(() => {
      window.open = () => null;
    });
    await page.goto('/packages?id=9N0DX20HK701&type=ProductId');

    const link = page.locator(`#package-list a[href="${url(5)}"]`);
    await expect(link).toBeVisible({ timeout: 15000 });
    let opened = 0;
    context.on('page', () => opened++);
    const download = page.waitForEvent('download', { timeout: 15000 });
    await link.click();
    expect((await download).url()).toBe(url(5));
    expect(opened).toBe(0);
  });

  test('ctrl/cmd-click is left to the browser', async ({ page, context }) => {
    await stubPackages(page, terminal(inMinutes(12)));
    await page.goto('/packages?id=9N0DX20HK701&type=ProductId');

    const link = page.locator(`#package-list a[href="${url(5)}"]`);
    await expect(link).toBeVisible({ timeout: 15000 });
    let opened = 0;
    context.on('page', () => opened++);
    // Not followed: only checks the page did not take over the click.
    await link.evaluate((a) => a.addEventListener('click', (e) => e.preventDefault()));
    await link.click({ modifiers: ['ControlOrMeta'] });
    await page.waitForTimeout(500);
    expect(opened).toBe(0);
  });
});

test.describe('Download page', () => {
  test('refuses links that are not Microsoft downloads', async ({ page }) => {
    await page.goto(`/download.html?u=${encodeURIComponent('https://evil.example/setup.exe')}`);
    await expect(page.getByRole('heading', { name: 'Not a download link' })).toBeVisible();
    await page.waitForTimeout(600);
    expect(page.url()).toContain('/download.html');
  });

  test('says when a link has expired instead of opening it', async ({ page }) => {
    const expired = 'http://tlu.dl.delivery.mp.microsoft.com/filestreamingservice/files/old?P1=1&P2=sig';
    await page.goto(`/download.html?u=${encodeURIComponent(expired)}`);
    await expect(page.getByRole('heading', { name: 'This link has expired' })).toBeVisible();
  });
});

test.describe('Win32 installers', () => {
  test('lists the publisher installers with SHA-256 checksums', async ({ page }) => {
    await stubPackages(page, {
      productId: 'XP9KHM4BK9FZ7Q',
      name: 'Visual Studio Code',
      source: 'storefront',
      mainPackageName: 'Visual Studio Code',
      linksExpireAt: null,
      totalPackages: 1,
      packages: [
        {
          name: 'Visual Studio Code',
          fileName: 'Visual_Studio_Code_1.113.0_x64_en-us.exe',
          type: 'exe',
          architecture: 'x64',
          url: 'https://cdn.storeedgefd.dsx.mp.microsoft.com/wus2/cachedpackages/x/file',
          version: '1.113.0',
          size: 0,
          digestAlgorithm: 'SHA256',
          digestHex: '9490453f2d73eb32f365c631bbad3b9d4837af27ce31ad6cb3dad56c50b0a5fa',
          installerType: 'exe',
          scope: 'user',
        },
      ],
    });
    await page.goto('/packages?id=XP9KHM4BK9FZ7Q&type=ProductId');
    await expect(page.getByRole('region', { name: 'Installers' })).toBeVisible({ timeout: 15000 });
    await expect(page.getByText(/Links valid for/)).toHaveCount(0);
    await page.getByRole('button', { name: /show details for Visual Studio Code/i }).click();
    await expect(page.getByText('SHA-256', { exact: true })).toBeVisible();
    await expect(page.getByText(/Get-FileHash -Algorithm SHA256/)).toBeVisible();
    // HTTPS links don't get the "served over HTTP" warning.
    await expect(page.getByText(/served over HTTP/i)).toHaveCount(0);
  });

  test('explains when the publisher prohibits downloads', async ({ page }) => {
    await page.route('**/api/packages**', (route) =>
      route.fulfill({
        status: 404,
        contentType: 'application/json',
        body: JSON.stringify({
          error: true,
          downloadProhibited: true,
          message: 'The publisher does not allow direct downloads of this app. Install it from the Microsoft Store.',
        }),
      })
    );
    await page.goto('/packages?id=XP8LFCZM790F6B&type=ProductId');
    await expect(page.getByText('Downloads not offered')).toBeVisible({ timeout: 15000 });
    await expect(page.getByText(/publisher does not allow direct downloads/)).toBeVisible();
  });
});

test.describe('Shortcuts into an app', () => {
  test('pasting a Store link into search offers the app directly', async ({ page }) => {
    let searched = false;
    await page.route('**/api/search**', (route) => {
      searched = true;
      return route.fulfill({ status: 200, contentType: 'application/json', body: '{"totalResults":0,"results":[]}' });
    });
    await page.goto('/');
    await page.getByPlaceholder(/search apps/i).fill('https://apps.microsoft.com/detail/9n0dx20hk701?hl=en-US');
    await expect(page.getByText('Microsoft Store app detected')).toBeVisible();
    await expect(page.getByRole('link', { name: /get packages/i })).toHaveAttribute('href', '/packages/9N0DX20HK701?type=ProductId');
    await page.waitForTimeout(600);
    expect(searched).toBe(false);
  });

  test('pasting a package family name picks the identifier type', async ({ page }) => {
    await page.goto('/packages');
    await page.getByLabel('App, link or identifier').fill('Microsoft.WindowsTerminal_8wekyb3d8bbwe');
    await expect(page.getByText('Detected a Package Family Name')).toBeVisible();
    // The type sits under Advanced options, which shows the detected value while closed.
    await expect(page.getByRole('button', { name: /Advanced options/ })).toContainText('Package Family Name');
    await page.getByRole('button', { name: /Advanced options/ }).click();
    await expect(page.getByRole('combobox', { name: 'Identifier type' })).toContainText('Package Family Name');
  });

  test('the command palette opens an app from a pasted ID', async ({ page }) => {
    await page.goto('/');
    // The prerendered page shows before React has started; shortcuts work
    // once it has (ThemeProvider, outermost, sets the class last).
    await expect(page.locator('html')).toHaveClass(/\b(light|dark)\b/);
    await page.keyboard.press('Control+k');
    await page.getByPlaceholder(/type a command/i).fill('XP9KHM4BK9FZ7Q');
    await page.getByRole('option', { name: /get packages for XP9KHM4BK9FZ7Q/i }).click();
    await expect(page).toHaveURL(/\/packages\/XP9KHM4BK9FZ7Q/);
  });
});

test.describe('App details', () => {
  const product = {
    found: true,
    productId: '9N0DX20HK701',
    title: 'Windows Terminal',
    developer: 'Microsoft Corporation',
    publisher: 'Microsoft Corporation',
    productKind: 'Application',
    // A zero rating means "unrated" and must not render as a stray "0".
    rating: 0,
    ratingCount: 0,
    category: 'Developer tools',
    price: { amount: 0, currency: 'USD' },
    architectures: ['x64', 'x86', 'arm64'],
    capabilities: ['runFullTrust', 'internetClient'],
    minWindowsVersion: '10.0.19041.0',
    currentPackage: 'Microsoft.WindowsTerminal_3001.24.12741.0_neutral_~_8wekyb3d8bbwe',
    packageFamilyName: 'Microsoft.WindowsTerminal_8wekyb3d8bbwe',
    alternateIds: [{ type: 'LegacyWindowsStoreProductId', value: '44afa56f-c460-473a-a65c-bed3aacd1a63' }],
    hasAddons: false,
  };

  test('shows requirements and identifiers, and opens packages by product ID', async ({ page }) => {
    await page.route('**/api/query**', (route) =>
      route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify(product) })
    );
    // Looked up by package family name: actions must still use the product ID.
    await page.goto('/query?id=Microsoft.WindowsTerminal_8wekyb3d8bbwe&type=PackageFamilyName');
    await expect(page.getByRole('heading', { name: 'Windows Terminal' })).toBeVisible({ timeout: 15000 });
    await expect(page.getByText('Windows 10 2004 or later')).toBeVisible();
    await expect(page.getByText('3001.24.12741.0')).toBeVisible();
    await expect(page.getByText('Full trust (classic desktop app)')).toBeVisible();
    // The Product ID stays in view; the other IDs wait, closed, under "Technical details".
    await expect(page.getByTestId('product-id')).toHaveText('9N0DX20HK701');
    const details = page.locator('details').filter({ has: page.getByText('Technical details', { exact: true }) });
    await expect(details).not.toHaveAttribute('open');
    await expect(details.getByText('Legacy Windows Store Product ID')).toBeHidden();
    await expect(details.getByText('Package family name')).toBeHidden();
    await details.getByText('Technical details', { exact: true }).click();
    await expect(details.getByText('Legacy Windows Store Product ID')).toBeVisible();
    await expect(details.getByText('Microsoft.WindowsTerminal_8wekyb3d8bbwe')).toBeVisible();
    await expect(page.getByRole('heading', { name: 'Identifiers' })).toHaveCount(0);
    await expect(page.getByRole('link', { name: /get packages/i })).toHaveAttribute('href', '/packages/9N0DX20HK701?type=ProductId');
    // The Store's own page is in the "…" menu, as in the Microsoft Store.
    await page.getByRole('button', { name: 'More options' }).click();
    await expect(page.getByRole('menuitem', { name: /microsoft store/i })).toHaveAttribute('href', 'https://apps.microsoft.com/detail/9N0DX20HK701');
    await expect(page.locator('main').getByText(/^0$/)).toHaveCount(0);
  });

  test('a bare /product link always means a product ID', async ({ page }) => {
    let requested = '';
    await page.route('**/api/query**', (route) => {
      requested = route.request().url();
      return route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify(product) });
    });
    await page.goto('/query');
    // Leave a different type selected in the session, as a previous lookup would.
    await page.getByLabel('App, link or identifier').fill('Microsoft.WindowsTerminal_8wekyb3d8bbwe');
    await expect(page.getByRole('button', { name: /Advanced options/ })).toContainText('Package Family Name');
    await page.waitForTimeout(500); // session state is saved after a short debounce
    await page.goto('/product/9N0DX20HK701');
    await expect(page.getByRole('heading', { name: 'Windows Terminal' })).toBeVisible({ timeout: 15000 });
    expect(requested).toContain('type=ProductId');
  });
});

test.describe('Touch screens', () => {
  test.use({ viewport: { width: 390, height: 844 }, hasTouch: true });

  test('copy buttons are visible without hovering', async ({ page }) => {
    await page.route('**/api/convert**', (route) =>
      route.fulfill({
        status: 200,
        contentType: 'application/json',
        body: JSON.stringify({ productId: '9NKSQGP7F2NH', title: 'WhatsApp', packageFamilyName: '5319275A.WhatsAppDesktop_cv1g1gvanyjgm', alternateIds: [] }),
      })
    );
    await page.goto('/convert?id=9NKSQGP7F2NH&type=ProductId');
    const copy = page.getByRole('button', { name: 'Copy Product ID' });
    await expect(copy).toBeVisible({ timeout: 15000 });
    expect(await copy.evaluate((el) => getComputedStyle(el).opacity)).toBe('1');
  });
});
