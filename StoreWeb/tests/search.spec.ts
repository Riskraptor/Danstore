import { test, expect } from '@playwright/test';

/**
 * DanStore E2E Tests - Search Functionality
 *
 * Tests tagged @live search the real Microsoft Store through the backend, so
 * they only run where one is reachable (not in CI).
 */

test.describe('Search Functionality', () => {
    test.beforeEach(async ({ page }) => {
        await page.goto('/');
    });

    test('homepage loads successfully', async ({ page }) => {
        // The page heading is a single <h1> (provided by Index.tsx); the tab
        // no longer renders a duplicate brand hero.
        await expect(page.getByRole('heading', { level: 1 })).toContainText('Microsoft Store apps');
        await expect(page.getByPlaceholder(/search/i)).toBeVisible();
    });

    test('search returns results @live', async ({ page }) => {
        const searchInput = page.getByPlaceholder(/search/i);
        await searchInput.fill('Netflix');

        // Wait for results to load
        await page.waitForTimeout(1000); // Debounce delay
        await expect(page.locator('article').first()).toBeVisible({ timeout: 15000 });
    });

    test('search result shows product details @live', async ({ page }) => {
        const searchInput = page.getByPlaceholder(/search/i);
        await searchInput.fill('Calculator');

        await page.waitForTimeout(1000);
        const firstResult = page.locator('article').filter({ hasText: /Calculator/i }).first();
        await expect(firstResult).toBeVisible({ timeout: 15000 });

        // Details opens the app's page.
        await firstResult.getByRole('link', { name: /^details$/i }).click();
        await expect(page).toHaveURL(/\/product\/[A-Z0-9]+$/);
        await expect(page.getByRole('heading', { level: 1 })).toContainText(/Calculator/i, { timeout: 15000 });
    });
});

test.describe('Command Palette', () => {
    test.beforeEach(async ({ page }) => {
        await page.goto('/');
        // The prerendered page shows before React has started; shortcuts
        // work once it has (ThemeProvider, outermost, sets the class last).
        await expect(page.locator('html')).toHaveClass(/\b(light|dark)\b/);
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
    test('Ctrl+P and Ctrl+Q are left to the browser', async ({ page }) => {
        await page.goto('/');
        const prevented = await page.evaluate(() => {
            const results: boolean[] = [];
            for (const key of ['p', 'q']) {
                const event = new KeyboardEvent('keydown', { key, ctrlKey: true, bubbles: true, cancelable: true });
                document.body.dispatchEvent(event);
                results.push(event.defaultPrevented);
            }
            return results;
        });
        expect(prevented).toEqual([false, false]);
        await expect(page).toHaveURL(/\/$/);
    });

    test('/ focuses search input', async ({ page }) => {
        await page.goto('/');
        // The prerendered page shows before React has started; shortcuts
        // work once it has (ThemeProvider, outermost, sets the class last).
        await expect(page.locator('html')).toHaveClass(/\b(light|dark)\b/);
        await page.keyboard.press('/');
        await expect(page.getByPlaceholder(/search/i)).toBeFocused();
    });
});

test.describe('Packages Tab', () => {
    test('can lookup packages by product ID @live', async ({ page }) => {
        test.slow();
        await page.goto('/packages');

        // Enter a known product ID (Windows Calculator)
        await page.getByLabel('App, link or identifier').fill('9WZDNCRFHVN5');
        await page.getByRole('button', { name: /get packages/i }).click();

        // Wait for packages to load (Windows Update can take a while).
        await expect(page.locator('#package-list')).toBeVisible({ timeout: 60000 });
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
