import { expect, test } from '@playwright/test';

test.describe('Donation page', () => {
  test('header and footer both lead to the donation page', async ({ page }) => {
    await page.goto('/');

    await page.getByRole('button', { name: /support danstore/i }).first().click();
    await expect(page).toHaveURL(/\/donate\?from=header/);
    await expect(page.getByRole('heading', { level: 1, name: /help keep danstore running/i })).toBeVisible();
    await expect(page.getByText('Step 1 of 4', { exact: true })).toBeVisible();

    // Back returns to the tools, since this is real navigation rather than an overlay.
    await page.goBack();
    await expect(page).toHaveURL(/\/$/);

    await page.getByRole('button', { name: /support this project/i }).click();
    await expect(page).toHaveURL(/\/donate\?from=footer/);
    await expect(page.getByRole('heading', { level: 1, name: /help keep danstore running/i })).toBeVisible();
  });

  test('donation page is a real, refreshable page', async ({ page }) => {
    await page.goto('/donate');
    const heading = page.getByRole('heading', { level: 1, name: /help keep danstore running/i });
    await expect(heading).toBeVisible();

    // Survives a hard refresh (no modal state to lose).
    await page.reload({ waitUntil: 'domcontentloaded' });
    await expect(heading).toBeVisible();

    // It is a page, not a dialog.
    await expect(page.getByRole('dialog')).toHaveCount(0);
    await expect(page.getByRole('contentinfo')).toBeVisible();
  });

  test('/donation is a legacy alias for the same page', async ({ page }) => {
    await page.goto('/donation');
    await expect(page.getByRole('heading', { level: 1, name: /help keep danstore running/i })).toBeVisible();
  });

  test('shows donation safety guidance', async ({ page }) => {
    await page.goto('/donate');
    await expect(page.getByText(/never asks for your private keys/i)).toBeVisible();
    await expect(page.getByText(/cannot be reversed/i)).toBeVisible();
  });

  test('an unrecognised entry point falls back safely', async ({ page }) => {
    await page.goto('/donate?from=%3Cscript%3Ealert(1)%3C/script%3E');
    await expect(page.getByRole('heading', { level: 1, name: /help keep danstore running/i })).toBeVisible();
    // The raw value is never echoed into the page.
    await expect(page.getByText(/alert\(1\)/i)).toHaveCount(0);
  });

  test('top panel controls remain visible on mobile widths', async ({ page }) => {
    await page.setViewportSize({ width: 375, height: 812 });
    await page.goto('/');

    const donateButton = page.getByRole('button', { name: /support danstore/i }).first();
    await expect(donateButton).toBeVisible();

    const box = await donateButton.boundingBox();
    expect(box).toBeTruthy();
    expect((box?.x ?? 0) + (box?.width ?? 0)).toBeLessThanOrEqual(375);
  });
});
