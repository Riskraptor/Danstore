import { expect, test } from '@playwright/test';

test.describe('Donation flow and top-panel responsiveness', () => {
  test('header and footer launch the same donation flow', async ({ page }) => {
    await page.goto('/');

    await page.getByRole('button', { name: /support danstore/i }).first().click();
    await expect(page.getByRole('heading', { name: /fast, secure donation flow/i })).toBeVisible();
    // Exact match: a visually hidden live region also announces the step.
    await expect(page.getByText('Step 1 of 4', { exact: true })).toBeVisible();

    await page.mouse.click(8, 8);
    await expect(page.getByRole('heading', { name: /fast, secure donation flow/i })).not.toBeVisible();

    await page.getByRole('button', { name: /support this project/i }).click();
    await expect(page.getByRole('heading', { name: /fast, secure donation flow/i })).toBeVisible();
    // Exact match: a visually hidden live region also announces the step.
    await expect(page.getByText('Step 1 of 4', { exact: true })).toBeVisible();
  });

  test('donation route opens donation modal on refresh-safe deep link', async ({ page }) => {
    await page.goto('/donation');
    await expect(page.getByRole('heading', { name: /fast, secure donation flow/i })).toBeVisible();
  });

  test('modal closes via the close button and Escape key', async ({ page }) => {
    await page.goto('/');

    await page.getByRole('button', { name: /support danstore/i }).first().click();
    const dialog = page.getByRole('dialog');
    await expect(dialog).toBeVisible();
    await page.getByRole('button', { name: /close donation dialog/i }).click();
    await expect(dialog).not.toBeVisible();

    await page.getByRole('button', { name: /support danstore/i }).first().click();
    await expect(dialog).toBeVisible();
    await page.keyboard.press('Escape');
    await expect(dialog).not.toBeVisible();
  });

  test('closing a deep-linked donation modal leaves the donate URL', async ({ page }) => {
    await page.goto('/donate');
    await expect(page.getByRole('dialog')).toBeVisible();
    await page.getByRole('button', { name: /close donation dialog/i }).click();
    await expect(page.getByRole('dialog')).not.toBeVisible();
    await expect(page).toHaveURL(/\/$/);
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
