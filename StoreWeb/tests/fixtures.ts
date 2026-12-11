import { test as base } from '@playwright/test';

/**
 * The Playwright test every spec uses, except app-popup.spec.ts: each page
 * starts with the DanStore app popup already put away, so it never sits over
 * what a spec clicks or counts as a second dialog. app-popup.spec.ts covers
 * the popup itself.
 */
export const test = base.extend({
  // Playwright calls the second argument `use`; named otherwise here so the
  // React hooks lint rule doesn't take it for a hook.
  context: async ({ context }, provide) => {
    await context.addInitScript(() => {
      try {
        localStorage.setItem('danstore-app-popup', JSON.stringify({ shownVisits: 0, dismissedUntil: Date.now() + 365 * 24 * 60 * 60 * 1000 }));
      } catch {
        // Frames without storage of their own (about:blank, sandboxed ones).
      }
    });
    await provide(context);
  },
});

export { expect } from '@playwright/test';
export type { BrowserContext, Page } from '@playwright/test';
