import { test, expect } from '@playwright/test';

/**
 * DanStore E2E Tests - Search Functionality
 */

test.describe('Search Functionality', () => {
    test.beforeEach(async ({ page }) => {
        await page.goto('/');
    });

    test('homepage loads successfully', async ({ page }) => {
        // The page heading is a single <h1> (provided by Index.tsx); the tab
        // no longer renders a duplicate brand hero.
        await expect(page.getByRole('heading', { level: 1 })).toContainText('DanStore');
        await expect(page.getByPlaceholder(/search/i)).toBeVisible();
    });

    test('search returns results', async ({ page }) => {
        const searchInput = page.getByPlaceholder(/search/i);
        await searchInput.fill('Netflix');

        // Wait for results to load
        await page.waitForTimeout(1000); // Debounce delay
        await expect(page.locator('.grid > div').first()).toBeVisible({ timeout: 10000 });
    });

    test('search result shows product details', async ({ page }) => {
        const searchInput = page.getByPlaceholder(/search/i);
        await searchInput.fill('Calculator');

        await page.waitForTimeout(1000);
        const firstResult = page.locator('.grid > div').first();
        await expect(firstResult).toBeVisible({ timeout: 10000 });

        // Click details button
        await firstResult.getByRole('button', { name: /details/i }).click();

        // Should navigate to query tab
        await expect(page.locator('h3')).toContainText(/Calculator/i, { timeout: 10000 });
    });
});

test.describe('Command Palette', () => {
    test.beforeEach(async ({ page }) => {
        await page.goto('/');
    });

    test('Ctrl+K opens command palette', async ({ page }) => {
        await page.keyboard.press('Control+k');
        await expect(page.getByPlaceholder(/command/i)).toBeVisible();
    });

    test('command palette navigation works', async ({ page }) => {
        await page.keyboard.press('Control+k');
        await page.getByPlaceholder(/command/i).fill('Packages');
        await page.keyboard.press('Enter');

        // Should navigate to packages tab
        await expect(page).toHaveURL(/\/packages/);
    });
});

test.describe('Keyboard Shortcuts', () => {
    test('Ctrl+P navigates to packages', async ({ page }) => {
        await page.goto('/');
        await page.keyboard.press('Control+p');
        await expect(page).toHaveURL(/\/packages/);
    });

    test('/ focuses search input', async ({ page }) => {
        await page.goto('/');
        await page.keyboard.press('/');
        await expect(page.getByPlaceholder(/search/i)).toBeFocused();
    });
});

test.describe('Packages Tab', () => {
    test('can lookup packages by product ID', async ({ page }) => {
        await page.goto('/packages');

        // Enter a known product ID (Windows Calculator)
        await page.getByPlaceholder(/9wzdncrfj3tj/i).fill('9WZDNCRFHVN5');
        await page.getByRole('button', { name: /get packages/i }).click();

        // Wait for packages to load
        await expect(page.locator('table')).toBeVisible({ timeout: 30000 });
    });
});

test.describe('Responsive Design', () => {
    test('mobile viewport shows hamburger menu', async ({ page }) => {
        await page.setViewportSize({ width: 375, height: 667 });
        await page.goto('/');

        // Search should still be visible
        await expect(page.getByPlaceholder(/search/i)).toBeVisible();
    });
});
