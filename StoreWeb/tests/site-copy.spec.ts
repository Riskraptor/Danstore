import { expect, test, type Page } from './fixtures';

/**
 * Plain, accurate words on the Windows app page, the privacy page and the
 * home page's tool cards. API responses are stubbed.
 */

const stubApi = (page: Page) =>
  page.route('**/api/**', (route) =>
    route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify({ totalResults: 0, results: [], nextCursor: null }) }),
  );

/** The prerendered page shows before React has started; ThemeProvider sets the class once it has. */
const started = (page: Page) => expect(page.locator('html')).toHaveClass(/\b(light|dark)\b/);

test.describe('Site wording', () => {
  test.beforeEach(async ({ page }) => {
    await stubApi(page);
  });

  test('the Windows page says plainly what to expect', async ({ page }) => {
    await page.goto('/windows');
    await started(page);
    const main = page.locator('main');

    await expect(main).toContainText(
      'Windows may warn you the first time you run it, because DanStore doesn’t have a paid publisher certificate yet. ' +
        'Choose More info, then Run anyway. If you like, you can check the file is genuine by comparing its SHA-256 code ' +
        'with the one under Verify download.',
    );
    await expect(main.locator('strong', { hasText: 'More info' }).first()).toBeVisible();
    await expect(main.locator('strong', { hasText: 'Run anyway' }).first()).toBeVisible();

    // The FAQ answer says the same as the note, in the same words.
    const faq = main.locator('dt', { hasText: 'Why does Windows warn me the first time I run DanStore?' });
    await expect(faq).toHaveCount(1);
    await expect(faq.locator('xpath=following-sibling::dd[1]')).toHaveText(
      'Windows may show “Windows protected your PC”, because DanStore doesn’t have a paid publisher certificate yet. ' +
        'Choose More info, then Run anyway. If you like, you can check the file is genuine by comparing its SHA-256 code ' +
        'with the one under Verify download.',
    );
    await expect(main).not.toContainText('SmartScreen');

    await expect(main).toContainText('x64 (Intel or AMD) or ARM64. If you’re not sure, choose x64.');
    await expect(main).toContainText('There is nothing else to install first, and it updates itself. DanStore only installs updates that really come from us.');
    await expect(main).toContainText('Double-click an app file you’ve downloaded (.msix, .appx or .msixbundle), or drag it onto the window.');
  });

  test('the comparison says faster or smaller, not better', async ({ page }) => {
    await page.goto('/windows');
    await started(page);
    const compare = page.locator('#compare');
    await expect(compare).toBeAttached();
    expect(await compare.getByText('(better)').count()).toBe(0);
    expect(await compare.getByText('(faster)').count()).toBeGreaterThan(0);
    // The two size rows: DanStore's install is smaller; the Microsoft Store's update is.
    expect(await compare.getByText('(smaller)').count()).toBeGreaterThan(0);
    const updateSize = compare.locator('tr', { hasText: '209 MB' });
    await expect(updateSize).toContainText('36 MB (smaller)');
    await expect(updateSize).not.toContainText('209 MB (smaller)');
  });

  test('the privacy page says who can read a report and how long it stays', async ({ page }) => {
    await page.goto('/privacy');
    await started(page);
    const main = page.locator('main');
    await expect(main).toContainText(
      'Reports are stored privately and only the DanStore team can read them. They stay until you ask us to remove yours, which you can do on the contact page.',
    );
    await expect(main.getByRole('link', { name: 'contact page' }).first()).toHaveAttribute('href', '/contact');
  });

  test('the home page’s tool cards say what each tool does in plain words', async ({ page }) => {
    await page.goto('/');
    await started(page);
    await expect(page.getByText('Every file Microsoft publishes for an app, with a way to check each file and a download script.')).toBeVisible();
    await expect(page.getByText('Find an app’s other IDs from just one.')).toBeVisible();
  });
});
