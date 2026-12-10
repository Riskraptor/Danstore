import { defineConfig, devices } from '@playwright/test';

/**
 * DanStore E2E tests.
 *
 * Locally (`npm test`): every browser, against the dev server, which proxies
 * /api to the backend named by VITE_DEV_PROXY_TARGET.
 *
 * In CI (`CI=1`): Chromium on desktop and phone, against the production build
 * (`vite preview`, so run `npm run build` first). API responses are stubbed in
 * the specs; anything left unstubbed fails fast against an unreachable proxy
 * target instead of waiting on the real backend. Tests tagged @live need the
 * real backend and are skipped there.
 */
const ci = !!process.env.CI;
// PLAYWRIGHT_PORT picks another port when the usual one is taken.
const port = Number(process.env.PLAYWRIGHT_PORT) || (ci ? 4173 : 5173);

export default defineConfig({
    testDir: './tests',
    fullyParallel: true,
    forbidOnly: ci,
    retries: ci ? 1 : 0,
    workers: ci ? 2 : undefined,
    reporter: ci ? [['list'], ['html', { open: 'never' }]] : 'html',
    grepInvert: ci ? /@live/ : undefined,

    use: {
        baseURL: `http://localhost:${port}`,
        trace: 'on-first-retry',
        screenshot: 'only-on-failure',
        // The service worker would serve cached shells and API responses
        // between tests; every test should see the network as it is.
        serviceWorkers: 'block',
    },

    projects: ci
        ? [
            { name: 'chromium', use: { ...devices['Desktop Chrome'] } },
            { name: 'Mobile Chrome', use: { ...devices['Pixel 5'] } },
        ]
        : [
            { name: 'chromium', use: { ...devices['Desktop Chrome'] } },
            { name: 'firefox', use: { ...devices['Desktop Firefox'] } },
            { name: 'webkit', use: { ...devices['Desktop Safari'] } },
            { name: 'Mobile Chrome', use: { ...devices['Pixel 5'] } },
            { name: 'Mobile Safari', use: { ...devices['iPhone 12'] } },
        ],

    webServer: {
        command: ci ? `npx vite preview --host localhost --port ${port} --strictPort` : `npm run dev -- --port ${port} --strictPort`,
        url: `http://localhost:${port}`,
        reuseExistingServer: !ci,
        env: ci ? { VITE_DEV_PROXY_TARGET: 'http://127.0.0.1:9' } : {},
        // Every unstubbed request logs a proxy error by design in CI.
        stderr: ci ? 'ignore' : 'pipe',
    },
});
