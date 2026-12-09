import { expect, test } from '@playwright/test';

// Smoke-tests the new static content routes render real, crawlable content.
const pages: { path: string; h1: RegExp }[] = [
  { path: '/about', h1: /about danstore/i },
  { path: '/contact', h1: /contact/i },
  { path: '/privacy', h1: /privacy policy/i },
  { path: '/terms', h1: /terms of use/i },
  { path: '/disclaimer', h1: /disclaimer/i },
  { path: '/copyright', h1: /copyright.*dmca/i },
  { path: '/dmca', h1: /copyright.*dmca/i },
  { path: '/affiliate-disclosure', h1: /advertising.*affiliate disclosure/i },
  { path: '/guides', h1: /^guides$/i },
  { path: '/windows', h1: /^danstore for windows$/i },
  { path: '/guides/what-is-msix', h1: /what is an msix file/i },
  { path: '/guides/appx-vs-msix', h1: /appx vs msix/i },
  { path: '/guides/find-microsoft-store-product-id', h1: /find a microsoft store product id/i },
  { path: '/guides/x64-vs-arm64', h1: /x64 vs arm64/i },
];

test.describe('Static content routes', () => {
  for (const p of pages) {
    test(`renders ${p.path} with an H1 and footer legal links`, async ({ page }) => {
      await page.goto(p.path);
      await expect(page.getByRole('heading', { level: 1 })).toHaveText(p.h1);
      const footer = page.getByRole('contentinfo');
      // Footer independence disclaimer present on every page.
      await expect(
        footer.getByText(/not affiliated with, sponsored by, or endorsed by microsoft/i)
      ).toBeVisible();
      // Footer links to key legal pages.
      await expect(footer.getByRole('link', { name: /privacy policy/i })).toBeVisible();
    });
  }

  test('unknown guide slug falls back to 404', async ({ page }) => {
    await page.goto('/guides/this-does-not-exist');
    await expect(page.getByText(/404|not found/i).first()).toBeVisible();
  });
});

test.describe('Home page HTML and the app shell', () => {
  test('the home page is rendered to HTML at build time', async ({ request }) => {
    const html = await (await request.get('/')).text();
    expect(html).toMatch(/<div id="root"[^>]*><[a-z]/);
    expect(html).toContain('Download Microsoft Store apps as package files</h1>');
    expect(html).toContain('rel="canonical" href="https://danstore.kavangi.co.ke/"');
  });

  test('the empty app shell stays for the service worker and the app pages', async ({ request }) => {
    const shell = await (await request.get('/app-shell.html')).text();
    expect(shell).toContain('<div id="root"></div>');
    expect(shell).toMatch(/src="\/assets\/main-[^"]+\.js"/);
    // The service worker answers page visits with it, so it must be precached.
    const sw = await (await request.get('/sw.js')).text();
    expect(sw).toContain('app-shell.html');
  });

  test('pages carry their stylesheet inline and their scripts as files', async ({ request }) => {
    for (const path of ['/', '/windows', '/guides/what-is-msix', '/app-shell.html']) {
      const html = await (await request.get(path)).text();
      expect(html, path).toMatch(/<style>[^<]*\.fluent-card/);
      expect(html, path).not.toContain('rel="stylesheet"');
      // The CSP allows no inline scripts: every <script> has a src (JSON-LD data aside).
      const inline = [...html.matchAll(/<script(?![^>]*\bsrc=)(?![^>]*type="application\/ld\+json")[^>]*>/g)];
      expect(inline, path).toEqual([]);
    }
  });
});
