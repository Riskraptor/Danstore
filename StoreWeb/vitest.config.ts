import { defineConfig } from 'vitest/config';
import path from 'path';

// Unit tests for pure logic in src/lib. Kept apart from vite.config.ts so the
// PWA plugin stays out of test runs, and limited to src/ so the Playwright
// specs in tests/ are never picked up.
export default defineConfig({
  resolve: {
    alias: { '@': path.resolve(__dirname, './src') },
  },
  test: {
    include: ['src/**/*.test.ts'],
    environment: 'node',
  },
});
