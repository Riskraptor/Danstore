import { expect, test, type Page } from '@playwright/test';

/**
 * Pages rendered at build time are hydrated in the browser: React must take
 * over their HTML as it is, with no hydration errors, whatever the visitor's
 * theme, saved settings or screen. Checked on every page sitemap.xml lists
 * (the prerendered ones), in light and dark. The project list runs it on a
 * desktop and a phone.
 */

// React's own words for a failed hydration: dev warnings, and the minified
// production errors #418-#425 ("Hydration failed", "Text content does not
// match", "There was an error while hydrating").
const HYDRATION_PROBLEM = /hydrat|did not match|server rendered HTML|Minified React error #4(1[89]|2[0-5])/i;

const watch = (page: Page) => {
  const problems: string[] = [];
  page.on('console', (message) => {
    if (message.type() === 'error' && HYDRATION_PROBLEM.test(message.text())) problems.push(message.text());
  });
  page.on('pageerror', (error) => problems.push(error.message));
  return problems;
};

const prepare = async (page: Page, storage: { local?: Record<string, string>; session?: Record<string, string> } = {}) => {
  // The backend isn't reachable in CI; answer at once instead of via the proxy.
  await page.route('**/api/**', (route) => route.fulfill({ status: 503, contentType: 'application/json', body: '{}' }));
  await page.addInitScript((saved) => {
    for (const [key, value] of Object.entries(saved.local ?? {})) localStorage.setItem(key, value);
    for (const [key, value] of Object.entries(saved.session ?? {})) sessionStorage.setItem(key, value);
    // Tag the page's <h1> as the parser creates it, before any script runs:
    // if React kept the HTML, the same element is still there afterwards.
    new MutationObserver((_, observer) => {
      const h1 = document.querySelector('#root h1');
      if (!h1) return;
      (h1 as HTMLElement & { fromHtml?: boolean }).fromHtml = true;
      observer.disconnect();
    }).observe(document, { childList: true, subtree: true });
  }, storage);
};

/** Waits for React to have started (ThemeProvider sets the class) and settled. */
const started = async (page: Page) => {
  await page.waitForFunction(() => /\b(light|dark)\b/.test(document.documentElement.className));
  await page.waitForLoadState('networkidle');
};

const keptHtml = (page: Page) =>
  page.evaluate(() => (document.querySelector('#root h1') as (HTMLElement & { fromHtml?: boolean }) | null)?.fromHtml === true);

let pages: string[] = [];

test.beforeAll(async ({ request }) => {
  const sitemap = await (await request.get('/sitemap.xml')).text();
  pages = [...sitemap.matchAll(/<loc>https?:\/\/[^/]+(\/[^<]*)<\/loc>/g)].map((m) => m[1]);
  expect(pages).toContain('/');
  expect(pages).toContain('/windows');
});

for (const colorScheme of ['light', 'dark'] as const) {
  test(`every prerendered page hydrates without errors (${colorScheme})`, async ({ page }) => {
    test.slow();
    await page.emulateMedia({ colorScheme });
    await prepare(page);
    const failures: string[] = [];
    const problems = watch(page);
    for (const path of pages) {
      problems.length = 0;
      await page.goto(path);
      await started(page);
      const renderedFor = await page.locator('#root').getAttribute('data-prerendered');
      if (renderedFor !== path) failures.push(`${path}: the HTML was rendered for ${renderedFor}`);
      else if (!(await keptHtml(page))) failures.push(`${path}: React replaced the HTML instead of hydrating it`);
      for (const p of problems) failures.push(`${path}: ${p.slice(0, 300)}`);
    }
    expect(failures).toEqual([]);
  });
}

test('saved settings apply after hydration, without errors', async ({ page }) => {
  await page.emulateMedia({ colorScheme: 'light' });
  await prepare(page, {
    local: {
      'danstore-theme': 'dark',
      'danstore:region': JSON.stringify({ market: 'KE', lang: 'en' }),
      'danstore:recent-searches': JSON.stringify(['whatsapp']),
    },
    session: {
      danstore_session: JSON.stringify({ packages: { inputId: '9NKSQGP7F2NH', selectedType: 'ProductId', selectedEnv: 'Production', filterText: '', selectedTypeFilter: 'All' } }),
    },
  });

  const problems = watch(page);
  await page.goto('/');
  await started(page);
  expect(await keptHtml(page)).toBe(true);
  // The saved theme, and the recent search kept in this browser.
  await expect(page.locator('html')).toHaveClass(/\bdark\b/);
  await expect(page.getByRole('heading', { name: /recent/i })).toBeVisible();
  await expect(page.getByRole('button', { name: 'Remove whatsapp from recent searches' })).toBeVisible();

  // What was typed before a reload comes back.
  await page.goto('/packages');
  await started(page);
  expect(await keptHtml(page)).toBe(true);
  await expect(page.getByRole('textbox').first()).toHaveValue('9NKSQGP7F2NH');
  expect(problems).toEqual([]);
});

test('pages the HTML was not rendered for are drawn from scratch, without errors', async ({ page }) => {
  await prepare(page);
  const problems = watch(page);
  // packages.html serves /packages/<id>, and index.html serves /?q=...:
  // React must not try to hydrate another page's HTML.
  await page.goto('/packages/9NKSQGP7F2NH');
  await expect(page.getByRole('heading', { level: 1, name: /package lookup/i })).toBeVisible();
  await page.goto('/?q=whatsapp');
  await expect(page.getByRole('searchbox', { name: 'Search Windows apps' })).toHaveValue('whatsapp');
  await page.goto('/guides/this-does-not-exist');
  await expect(page.getByText(/404|not found/i).first()).toBeVisible();
  expect(problems).toEqual([]);
});
