import { expect, test, type Page } from './fixtures';

/**
 * The site in the DanStore app's own Microsoft Store style: flat surfaces
 * with hairline borders, no glows, cards that stay put on hover, Fluent type
 * with normal letter spacing, and a Store-like header with a search box and
 * a plain Support link. API responses are stubbed.
 */

const stubApi = (page: Page) =>
  page.route('**/api/**', (route) =>
    route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify({ totalResults: 0, results: [], nextCursor: null }) })
  );

/** The prerendered page shows before React has started; ThemeProvider sets the class once it has. */
const started = (page: Page) => expect(page.locator('html')).toHaveClass(/\b(light|dark)\b/);

test.describe('The Store look', () => {
  test.beforeEach(async ({ page }) => {
    await stubApi(page);
  });

  test('no decorative glows or lift', async ({ page }) => {
    for (const path of ['/', '/windows']) {
      await page.goto(path);
      await started(page);

      // No radial glow anywhere, pseudo-elements included.
      const glows = await page.evaluate(() =>
        [...document.querySelectorAll('*')].flatMap((el) =>
          [null, '::before', '::after']
            .filter((pseudo) => getComputedStyle(el, pseudo).backgroundImage.includes('radial-gradient'))
            .map((pseudo) => `${el.tagName.toLowerCase()}${pseudo ?? ''} ${el.getAttribute('class') ?? ''}`.slice(0, 160))
        )
      );
      expect(glows, path).toEqual([]);

      // Cards are flat and stay where they are when the pointer is over them.
      const cards = page.locator('.fluent-card:visible');
      const count = await cards.count();
      expect(count, path).toBeGreaterThan(0);
      for (let i = 0; i < count; i++) {
        const card = cards.nth(i);
        const look = () => card.evaluate((el) => ({ transform: getComputedStyle(el).transform, shadow: getComputedStyle(el).boxShadow }));
        const before = await look();
        expect(before.shadow, `${path} card ${i} at rest`).toBe('none');
        await card.hover({ position: { x: 8, y: 8 } });
        // Longer than any transition.
        await page.waitForTimeout(250);
        expect(await look(), `${path} card ${i} on hover`).toEqual(before);
      }
    }
  });

  test('type is Segoe UI Variable with normal letter spacing', async ({ page }) => {
    for (const path of ['/', '/windows']) {
      await page.goto(path);
      await started(page);
      const type = await page.evaluate(() => ({
        body: getComputedStyle(document.body).fontFamily,
        h1: getComputedStyle(document.querySelector('h1')!).fontFamily,
        tight: [...document.querySelectorAll('body *')]
          .filter((el) => parseFloat(getComputedStyle(el).letterSpacing) < 0)
          .map((el) => `${el.tagName.toLowerCase()} ${el.getAttribute('class') ?? ''}`.slice(0, 160)),
      }));
      expect(type.body, path).toMatch(/^"Segoe UI Variable Text", "Segoe UI"/);
      expect(type.h1, path).toMatch(/^"Segoe UI Variable Display", "Segoe UI"/);
      expect(type.tight, path).toEqual([]);
    }
  });

  test('header has a search box on wide screens', async ({ page }) => {
    await page.setViewportSize({ width: 1280, height: 800 });
    await page.goto('/windows');
    await started(page);

    const box = page.getByRole('banner').getByRole('searchbox', { name: 'Search apps' });
    await expect(box).toBeVisible();
    // Centred in the bar, the way the Store's is.
    const rect = await box.boundingBox();
    expect(Math.abs((rect?.x ?? 0) + (rect?.width ?? 0) / 2 - 640)).toBeLessThanOrEqual(24);

    // It searches on the home page.
    await box.fill('whatsapp');
    await box.press('Enter');
    await expect(page).toHaveURL(/\/\?q=whatsapp$/);
    await expect(page.getByRole('searchbox', { name: 'Search Windows apps' })).toHaveValue('whatsapp');

    // Narrower windows have no room for it.
    await page.goto('/windows');
    await started(page);
    await page.setViewportSize({ width: 1023, height: 800 });
    await expect(page.getByRole('banner').getByRole('searchbox')).toBeHidden();
  });

  test('nothing in the header overlaps at any width', async ({ page }) => {
    await page.goto('/windows');
    await started(page);
    const bar = page.getByRole('banner');
    // Left to right: the logo, the links, the search box (from 1024px), the region, the theme and Support.
    const items = [
      bar.getByRole('link', { name: 'DanStore home' }),
      bar.getByRole('link', { name: 'Packages' }),
      bar.getByRole('link', { name: 'Guides' }),
      bar.getByRole('link', { name: 'Windows app' }),
      bar.getByRole('searchbox', { name: 'Search apps' }),
      bar.getByRole('button', { name: /store region/i }),
      bar.getByRole('button', { name: 'Change theme' }),
      bar.getByRole('link', { name: /support/i }),
    ];
    for (const width of [768, 900, 1023, 1024, 1040, 1060, 1100, 1180, 1280, 1440]) {
      await page.setViewportSize({ width, height: 800 });
      const boxes = [];
      for (const item of items) {
        if (await item.isVisible()) boxes.push({ name: (await item.getAttribute('aria-label')) ?? (await item.innerText()), box: (await item.boundingBox())! });
      }
      expect(boxes.length, `${width}px`).toBeGreaterThanOrEqual(width >= 1024 ? 8 : 7);
      for (let i = 1; i < boxes.length; i++) {
        const [before, after] = [boxes[i - 1], boxes[i]];
        expect(before.box.x + before.box.width, `${width}px: ${before.name} runs into ${after.name}`).toBeLessThanOrEqual(after.box.x);
      }
      // Everything stays inside the window.
      const last = boxes[boxes.length - 1].box;
      expect(last.x + last.width, `${width}px`).toBeLessThanOrEqual(width);
    }
  });

  test('the comparison marks the result that is ahead in plain text, not a badge', async ({ page }) => {
    await page.goto('/windows');
    await started(page);
    const table = page.getByRole('table', { name: 'How long things took' }).or(page.getByRole('list', { name: 'How long things took' }));
    const marks = table.locator(':scope:visible').getByText(/\((faster|smaller)\)/);
    expect(await marks.count()).toBeGreaterThan(0);
    for (const mark of await marks.all()) {
      const style = await mark.evaluate((el) => {
        const s = getComputedStyle(el);
        return { background: s.backgroundColor, border: s.borderTopWidth, padding: s.paddingLeft };
      });
      expect(style).toEqual({ background: 'rgba(0, 0, 0, 0)', border: '0px', padding: '0px' });
    }
  });

  test('result cards show the keyboard focus ring', async ({ page }) => {
    await page.route('**/api/search**', (route) =>
      route.fulfill({
        status: 200,
        contentType: 'application/json',
        body: JSON.stringify({
          totalResults: 1,
          results: [{ productId: '9NKSQGP7F2NH', title: 'WhatsApp', publisher: 'WhatsApp Inc.', thumbnail: null, productKind: 'Application' }],
          nextCursor: null,
        }),
      })
    );
    await page.goto('/?q=whatsapp');
    const title = page.locator('article').getByRole('link', { name: 'WhatsApp', exact: true });
    await expect(title).toBeVisible({ timeout: 15000 });
    await title.focus();
    const focus = await title.evaluate((el) => {
      // Tailwind's outline-none leaves a transparent outline, which doesn't count.
      const seen = (colour: string) => colour !== 'transparent' && !/rgba\(.*,\s*0\)$/.test(colour);
      const ring = (style: CSSStyleDeclaration) =>
        (style.outlineStyle !== 'none' && parseFloat(style.outlineWidth) > 0 && seen(style.outlineColor)) || style.boxShadow !== 'none';
      return { visible: el.matches(':focus-visible'), drawn: ring(getComputedStyle(el)) || ring(getComputedStyle(el, '::after')) };
    });
    expect(focus).toEqual({ visible: true, drawn: true });
  });

  test('support is a plain link', async ({ page }) => {
    await page.goto('/');
    await started(page);
    const header = page.getByRole('banner');

    const support = header.getByRole('link', { name: /support/i });
    await expect(support).toBeVisible();
    await expect(support.locator('svg[class~="heart"], svg[class*="lucide-heart"]')).toHaveCount(0);
    await expect(header.getByRole('button', { name: /support/i })).toHaveCount(0);
    // Text, not a pill: no border and no fill of its own.
    const style = await support.evaluate((el) => ({ border: getComputedStyle(el).borderTopWidth, background: getComputedStyle(el).backgroundColor }));
    expect(style).toEqual({ border: '0px', background: 'rgba(0, 0, 0, 0)' });
  });
});
