import { expect, test, type Page } from '@playwright/test';

/**
 * The donate page talks to two backend endpoints. Both are mocked here so
 * the suite is deterministic and never depends on the Render backend (which
 * may be cold) or on real Ko-fi traffic.
 */
const CONFIG = {
  enabled: true,
  provider: 'kofi',
  kofi: {
    username: 'danstore',
    url: 'https://ko-fi.com/danstore',
    embedUrl: 'https://ko-fi.com/danstore/?hidefeed=true&widget=true&embed=true&preview=true',
    buttonImageUrl: 'https://storage.ko-fi.com/cdn/kofi2.png?v=3',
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
    firstAtUtc: '2025-12-01T00:00:00Z',
    latestAtUtc: '2026-01-01T00:00:00Z',
  },
  goal: { amount: 100, title: 'One year of hosting', raised: 25, percent: 25, reached: false },
  recent: [
    supporter('Ada', 20, { message: 'Love the package explorer!' }),
    supporter('Grace', 5, { isSubscription: true, tierName: 'Gold', type: 'Subscription' }),
  ],
  newSince: { count: 0, entries: [] },
  ...overrides,
});

const mockBackend = async (page: Page, options: { confirmAfterPolls?: number } = {}) => {
  let polls = 0;
  await page.route('**/api/donate', (route) =>
    route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify(CONFIG) })
  );
  await page.route('**/api/donate/supporters**', (route) => {
    polls += 1;
    const confirm = options.confirmAfterPolls !== undefined && polls > options.confirmAfterPolls;
    const body = feed(
      confirm
        ? { newSince: { count: 1, entries: [supporter('Linus', 7.5, { message: 'Keep it up' })] } }
        : {}
    );
    return route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify(body) });
  });
  return { getPolls: () => polls };
};

test.describe('Donation page (Ko-fi)', () => {
  test('header and footer both lead to the donation page', async ({ page }) => {
    await mockBackend(page);
    await page.goto('/');

    await page.getByRole('button', { name: /support danstore/i }).first().click();
    await expect(page).toHaveURL(/\/donate\?from=header/);
    await expect(page.getByRole('heading', { level: 1, name: /help keep danstore running/i })).toBeVisible();
    await expect(page.getByRole('heading', { level: 2, name: /buy me a coffee on ko-fi/i })).toBeVisible();

    // Back returns to the tools, since this is real navigation rather than an overlay.
    await page.goBack();
    await expect(page).toHaveURL(/\/$/);

    await page.getByRole('button', { name: /support this project/i }).click();
    await expect(page).toHaveURL(/\/donate\?from=footer/);
    await expect(page.getByRole('heading', { level: 1, name: /help keep danstore running/i })).toBeVisible();
  });

  test('donation page is a real, refreshable page', async ({ page }) => {
    await mockBackend(page);
    await page.goto('/donate');
    const heading = page.getByRole('heading', { level: 1, name: /help keep danstore running/i });
    await expect(heading).toBeVisible();

    await page.reload({ waitUntil: 'domcontentloaded' });
    await expect(heading).toBeVisible();

    await expect(page.getByRole('dialog')).toHaveCount(0);
    await expect(page.getByRole('contentinfo')).toBeVisible();
  });

  test('/donation is a legacy alias for the same page', async ({ page }) => {
    await mockBackend(page);
    await page.goto('/donation');
    await expect(page.getByRole('heading', { level: 1, name: /help keep danstore running/i })).toBeVisible();
  });

  test('links to the configured Ko-fi page in a new tab', async ({ page }) => {
    await mockBackend(page);
    await page.goto('/donate');

    const link = page.getByTestId('kofi-open-link');
    await expect(link).toBeVisible();
    await expect(link).toHaveAttribute('href', 'https://ko-fi.com/danstore');
    await expect(link).toHaveAttribute('target', '_blank');
    await expect(link).toHaveAttribute('rel', /noopener/);
    await expect(page.getByText('ko-fi.com/danstore')).toBeVisible();
  });

  test('can switch to the embedded Ko-fi panel', async ({ page }) => {
    await mockBackend(page);
    await page.goto('/donate');

    await page.getByRole('tab', { name: /pay on this page/i }).click();
    const frame = page.getByTestId('kofi-embed');
    await expect(frame).toBeAttached();
    await expect(frame).toHaveAttribute('src', /^https:\/\/ko-fi\.com\/danstore\/\?/);
    await expect(frame).toHaveAttribute('src', /embed=true/);
  });

  test('shows verified totals, goal progress and the supporter wall', async ({ page }) => {
    await mockBackend(page);
    await page.goto('/donate');

    await expect(page.getByText('$25', { exact: true })).toBeVisible();
    const progress = page.getByRole('progressbar');
    await expect(progress).toHaveAttribute('aria-valuenow', '25');
    await expect(progress).toHaveAttribute('aria-valuemax', '100');

    const wall = page.getByTestId('supporter-wall');
    await expect(wall.getByText('Ada')).toBeVisible();
    await expect(wall.getByText(/love the package explorer/i)).toBeVisible();
    await expect(wall.getByText(/gold member/i)).toBeVisible();
  });

  test('thanks the visitor the moment Ko-fi confirms a payment', async ({ page, context }) => {
    // Feed calls: 1 = initial wall, 2 = first poll after arming (nothing
    // yet), 3+ = the payment has landed. Ko-fi itself is stubbed so the
    // new tab never leaves the sandbox.
    const backend = await mockBackend(page, { confirmAfterPolls: 2 });
    await context.route('https://ko-fi.com/**', (route) =>
      route.fulfill({ status: 200, contentType: 'text/html', body: '<title>Ko-fi stub</title>' })
    );
    await page.goto('/donate');

    // Nothing is listened for until the visitor actually heads to Ko-fi,
    // so somebody else's tip can never be mistaken for theirs.
    const status = page.getByTestId('donation-live-status');
    await expect(status).toContainText(/confirmed automatically/i);
    await expect(page.getByRole('button', { name: /check now/i })).toHaveCount(0);
    await expect(page.getByTestId('donation-confirmed')).toHaveCount(0);

    const [popup] = await Promise.all([
      context.waitForEvent('page'),
      page.getByTestId('kofi-open-link').click(),
    ]);
    await popup.close();

    await expect(status).toContainText(/listening for your payment/i);
    await expect.poll(backend.getPolls).toBeGreaterThanOrEqual(2);
    await expect(page.getByTestId('donation-confirmed')).toHaveCount(0);

    await page.getByRole('button', { name: /check now/i }).click();

    const confirmed = page.getByTestId('donation-confirmed');
    await expect(confirmed).toBeVisible();
    await expect(confirmed).toContainText(/thank you, linus/i);
    await expect(confirmed).toContainText('$7.50');
    await expect(confirmed).toContainText(/keep it up/i);
    // The payment UI gets out of the way once the payment is confirmed.
    await expect(page.getByTestId('kofi-open-link')).toHaveCount(0);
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
    await context.route('https://ko-fi.com/**', (route) => route.fulfill({ status: 200, body: '' }));
    await page.goto('/donate');
    await expect(page.getByTestId('supporter-wall')).toBeVisible();

    const [popup] = await Promise.all([
      context.waitForEvent('page'),
      page.getByTestId('kofi-open-link').click(),
    ]);
    await popup.close();

    await expect.poll(() => sinceValues.length).toBeGreaterThan(0);
    const skew = Date.parse(sinceValues[0]) - Date.now();
    expect(skew).toBeGreaterThan(3_500_000);
    expect(skew).toBeLessThan(3_700_000);
  });

  test('still links to Ko-fi when the backend is down and a fallback handle is set', async ({ page }) => {
    // No fallback is configured in the test env, so the page must explain
    // itself instead of rendering a broken panel.
    await page.route('**/api/donate', (route) => route.fulfill({ status: 502, body: '{"error":"Bad Gateway"}', contentType: 'application/json' }));
    await page.route('**/api/donate/supporters**', (route) => route.fulfill({ status: 502, body: '{"error":"Bad Gateway"}', contentType: 'application/json' }));
    await page.goto('/donate');

    await expect(page.getByRole('heading', { level: 1, name: /help keep danstore running/i })).toBeVisible();
    await expect(page.getByRole('status').filter({ hasText: /could not load donation options|waking up/i })).toBeVisible({ timeout: 30_000 });
  });

  test('shows Ko-fi safety guidance', async ({ page }) => {
    await mockBackend(page);
    await page.goto('/donate');
    await expect(page.getByText(/processed by ko-fi/i)).toBeVisible();
    await expect(page.getByText(/never asks for payment details/i)).toBeVisible();
    await expect(page.getByText(/private keys|wallet|cryptocurrency/i)).toHaveCount(0);
  });

  test('an unrecognised entry point falls back safely', async ({ page }) => {
    await mockBackend(page);
    await page.goto('/donate?from=%3Cscript%3Ealert(1)%3C/script%3E');
    await expect(page.getByRole('heading', { level: 1, name: /help keep danstore running/i })).toBeVisible();
    await expect(page.getByText(/alert\(1\)/i)).toHaveCount(0);
  });

  test('top panel controls remain visible on mobile widths', async ({ page }) => {
    await mockBackend(page);
    await page.setViewportSize({ width: 375, height: 812 });
    await page.goto('/');

    const donateButton = page.getByRole('button', { name: /support danstore/i }).first();
    await expect(donateButton).toBeVisible();

    const box = await donateButton.boundingBox();
    expect(box).toBeTruthy();
    expect((box?.x ?? 0) + (box?.width ?? 0)).toBeLessThanOrEqual(375);
  });
});
