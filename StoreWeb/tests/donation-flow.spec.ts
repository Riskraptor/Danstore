import { expect, test, type BrowserContext, type Page } from './fixtures';

/**
 * The support popup sends the visitor to GitHub Sponsors in a new tab. The
 * GitHub page is stubbed so the suite never depends on github.com.
 */
const SPONSORS_URL = 'https://github.com/sponsors/Riskraptor';

const stubSponsors = (context: BrowserContext) =>
  context.route('https://github.com/sponsors/**', (route) =>
    route.fulfill({ status: 200, contentType: 'text/html', body: '<title>GitHub Sponsors stub</title>' })
  );

const openPopup = async (page: Page) => {
  await page.getByRole('banner').getByRole('link', { name: /support danstore/i }).click();
  const dialog = page.getByRole('dialog', { name: /support danstore/i });
  await expect(dialog).toBeVisible();
  return dialog;
};

test.describe('Support popup', () => {
  test.beforeEach(async ({ context }) => {
    await stubSponsors(context);
  });

  test('header and footer open the popup without leaving the page', async ({ page }) => {
    await page.goto('/');

    const dialog = await openPopup(page);
    await expect(page).toHaveURL(/\/$/);
    await page.keyboard.press('Escape');
    await expect(dialog).toHaveCount(0);

    await page.getByRole('button', { name: /support this project/i }).click();
    await expect(page.getByRole('dialog')).toBeVisible();
    await expect(page).toHaveURL(/\/$/);
  });

  test('offers one clear button that goes to GitHub Sponsors in a new tab', async ({ page }) => {
    await page.goto('/');
    const dialog = await openPopup(page);

    const checkout = dialog.getByTestId('sponsors-checkout-link');
    await expect(checkout).toBeVisible();
    await expect(checkout).toHaveText(/continue to github sponsors/i);
    await expect(checkout).toHaveAttribute('href', SPONSORS_URL);
    await expect(checkout).toHaveAttribute('target', '_blank');
    await expect(checkout).toHaveAttribute('rel', /noopener/);

    // One flow only: no tabs, no embedded frame, and nothing about Ko-fi.
    await expect(dialog.getByRole('tab')).toHaveCount(0);
    await expect(dialog.locator('iframe')).toHaveCount(0);
    await expect(dialog.getByText(/ko-fi/i)).toHaveCount(0);
  });

  test('thanks the visitor once GitHub Sponsors opens, and Done closes the popup', async ({ page, context }) => {
    await page.goto('/');
    const dialog = await openPopup(page);

    await expect(dialog.getByTestId('donation-thanks')).toHaveCount(0);
    const [popup] = await Promise.all([
      context.waitForEvent('page'),
      dialog.getByTestId('sponsors-checkout-link').click(),
    ]);
    expect(popup.url()).toBe(SPONSORS_URL);
    await popup.close();

    const thanks = dialog.getByTestId('donation-thanks');
    await expect(thanks).toBeVisible();
    await expect(thanks).toContainText(/thank you/i);
    await expect(thanks.getByRole('link', { name: /open github sponsors again/i })).toHaveAttribute('href', SPONSORS_URL);

    await thanks.getByRole('button', { name: /done/i }).click();
    await expect(page.getByRole('dialog')).toHaveCount(0);
  });

  test('never asks the server about donations', async ({ page }) => {
    const asked: string[] = [];
    page.on('request', (request) => {
      if (/\/api\/donate/.test(new URL(request.url()).pathname)) asked.push(request.url());
    });
    await page.goto('/donate');
    await expect(page.getByTestId('sponsors-checkout-link')).toBeVisible();
    await page.goto('/');
    await openPopup(page);
    expect(asked).toEqual([]);
  });

  test('/donate and /donation are real, refreshable pages with the same panel', async ({ page }) => {
    await page.goto('/donate');
    const heading = page.getByRole('heading', { level: 1, name: /help keep danstore running/i });
    await expect(heading).toBeVisible();
    await expect(page.getByTestId('sponsors-checkout-link')).toBeVisible();

    await page.reload({ waitUntil: 'domcontentloaded' });
    await expect(heading).toBeVisible();
    await expect(page.getByRole('dialog')).toHaveCount(0);
    await expect(page.getByRole('contentinfo')).toBeVisible();

    // The old address leads to the same page.
    await page.goto('/donation');
    await expect(page).toHaveURL(/\/donate$/);
    await expect(page.getByRole('heading', { level: 1, name: /help keep danstore running/i })).toBeVisible();
  });

  test('nothing crypto-related or Ko-fi is left on the page', async ({ page }) => {
    await page.goto('/donate');
    await expect(page.getByTestId('sponsors-checkout-link')).toBeVisible();
    await expect(page.getByText(/private keys|wallet|cryptocurrency|etherscan|binance|ko-fi/i)).toHaveCount(0);
  });

  test('an unrecognised query string is harmless', async ({ page }) => {
    await page.goto('/donate?from=%3Cscript%3Ealert(1)%3C/script%3E');
    await expect(page.getByRole('heading', { level: 1, name: /help keep danstore running/i })).toBeVisible();
    await expect(page.getByText(/alert\(1\)/i)).toHaveCount(0);
  });

  test('fits a phone screen', async ({ page }) => {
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
    await expect(dialog.getByTestId('sponsors-checkout-link')).toBeInViewport();
  });
});
