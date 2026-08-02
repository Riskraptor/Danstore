import { test, expect } from '@playwright/test';

test.describe('Routing refresh and URL state', () => {
    test('deep links load and survive hard refresh', async ({ page }) => {
        await page.goto('/packages');
        await expect(page.getByRole('heading', { name: /Download Store Packages/i })).toBeVisible();

        await page.reload({ waitUntil: 'domcontentloaded' });
        await expect(page.getByRole('heading', { name: /Download Store Packages/i })).toBeVisible();

        await page.goto('/query');
        await expect(page.getByRole('heading', { name: /Query Product Details/i })).toBeVisible();

        await page.goto('/donation');
        await expect(page.getByRole('heading', { name: /Fast, secure donation flow/i })).toBeVisible();

        await page.goto('/user/demo');
        await expect(page.getByRole('heading', { level: 2, name: /DanStore/i })).toBeVisible();
    });

    test('search state is URL-driven', async ({ page }) => {
        await page.goto('/');
        const searchInput = page.getByPlaceholder(/search for apps/i);
        await searchInput.fill('Netflix');
        await page.waitForTimeout(500);
        await expect(page).toHaveURL(/\/\?q=Netflix/);

        await page.reload({ waitUntil: 'domcontentloaded' });
        await expect(page.getByPlaceholder(/search for apps/i)).toHaveValue('Netflix');
    });
});
