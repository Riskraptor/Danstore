import { describe, expect, it } from 'vitest';
import { EDGE_CACHE_RULES, edgeCacheControl } from '../../api/_edgeCache.js';

/** What Vercel's edge is told it may keep of each backend answer. */

const ok = (path: string, backendCacheControl = '', method = 'GET') =>
  edgeCacheControl({ method, path, status: 200, backendCacheControl });

describe('edgeCacheControl', () => {
  it('keeps the same fixed rules for donations, charts and searches', () => {
    expect(ok('/api/donate', 'public, max-age=60, s-maxage=300, stale-while-revalidate=86400'))
      .toBe('public, s-maxage=300, stale-while-revalidate=86400');
    expect(ok('/api/donate/supporters', 'public, max-age=5, s-maxage=5, stale-while-revalidate=30'))
      .toBe('public, s-maxage=5, stale-while-revalidate=30');
    expect(ok('/api/charts')).toBe('public, s-maxage=3600, stale-while-revalidate=86400');
    expect(ok('/api/search')).toBe('public, s-maxage=600, stale-while-revalidate=3600');
    expect(EDGE_CACHE_RULES).toHaveLength(4);
  });

  it("passes on the backend's own time for app details, add-ons, conversions and downloads", () => {
    for (const path of ['/api/query', '/api/addons', '/api/convert', '/api/packages']) {
      // Nothing to put in its place: the backend's "public, s-maxage=N" goes through as it is.
      expect(ok(path, 'public, s-maxage=1200')).toBeUndefined();
    }
  });

  it("never lets the edge keep an answer the backend won't share", () => {
    // App details sent before the trailers came in.
    expect(ok('/api/query', 'no-store')).toBeUndefined();
    // Even where a fixed rule would apply.
    expect(ok('/api/search', 'no-store')).toBeUndefined();
    expect(ok('/api/charts', 'private, max-age=60')).toBeUndefined();
  });

  it('never keeps reports', () => {
    expect(ok('/api/feedback', 'public, s-maxage=600', 'POST')).toBe('no-store');
    expect(ok('/api/feedback/status', 'public, s-maxage=600')).toBe('no-store');
  });

  it('never keeps server errors', () => {
    for (const status of [500, 502, 503, 504]) {
      expect(edgeCacheControl({ method: 'GET', path: '/api/charts', status, backendCacheControl: '' })).toBe('no-store');
      expect(edgeCacheControl({ method: 'POST', path: '/api/packages/batch', status, backendCacheControl: '' })).toBe('no-store');
    }
  });

  it('adds nothing to other answers or other methods', () => {
    expect(edgeCacheControl({ method: 'GET', path: '/api/charts', status: 404, backendCacheControl: '' })).toBeUndefined();
    expect(edgeCacheControl({ method: 'GET', path: '/api/search', status: 429, backendCacheControl: '' })).toBeUndefined();
    expect(ok('/api/charts', '', 'POST')).toBeUndefined();
    expect(ok('/api/charts', '', 'HEAD')).toBe('public, s-maxage=3600, stale-while-revalidate=86400');
  });
});
