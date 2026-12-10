import { expect, test, type BrowserContext, type Page } from '@playwright/test';

/**
 * The support popup talks to two backend endpoints and sends the visitor
 * to Ko-fi's checkout in a new tab. All of it is stubbed so the suite is
 * deterministic and never depends on the Render backend or on Ko-fi.
 */
const CONFIG = {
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
  customMessage: null,
};

const supporter = (name: string, amount: number, extra: Record<string, unknown> = {}) => ({
  name,
  amount,
  currency: 'USD',
  message: null,
  type: 'Donation',
  tierName: null,
  isSubscription: false,
  isFirstSubscriptionPayment: false,
  atUtc: '2026-01-01T00:00:00Z',
  timeAgo: 'just now',
  ...extra,
});

const feed = (overrides: Record<string, unknown> = {}) => ({
  serverTimeUtc: '2026-01-01T00:00:00Z',
  currency: 'USD',
  liveConfirmation: true,
  totals: {
    count: 2,
    supporterCount: 2,
    subscriptionCount: 0,
    raised: 25,
    byCurrency: [{ currency: 'USD', amount: 25, count: 2 }],
  },
  goal: { amount: 100, title: 'One year of hosting', raised: 25, percent: 25, reached: false },
  recent: [supporter('Ada', 20, { message: 'Love the package explorer!' }), supporter('Grace', 5)],
  newSince: { count: 0, entries: [] },
  ...overrides,
});

const stubKofi = (context: BrowserContext) =>
  context.route('https://ko-fi.com/**', (route) =>
    route.fulfill({ status: 200, contentType: 'text/html', body: '<title>Ko-fi checkout stub</title>' })
  );

const mockBackend = async (page: Page, options: { confirmAfterPolls?: number } = {}) => {
  let polls = 0;
  await page.route('**/api/donate', (route) =>
    route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify(CONFIG) })
  );
  await page.route('**/api/donate/supporters**', (route) => {
    polls += 1;
    const confirm = options.confirmAfterPolls !== undefined && polls > options.confirmAfterPolls;
    const body = feed(confirm ? { newSince: { count: 1, entries: [supporter('Linus', 7.5)] } } : {});
    return route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify(body) });
  });
  return { getPolls: () => polls };
};

const openPopup = async (page: Page) => {
  await page.getByRole('banner').getByRole('link', { name: /support danstore/i }).click();
  const dialog = page.getByRole('dialog', { name: /support danstore/i });
  await expect(dialog).toBeVisible();
  return dialog;
};

test.describe('Support popup', () => {
  test.beforeEach(async ({ context }) => {
    await stubKofi(context);
  });

  test('header and footer open the popup without leaving the page', async ({ page }) => {
    await mockBackend(page);
    await page.goto('/');

    const dialog = await openPopup(page);
    await expect(page).toHaveURL(/\/$/);
    await page.keyboard.press('Escape');
    await expect(dialog).toHaveCount(0);

    await page.getByRole('button', { name: /support this project/i }).click();
    await expect(page.getByRole('dialog')).toBeVisible();
    await expect(page).toHaveURL(/\/$/);
  });

  test('offers one clear checkout button that goes to Ko-fi in a new tab', async ({ page }) => {
    await mockBackend(page);
    await page.goto('/');
    const dialog = await openPopup(page);

    const checkout = dialog.getByTestId('kofi-checkout-link');
    await expect(checkout).toBeVisible();
    await expect(checkout).toHaveText(/continue to ko-fi/i);
    await expect(checkout).toHaveAttribute('href', 'https://ko-fi.com/danstore');
    await expect(checkout).toHaveAttribute('target', '_blank');
    await expect(checkout).toHaveAttribute('rel', /noopener/);

    // One flow only: no tabs, no embedded frame.
    await expect(dialog.getByRole('tab')).toHaveCount(0);
    await expect(dialog.locator('iframe')).toHaveCount(0);
  });

  test('shows the goal and supporters in plain language', async ({ page }) => {
    await mockBackend(page);
    await page.goto('/');
    const dialog = await openPopup(page);

    const progress = dialog.getByRole('progressbar');
    await expect(progress).toHaveAttribute('aria-valuenow', '25');
    await expect(dialog.getByText('$25 of $100')).toBeVisible();

    const wall = dialog.getByTestId('supporter-wall');
    await expect(wall).toContainText(/joined by 2 supporters/i);
    await expect(wall.getByText('Ada')).toBeVisible();
    await expect(wall.getByText('$20')).toBeVisible();

    // No developer chatter anywhere in the popup.
    await expect(dialog.getByText(/webhook|verified|listening|check now|via header|ko-fi\.com\//i)).toHaveCount(0);
  });

  test('waits after checkout opens and thanks the visitor once the payment is confirmed', async ({ page, context }) => {
    // Feed calls: 1 = initial, 2 = first poll after checkout opens, 3+ = paid.
    const backend = await mockBackend(page, { confirmAfterPolls: 2 });
    await page.goto('/');
    const dialog = await openPopup(page);

    await expect(dialog.getByTestId('donation-waiting')).toHaveCount(0);
    const [popup] = await Promise.all([
      context.waitForEvent('page'),
      dialog.getByTestId('kofi-checkout-link').click(),
    ]);
    expect(popup.url()).toBe('https://ko-fi.com/danstore');
    await popup.close();

    const waiting = dialog.getByTestId('donation-waiting');
    await expect(waiting).toBeVisible();
    await expect(waiting).toContainText(/finish your payment/i);
    await expect(dialog.getByTestId('kofi-checkout-link')).toHaveCount(0);

    await expect.poll(backend.getPolls, { timeout: 20_000 }).toBeGreaterThanOrEqual(3);
    const confirmed = dialog.getByTestId('donation-confirmed');
    await expect(confirmed).toBeVisible();
    await expect(confirmed).toContainText(/thank you, linus/i);
    await expect(confirmed).toContainText('$7.50');
    await expect(dialog.getByTestId('donation-waiting')).toHaveCount(0);

    await confirmed.getByRole('button', { name: /done/i }).click();
    await expect(page.getByRole('dialog')).toHaveCount(0);
  });

  test('the confirmation cursor comes from the server clock, not the browser', async ({ page, context }) => {
    const sinceValues: string[] = [];
    await page.route('**/api/donate', (route) =>
      route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify(CONFIG) })
    );
    await page.route('**/api/donate/supporters**', (route) => {
      const since = new URL(route.request().url()).searchParams.get('since');
      if (since) sinceValues.push(since);
      return route.fulfill({
        status: 200,
        contentType: 'application/json',
        // Server is exactly one hour ahead of whatever the browser thinks.
        body: JSON.stringify(feed({ serverTimeUtc: new Date(Date.now() + 3_600_000).toISOString() })),
      });
    });
    await page.goto('/donate');
    await expect(page.getByTestId('supporter-wall')).toBeVisible();

    const [popup] = await Promise.all([
      context.waitForEvent('page'),
      page.getByTestId('kofi-checkout-link').click(),
    ]);
    await popup.close();

    await expect.poll(() => sinceValues.length).toBeGreaterThan(0);
    const skew = Date.parse(sinceValues[0]) - Date.now();
    expect(skew).toBeGreaterThan(3_500_000);
    expect(skew).toBeLessThan(3_700_000);
  });

  test('/donate and /donation are real, refreshable pages with the same panel', async ({ page }) => {
    await mockBackend(page);
    await page.goto('/donate');
    const heading = page.getByRole('heading', { level: 1, name: /help keep danstore running/i });
    await expect(heading).toBeVisible();
    await expect(page.getByTestId('kofi-checkout-link')).toBeVisible();

    await page.reload({ waitUntil: 'domcontentloaded' });
    await expect(heading).toBeVisible();
    await expect(page.getByRole('dialog')).toHaveCount(0);
    await expect(page.getByRole('contentinfo')).toBeVisible();

    // The old address leads to the same page.
    await page.goto('/donation');
    await expect(page).toHaveURL(/\/donate$/);
    await expect(page.getByRole('heading', { level: 1, name: /help keep danstore running/i })).toBeVisible();
  });

  test('still offers Ko-fi when the backend is unavailable', async ({ page }) => {
    await page.route('**/api/donate', (route) =>
      route.fulfill({ status: 502, contentType: 'application/json', body: '{"error":"Bad Gateway"}' })
    );
    await page.route('**/api/donate/supporters**', (route) =>
      route.fulfill({ status: 502, contentType: 'application/json', body: '{"error":"Bad Gateway"}' })
    );
    await page.goto('/donate');

    // The Ko-fi page is public, so checkout never waits on the backend.
    await expect(page.getByTestId('kofi-checkout-link')).toHaveAttribute('href', 'https://ko-fi.com/dkavangi');
    await expect(page.getByText(/server|502|gateway|misconfigured/i)).toHaveCount(0);
  });

  test('nothing crypto-related is left on the page', async ({ page }) => {
    await mockBackend(page);
    await page.goto('/donate');
    await expect(page.getByTestId('kofi-checkout-link')).toBeVisible();
    await expect(page.getByText(/private keys|wallet|cryptocurrency|etherscan|binance/i)).toHaveCount(0);
  });

  test('an unrecognised query string is harmless', async ({ page }) => {
    await mockBackend(page);
    await page.goto('/donate?from=%3Cscript%3Ealert(1)%3C/script%3E');
    await expect(page.getByRole('heading', { level: 1, name: /help keep danstore running/i })).toBeVisible();
    await expect(page.getByText(/alert\(1\)/i)).toHaveCount(0);
  });

  test('fits a phone screen', async ({ page }) => {
    await mockBackend(page);
    await page.setViewportSize({ width: 375, height: 812 });
    await page.goto('/');

    const donateButton = page.getByRole('banner').getByRole('link', { name: /support danstore/i });
    await expect(donateButton).toBeVisible();
    const box = await donateButton.boundingBox();
    expect((box?.x ?? 0) + (box?.width ?? 0)).toBeLessThanOrEqual(375);

    await donateButton.click();
    const dialog = page.getByRole('dialog');
    await expect(dialog).toBeVisible();
    await dialog.evaluate((el) => Promise.all(el.getAnimations().map((a) => a.finished)));
    const dialogBox = await dialog.boundingBox();
    expect((dialogBox?.x ?? 0) + (dialogBox?.width ?? 0)).toBeLessThanOrEqual(375);
    expect(dialogBox?.height ?? 0).toBeLessThanOrEqual(812);
    await expect(dialog.getByTestId('kofi-checkout-link')).toBeInViewport();
  });
});
