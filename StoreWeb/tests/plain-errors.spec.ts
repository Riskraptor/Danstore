import { expect, test, type Page } from './fixtures';

/**
 * When a lookup fails, people see a plain line saying what to do, never the
 * raw text of the error (an exception, "status code 400", "Failed to fetch").
 * API responses are stubbed.
 */

const RAW = 'System.FormatException: Input string was not in a correct format.';

const json = (status: number, body: unknown) => ({ status, contentType: 'application/json', body: JSON.stringify(body) });

/** Anything not stubbed by a test answers 404, so nothing reaches the real API. */
const quietApi = async (page: Page) => {
  await page.route('**/api/**', (route) => route.fulfill(json(404, { error: 'not stubbed' })));
  await page.route('**/api/charts**', (route) =>
    route.fulfill(json(200, { chart: 'top-free', media: 'apps', totalResults: 0, results: [] })),
  );
};

const product = {
  found: true,
  productId: '9N0DX20HK701',
  title: 'Windows Terminal',
  developer: 'Microsoft Corporation',
  publisher: 'Microsoft Corporation',
  productKind: 'Application',
  hasAddons: true,
};

test.describe('Plain words when something fails', () => {
  for (const [what, answer] of [
    ['a refusal with raw text', { kind: 'reply', status: 400, body: { message: RAW } }],
    ['no connection', { kind: 'abort' }],
  ] as const) {
    test(`an app that won’t load says so plainly (${what})`, async ({ page }) => {
      await quietApi(page);
      await page.route('**/api/query**', (route) =>
        answer.kind === 'abort' ? route.abort('internetdisconnected') : route.fulfill(json(answer.status, answer.body)),
      );
      await page.goto('/query?id=9N0DX20HK701&type=ProductId');
      await expect(page.getByText('We couldn’t load this app. Check your connection and try again.')).toBeVisible({ timeout: 15000 });
      await expect(page.getByText(/FormatException|status code|Failed to fetch|Network Error/)).toHaveCount(0);
      await expect(page.getByRole('button', { name: 'Try again' })).toBeVisible();
    });
  }

  test('packages that won’t load say so plainly, but a publisher’s refusal keeps its own words', async ({ page }) => {
    await quietApi(page);
    let prohibited = false;
    await page.route('**/api/packages**', (route) =>
      route.fulfill(
        prohibited
          ? json(404, {
              error: true,
              message: 'The publisher does not allow direct downloads of this app. Install it from the Microsoft Store.',
              downloadProhibited: true,
              productId: '9WZDNCRFHVN5',
            })
          : json(400, { message: RAW }),
      ),
    );
    await page.goto('/packages?id=9WZDNCRFHVN5&type=ProductId');
    await expect(page.getByText('We couldn’t load this app’s packages. Check your connection and try again.')).toBeVisible({ timeout: 15000 });
    await expect(page.getByText(/FormatException/)).toHaveCount(0);

    prohibited = true;
    await page.goto('/packages?id=9NBLGGH4NNS1&type=ProductId');
    await expect(page.getByText('Downloads not offered')).toBeVisible({ timeout: 15000 });
    await expect(page.getByText('The publisher does not allow direct downloads of this app. Install it from the Microsoft Store.')).toBeVisible();
  });

  test('a search that fails says so plainly', async ({ page }) => {
    await quietApi(page);
    await page.route('**/api/search**', (route) => route.fulfill(json(400, { message: RAW, error: 'Bad Request' })));
    await page.goto('/?q=whatsapp');
    await expect(page.getByText('We couldn’t search the Store. Check your connection and try again.')).toBeVisible({ timeout: 15000 });
    await expect(page.getByText(/FormatException|Bad Request/)).toHaveCount(0);
  });

  test('add-ons that won’t load say to try again in a moment', async ({ page }) => {
    await quietApi(page);
    await page.route('**/api/query**', (route) => route.fulfill(json(200, product)));
    await page.route('**/api/addons**', (route) => route.fulfill(json(500, { message: RAW })));
    await page.goto('/query?id=9N0DX20HK701&type=ProductId');
    await page.getByRole('button', { name: 'Show add-ons' }).click({ timeout: 15000 });
    await expect(page.getByText('We couldn’t load the add-ons. Try again in a moment.')).toBeVisible({ timeout: 15000 });
  });

  for (const path of ['/query?id=9N0DX20HK701&type=ProductId', '/packages?id=9WZDNCRFHVN5&type=ProductId']) {
    test(`the wait after too many lookups reads “You can search again in” (${path.split('?')[0]})`, async ({ page }) => {
      await quietApi(page);
      await page.route(/\/api\/(query|packages)/, (route) => route.fulfill({ ...json(429, { error: 'Too Many Requests', retryAfter: 120 }), headers: { 'Retry-After': '120' } }));
      await page.goto(path);
      await expect(page.getByText(/You can search again in (\d+m \d\ds|\d+s)/)).toBeVisible({ timeout: 15000 });
      await expect(page.getByText(/Limit resets in/)).toHaveCount(0);
    });
  }
});
