import { expect, test, type Page } from '@playwright/test';

/**
 * DanStore renders package metadata fetched from Microsoft's services. These
 * tests assume that upstream data could be hostile or malformed and assert the
 * UI never turns it into something dangerous.
 */

const hostilePackages = {
  productId: 'EVIL',
  name: 'Hostile',
  totalPackages: 5,
  packages: [
    {
      name: 'JavascriptScheme',
      fileName: 'evil.msix',
      type: 'appx',
      architecture: 'x64',
      url: 'javascript:alert(document.domain)',
      updateId: 'u1',
      resourceId: 'r1',
      version: '1.0',
      size: 1024,
      digest: 'ZA==',
    },
    {
      name: 'DataScheme',
      fileName: 'evil2.msix',
      type: 'appx',
      architecture: 'x64',
      url: 'data:text/html,<script>alert(1)</script>',
      updateId: 'u2',
      resourceId: 'r2',
      version: '1.0',
      size: 1024,
      digest: 'ZA==',
    },
    {
      name: 'ThirdPartyHost',
      fileName: 'evil3.msix',
      type: 'appx',
      architecture: 'x64',
      // Valid https, but not a Microsoft host: linking to it would let
      // DanStore's download button serve someone else's binary.
      url: 'https://evil.example.com/payload.exe',
      updateId: 'u3',
      resourceId: 'r3',
      version: '1.0',
      size: 1024,
      digest: 'ZA==',
    },
    {
      name: 'LookalikeHost',
      fileName: 'evil4.msix',
      type: 'appx',
      architecture: 'x64',
      // Suffix confusion: ends with the allowed string but is a different domain.
      url: 'https://notmicrosoft.com/payload.exe',
      updateId: 'u4',
      resourceId: 'r4',
      version: '1.0',
      size: 1024,
      digest: 'ZA==',
    },
    {
      name: 'LegitimatePackage',
      fileName: 'good.msix',
      type: 'appx',
      architecture: 'x64',
      url: 'https://tlu.dl.delivery.mp.microsoft.com/filestreamingservice/files/good',
      updateId: 'u5',
      resourceId: 'r5',
      version: '1.0',
      size: 1024,
      digest: 'ZA==',
    },
  ],
};

async function loadHostilePackages(page: Page) {
  await page.route('**/api/packages**', (route) =>
    route.fulfill({
      status: 200,
      contentType: 'application/json',
      body: JSON.stringify(hostilePackages),
    })
  );
  await page.goto('/packages?id=EVIL&type=ProductId');
  await expect(page.locator('#package-list')).toBeVisible({ timeout: 15000 });
}

test.describe('Packages page does not trust backend data', () => {
  test('never renders a non-https or non-Microsoft download link', async ({ page }) => {
    await loadHostilePackages(page);

    // Every rendered link must be https and Microsoft-hosted.
    const hrefs = await page.locator('#package-list a[href]').evaluateAll((els) =>
      els.map((el) => (el as HTMLAnchorElement).getAttribute('href') ?? '')
    );
    expect(hrefs.length).toBeGreaterThan(0);
    for (const href of hrefs) {
      // http is fine: an executing scheme is not. Microsoft serves over http.
      expect(/^https?:\/\//.test(href)).toBe(true);
      const host = new URL(href).hostname;
      expect(
        host === 'microsoft.com' ||
          host.endsWith('.microsoft.com') ||
          host.endsWith('.windowsupdate.com')
      ).toBe(true);
    }

    // No javascript:/data: URL survives anywhere in the list markup.
    const html = await page.locator('#package-list').innerHTML();
    expect(html).not.toContain('javascript:');
    expect(html).not.toContain('data:text/html');
    expect(html).not.toContain('evil.example.com');
    expect(html).not.toContain('notmicrosoft.com');
  });

  test('rows with an unusable URL show no download button', async ({ page }) => {
    await loadHostilePackages(page);

    // Exactly one package has a usable link, so exactly one Download button.
    await expect(page.getByRole('link', { name: /download/i })).toHaveCount(1);
    // The four rejected rows say so instead of offering a link.
    await expect(page.getByText('No verified link')).toHaveCount(4);
  });

  test('the details row hides an unverified URL rather than displaying it', async ({ page }) => {
    await loadHostilePackages(page);

    await page.getByRole('button', { name: /show details for ThirdPartyHost/i }).click();
    // Its other real fields still show...
    await expect(page.getByText('r3', { exact: true })).toBeVisible();
    // ...but no Download URL / Source is presented for an unverified link.
    await expect(page.getByText('Download URL')).toHaveCount(0);
    await expect(page.getByText('evil.example.com')).toHaveCount(0);
  });

  test('a verified package still works end to end', async ({ page }) => {
    await loadHostilePackages(page);

    await page.getByRole('button', { name: /show details for LegitimatePackage/i }).click();
    await expect(page.getByText('tlu.dl.delivery.mp.microsoft.com', { exact: true })).toBeVisible();
    await expect(page.getByRole('link', { name: /download/i })).toHaveAttribute(
      'href',
      'https://tlu.dl.delivery.mp.microsoft.com/filestreamingservice/files/good'
    );
  });

  test('strips control characters and caps oversized fields', async ({ page }) => {
    await page.route('**/api/packages**', (route) =>
      route.fulfill({
        status: 200,
        contentType: 'application/json',
        body: JSON.stringify({
          productId: 'X',
          name: 'X',
          totalPackages: 1,
          packages: [
            {
              // A right-to-left override can make a filename read in reverse,
              // disguising its real extension.
              name: 'safe‮xslx.exe',
              fileName: 'A'.repeat(5000),
              type: 'appx',
              architecture: 'x64',
              url: 'https://tlu.dl.delivery.mp.microsoft.com/filestreamingservice/files/x',
              updateId: 'u',
              resourceId: 'r',
              version: '1.0',
              size: 10,
              digest: 'ZA==',
            },
          ],
        }),
      })
    );
    await page.goto('/packages?id=X&type=ProductId');
    await expect(page.locator('#package-list')).toBeVisible({ timeout: 15000 });

    const tableText = await page.locator('#package-list').innerText();
    // The bidi override character is gone.
    expect(tableText).not.toContain('‮');
    // The 5000-character field is truncated, not rendered whole.
    expect(tableText).not.toContain('A'.repeat(400));
  });
});

test.describe('Search results do not trust backend data', () => {
  test('rejects a javascript: thumbnail URL', async ({ page }) => {
    await page.route('**/api/search**', (route) =>
      route.fulfill({
        status: 200,
        contentType: 'application/json',
        body: JSON.stringify({
          totalResults: 1,
          results: [
            {
              productId: '9ABC',
              title: 'Test',
              developer: 'Dev',
              thumbnail: 'javascript:alert(1)',
            },
          ],
        }),
      })
    );
    await page.goto('/?q=test');
    await expect(page.getByRole('heading', { name: 'Test', exact: true })).toBeVisible({ timeout: 15000 });

    const srcs = await page.locator('main img').evaluateAll((els) =>
      els.map((el) => (el as HTMLImageElement).getAttribute('src') ?? '')
    );
    for (const src of srcs) {
      expect(src.startsWith('javascript:')).toBe(false);
    }
  });
});

test.describe('Rate limiting', () => {
  test('shows one persistent countdown instead of repeated toasts, and blocks further requests', async ({ page }) => {
    let apiCalls = 0;
    await page.route('**/api/**', (route) => {
      apiCalls += 1;
      return route.fulfill({
        status: 429,
        contentType: 'application/json',
        headers: { 'Retry-After': '120' },
        body: JSON.stringify({ error: 'Too Many Requests', retryAfter: 120 }),
      });
    });

    await page.goto('/packages?id=9WZDNCRFHVN5&type=ProductId');

    // A single banner appears with a live countdown.
    const banner = page.getByText(/request limit reached/i);
    await expect(banner).toBeVisible({ timeout: 15000 });
    await expect(page.getByText(/lookups resume in/i)).toBeVisible();

    const callsAfterFirst = apiCalls;

    // Further attempts are short-circuited locally: no new network requests.
    await page.getByRole('button', { name: /get packages/i }).click();
    await page.waitForTimeout(1200);
    expect(apiCalls).toBe(callsAfterFirst);

    // Still exactly one countdown, not a stack of them.
    await expect(page.getByText(/request limit reached/i)).toHaveCount(1);
  });

  test('the countdown survives a page reload', async ({ page }) => {
    await page.route('**/api/**', (route) =>
      route.fulfill({
        status: 429,
        contentType: 'application/json',
        body: JSON.stringify({ error: 'Too Many Requests', retryAfter: 300 }),
      })
    );
    await page.goto('/packages?id=9WZDNCRFHVN5&type=ProductId');
    await expect(page.getByText(/request limit reached/i)).toBeVisible({ timeout: 15000 });

    // Reloading does not clear a server-side window.
    await page.reload({ waitUntil: 'domcontentloaded' });
    await expect(page.getByText(/request limit reached/i)).toBeVisible({ timeout: 15000 });
  });
});

test.describe('Real Microsoft URL shapes still work', () => {
  // Regression guard. Microsoft serves package files and catalogue images over
  // plain http, and images arrive protocol-relative. Requiring https here once
  // hid every Download button and every app icon in production.
  const REAL_SHAPES = {
    productId: 'R',
    name: 'Real',
    totalPackages: 3,
    packages: [
      {
        name: 'HttpDelivery',
        fileName: 'a.msixbundle',
        type: 'msixbundle',
        architecture: 'x64',
        url: 'http://tlu.dl.delivery.mp.microsoft.com/filestreamingservice/files/abc',
        updateId: 'u1', resourceId: 'r1', version: '1.0', size: 10, digest: 'ZA==',
      },
      {
        name: 'HttpWindowsUpdate',
        fileName: 'b.appx',
        type: 'appx',
        architecture: 'x86',
        url: 'http://au.download.windowsupdate.com/d/msdownload/update/software/x.appx',
        updateId: 'u2', resourceId: 'r2', version: '1.0', size: 10, digest: 'ZA==',
      },
      {
        name: 'HttpsDelivery',
        fileName: 'c.appx',
        type: 'appx',
        architecture: 'arm64',
        url: 'https://tlu.dl.delivery.mp.microsoft.com/filestreamingservice/files/def',
        updateId: 'u3', resourceId: 'r3', version: '1.0', size: 10, digest: 'ZA==',
      },
    ],
  };

  test('http Microsoft download URLs still render a Download button', async ({ page }) => {
    await page.route('**/api/packages**', (route) =>
      route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify(REAL_SHAPES) })
    );
    await page.goto('/packages?id=R&type=ProductId');
    await expect(page.locator('#package-list')).toBeVisible({ timeout: 15000 });

    // All three are legitimate Microsoft hosts: none may be hidden.
    await expect(page.getByRole('link', { name: /download/i })).toHaveCount(3);
    await expect(page.getByText('No verified link')).toHaveCount(0);

    // Each href must be the exact string the service returned. Rewriting it
    // (scheme or re-serialisation) can invalidate signed URLs and stops
    // download managers capturing the link.
    const hrefs = await page.locator('#package-list a[href]').evaluateAll((els) =>
      els.map((el) => (el as HTMLAnchorElement).getAttribute('href') ?? '')
    );
    expect(hrefs.sort()).toEqual(REAL_SHAPES.packages.map((p) => p.url).sort());

    // rel must never contain noreferrer: that strips the Referer header from
    // the download request. noopener is fine: it only nulls window.opener.
    const rels = await page.locator('#package-list a[href]').evaluateAll((els) =>
      els.map((el) => (el as HTMLAnchorElement).getAttribute('rel') ?? '')
    );
    for (const rel of rels) expect(rel).not.toContain('noreferrer');

    // Downloads open in a new tab: a plain click opens DanStore's download
    // page there (which starts the file and stays open), and ctrl-click or
    // "open in new tab" get the real link. This page is never navigated away.
    const targets = await page.locator('#package-list a[href]').evaluateAll((els) =>
      els.map((el) => (el as HTMLAnchorElement).getAttribute('target'))
    );
    for (const target of targets) expect(target).toBe('_blank');
  });

  test('protocol-relative and http thumbnails still render', async ({ page }) => {
    await page.route('**/api/search**', (route) =>
      route.fulfill({
        status: 200,
        contentType: 'application/json',
        body: JSON.stringify({
          totalResults: 2,
          results: [
            { productId: '9A', title: 'Protocol Relative', developer: 'Dev',
              thumbnail: '//store-images.s-microsoft.com/image/apps.1.jpg' },
            { productId: '9B', title: 'Plain Http', developer: 'Dev',
              thumbnail: 'http://store-images.s-microsoft.com/image/apps.2.jpg' },
          ],
        }),
      })
    );
    await page.goto('/?q=test');
    await expect(page.getByRole('heading', { name: 'Protocol Relative' })).toBeVisible({ timeout: 15000 });

    // Both cards must render a real <img>, upgraded to https.
    const srcs = await page.locator('main img').evaluateAll((els) =>
      els.map((el) => (el as HTMLImageElement).getAttribute('src') ?? '')
    );
    const storeImages = srcs.filter((s) => s.includes('store-images.s-microsoft.com'));
    expect(storeImages.length).toBe(2);
    for (const src of storeImages) expect(src.startsWith('https://')).toBe(true);
  });
});
