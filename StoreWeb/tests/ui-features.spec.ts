import { expect, test, type Page } from '@playwright/test';

/**
 * Covers the three UI features: the expandable package details row, the
 * featured guide on /guides, and donation modal focus handling.
 *
 * The backend is not reachable from CI sandboxes, so package responses are
 * stubbed with the exact shape StoreAPI returns (see StoreAPI/Program.cs).
 */

const PACKAGES_RESPONSE = {
  productId: '9WZDNCRFHVN5',
  name: 'Test App',
  totalPackages: 2,
  packages: [
    {
      name: 'Contoso.TestApp',
      fileName: 'Contoso.TestApp_1.2.3.0_x64__8wekyb3d8bbwe.msixbundle',
      type: 'msixbundle',
      architecture: 'x64',
      url: 'https://tlu.dl.delivery.mp.microsoft.com/filestreamingservice/files/abc-123',
      updateId: '11111111-2222-3333-4444-555555555555',
      resourceId: 'res-9001',
      version: '1.2.3.0',
      size: 5242880,
      digest: 'Zm9vYmFyZGlnZXN0dmFsdWU9PQ==',
    },
    {
      // A package with no optional metadata: the details row must not invent
      // fields for it.
      name: 'Contoso.Runtime',
      fileName: '',
      type: 'appx',
      architecture: 'arm64',
      url: '',
      updateId: '',
      resourceId: '',
      version: '2.0.0.0',
      size: 1048576,
      digest: '',
    },
  ],
};

async function stubPackages(page: Page) {
  await page.route('**/api/packages**', (route) =>
    route.fulfill({
      status: 200,
      contentType: 'application/json',
      body: JSON.stringify(PACKAGES_RESPONSE),
    })
  );
}

test.describe('Package details row', () => {
  test.beforeEach(async ({ page }) => {
    await stubPackages(page);
    await page.goto('/packages?id=9WZDNCRFHVN5&type=ProductId');
    await expect(page.getByRole('region', { name: 'App' })).toBeVisible({ timeout: 15000 });
  });

  test('expands and collapses, showing real backend fields', async ({ page }) => {
    const toggle = page.getByRole('button', { name: /show details for Contoso\.TestApp/i });
    await expect(toggle).toHaveAttribute('aria-expanded', 'false');

    await toggle.click();
    await expect(
      page.getByRole('button', { name: /hide details for Contoso\.TestApp/i })
    ).toHaveAttribute('aria-expanded', 'true');

    // Real values from the response are rendered.
    await expect(page.getByText('11111111-2222-3333-4444-555555555555')).toBeVisible();
    await expect(page.getByText('res-9001')).toBeVisible();
    await expect(page.getByText('Zm9vYmFyZGlnZXN0dmFsdWU9PQ==')).toBeVisible();
    // The file name shows on the row and again in the details.
    await expect(page.getByText('Contoso.TestApp_1.2.3.0_x64__8wekyb3d8bbwe.msixbundle')).toHaveCount(2);
    // Source is derived from the real download URL host.
    await expect(page.getByText('tlu.dl.delivery.mp.microsoft.com', { exact: true })).toBeVisible();

    // The digest must not be labelled with an algorithm the API never reports.
    await expect(page.getByText(/SHA-?256/i)).toHaveCount(0);

    // Collapsing hides the details again.
    await page.getByRole('button', { name: /hide details for Contoso\.TestApp/i }).click();
    await expect(page.getByText('res-9001')).toHaveCount(0);
  });

  test('omits fields the backend did not return', async ({ page }) => {
    await page.getByRole('button', { name: /show details for Contoso\.Runtime/i }).click();
    // This package has no updateId/digest/url, so those labels must be absent.
    await expect(page.getByText('Update ID')).toHaveCount(0);
    await expect(page.getByText('File digest')).toHaveCount(0);
    await expect(page.getByText('Download URL')).toHaveCount(0);
  });

  test('only one details row is open at a time', async ({ page }) => {
    await page.getByRole('button', { name: /show details for Contoso\.TestApp/i }).click();
    await expect(page.getByText('res-9001')).toBeVisible();

    await page.getByRole('button', { name: /show details for Contoso\.Runtime/i }).click();
    await expect(page.getByText('res-9001')).toHaveCount(0);
  });
});

test.describe('Package details row with colliding package fields', () => {
  // Regression guard: packages can share a name (architecture variants) and
  // even a download URL. Keying the open row by any such field expanded every
  // matching row at once.
  const COLLIDING = {
    productId: 'X', name: 'Dup', totalPackages: 3,
    packages: ['x64', 'arm64', 'x86'].map((arch) => ({
      name: 'Contoso.Shared',
      fileName: 'Contoso.Shared.msix',
      type: 'appx',
      architecture: arch,
      url: 'https://tlu.dl.delivery.mp.microsoft.com/filestreamingservice/files/same',
      updateId: `update-${arch}`,
      resourceId: `res-${arch}`,
      version: '1.0.0.0',
      size: 1024,
      digest: 'ZGlnZXN0',
    })),
  };

  test('expands exactly one row when packages share a URL and name', async ({ page }) => {
    await page.route('**/api/packages**', (route) =>
      route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify(COLLIDING) })
    );
    await page.goto('/packages?id=X&type=ProductId');
    await expect(page.getByRole('region', { name: 'App' })).toBeVisible({ timeout: 15000 });

    const toggles = page.getByRole('button', { name: /show details for/i });
    await expect(toggles).toHaveCount(3);
    await toggles.first().click();

    // Exactly one row expanded: not all three.
    await expect(page.getByRole('button', { name: /hide details for/i })).toHaveCount(1);
    await expect(page.getByText(/^res-/)).toHaveCount(1);
  });

  test('filtering never reveals a different package\'s details', async ({ page }) => {
    await page.route('**/api/packages**', (route) =>
      route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify(COLLIDING) })
    );
    await page.goto('/packages?id=X&type=ProductId');
    await expect(page.getByRole('region', { name: 'App' })).toBeVisible({ timeout: 15000 });

    // Open the x64 row, then filter down to arm64: the open row is filtered
    // out, and the arm64 row that takes its place must stay closed.
    await page.getByRole('button', { name: /show details for/i }).first().click();
    await expect(page.getByText('res-x64')).toBeVisible();
    await page.getByRole('searchbox', { name: 'Filter packages' }).fill('arm64');
    await expect(page.getByRole('button', { name: /details for/i })).toHaveCount(1);
    await expect(page.getByRole('button', { name: /hide details for/i })).toHaveCount(0);
    await expect(page.getByText(/^res-/)).toHaveCount(0);
  });
});

test.describe('Guides index', () => {
  test('shows a featured guide plus compact cards', async ({ page }) => {
    await page.goto('/guides');

    const featured = page.getByRole('link', { name: /start here/i });
    await expect(featured).toBeVisible();
    // The featured card links to a real guide and shows its updated date.
    await expect(featured).toHaveAttribute('href', /^\/guides\/.+/);
    await expect(featured.getByText(/updated/i)).toBeVisible();

    // Every guide is reachable: one featured + the rest as cards.
    const guideLinks = page.locator('main a[href^="/guides/"]');
    await expect(guideLinks).toHaveCount(7);

    // Featured link actually navigates.
    await featured.click();
    await expect(page).toHaveURL(/\/guides\/.+/);
    await expect(page.getByRole('heading', { level: 1 })).toBeVisible();
  });
});

test.describe('Donation page accessibility', () => {
  const config = {
    enabled: true,
    provider: 'kofi',
    kofi: {
      username: 'danstore',
      url: 'https://ko-fi.com/danstore',
      embedUrl: 'https://ko-fi.com/danstore/?hidefeed=true&widget=true&embed=true&preview=true',
    },
    currency: 'USD',
    liveConfirmation: true,
    goal: { amount: 100, title: 'One year of hosting' },
    milestones: [],
  };
  const supporters = {
    serverTimeUtc: '2026-01-01T00:00:00Z',
    currency: 'USD',
    liveConfirmation: true,
    totals: { count: 1, supporterCount: 1, subscriptionCount: 0, raised: 40, byCurrency: [] },
    goal: { amount: 100, title: 'One year of hosting', raised: 40, percent: 40, reached: false },
    recent: [],
    newSince: { count: 0, entries: [] },
  };

  test.beforeEach(async ({ page, context }) => {
    await context.route('https://ko-fi.com/**', (route) =>
      route.fulfill({ status: 200, contentType: 'text/html', body: '<title>stub</title>' })
    );
    await page.route('**/api/donate', (route) =>
      route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify(config) })
    );
    await page.route('**/api/donate/supporters**', (route) =>
      route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify(supporters) })
    );
  });

  test('the /donate page keeps focus free, and the popup closes with Escape', async ({ page }) => {
    await page.goto('/donate');
    await expect(page.getByRole('heading', { level: 1, name: /help keep danstore running/i })).toBeVisible();

    // As a page (not a dialog) focus must move freely: nothing may capture it.
    const seen = new Set<string>();
    for (let i = 0; i < 15; i++) {
      await page.keyboard.press('Tab');
      seen.add(
        await page.evaluate(() => {
          const el = document.activeElement as HTMLElement | null;
          return el ? `${el.tagName}:${(el.textContent ?? '').slice(0, 20)}` : 'none';
        })
      );
    }
    expect(seen.size).toBeGreaterThan(3);

    // The popup is a labelled dialog that closes with Escape.
    await page.goto('/');
    await page.getByRole('banner').getByRole('link', { name: /support danstore/i }).click();
    const dialog = page.getByRole('dialog', { name: /support danstore/i });
    await expect(dialog).toBeVisible();
    await page.keyboard.press('Escape');
    await expect(dialog).toHaveCount(0);
  });

  test('exposes goal progress for assistive tech', async ({ page }) => {
    await page.goto('/');
    await page.getByRole('banner').getByRole('link', { name: /support danstore/i }).click();

    const progress = page.getByRole('dialog').getByRole('progressbar');
    await expect(progress).toHaveAttribute('aria-valuenow', '40');
    await expect(progress).toHaveAttribute('aria-valuemax', '100');
    await expect(progress).toHaveAttribute('aria-label', /one year of hosting/i);
  });
});
