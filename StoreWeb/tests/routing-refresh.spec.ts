import { test, expect } from '@playwright/test';

test.describe('Routing refresh and URL state', () => {
    // Each tool route renders one content-specific <h1> (see TOOL_META in
    // src/pages/Index.tsx); the tabs no longer repeat it as a hero heading.
    test('deep links load and survive hard refresh', async ({ page }) => {
        // Five full navigations plus a hard reload in one test.
        test.slow();
        await page.goto('/packages');
        await expect(page.getByRole('heading', { level: 1, name: /Windows Package Lookup/i })).toBeVisible();

        await page.reload({ waitUntil: 'domcontentloaded' });
        await expect(page.getByRole('heading', { level: 1, name: /Windows Package Lookup/i })).toBeVisible();

        await page.goto('/query');
        await expect(page.getByRole('heading', { level: 1, name: /Windows App Product Query/i })).toBeVisible();

        await page.goto('/donation');
        await expect(page.getByRole('heading', { level: 1, name: /help keep danstore running/i })).toBeVisible();

        // Unknown sub-routes fall back to the search tool.
        await page.goto('/user/demo');
        await expect(page.getByRole('heading', { level: 1, name: /DanStore/i })).toBeVisible();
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
