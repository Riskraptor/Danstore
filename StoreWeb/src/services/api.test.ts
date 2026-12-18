import { afterEach, describe, expect, it, vi } from 'vitest';
import { clearRateLimit, isRateLimited } from '@/lib/rateLimit';
import { ApiError, RateLimitedError, apiUrl, getApiError, getChart, getProduct } from './api';

const answer = (status: number, body?: unknown) =>
  vi.fn(async (_url: string) => new Response(body === undefined ? '' : JSON.stringify(body), { status }));

afterEach(() => {
  vi.unstubAllGlobals();
  clearRateLimit();
});

describe('apiUrl', () => {
  it('goes through /api and leaves out empty values', () => {
    expect(apiUrl('/query', { id: '9N0DX20HK701', type: undefined, environment: null, size: 11 })).toBe(
      '/api/query?id=9N0DX20HK701&size=11'
    );
    expect(apiUrl('/charts')).toBe('/api/charts');
    expect(apiUrl('/search', { query: 'a&b c' })).toBe('/api/search?query=a%26b+c');
  });
});

describe('API requests', () => {
  it('returns the parsed body and sends the region', async () => {
    const fetch = answer(200, { chart: 'trending', results: [] });
    vi.stubGlobal('fetch', fetch);
    await expect(getChart('trending', 'games', 11, { market: 'KE', lang: 'en' })).resolves.toEqual({ chart: 'trending', results: [] });
    expect(fetch.mock.calls[0][0]).toBe('/api/charts?chart=trending&media=games&size=11&market=KE&lang=en');
  });

  it('gives the server’s status and message for an error answer', async () => {
    vi.stubGlobal('fetch', answer(404, { message: 'No product with that ID', error: 'not_found' }));
    const error = await getProduct('9NOTREAL0000').catch((e: unknown) => e);
    expect(error).toBeInstanceOf(ApiError);
    expect((error as ApiError).response).toEqual({ status: 404, data: { message: 'No product with that ID', error: 'not_found' } });
    expect(getApiError(error)).toEqual({ status: 404, message: 'No product with that ID', error: 'not_found', retryAfter: undefined });
  });

  it('never shows a server error’s own text', async () => {
    vi.stubGlobal('fetch', answer(502, { message: 'upstream 10.0.0.4 refused' }));
    const error = await getProduct('9N0DX20HK701').catch((e: unknown) => e);
    expect(getApiError(error).message).toBe('The server is temporarily unavailable. Please try again in a moment.');
  });

  it('says when no answer came', async () => {
    vi.stubGlobal('fetch', vi.fn(async (_url: string) => Promise.reject(new TypeError('Failed to fetch'))));
    const error = await getProduct('9N0DX20HK701').catch((e: unknown) => e);
    expect(getApiError(error)).toEqual({ status: undefined, message: 'Network Error', error: undefined, retryAfter: undefined });
  });

  it('after a 429, waits out the window without sending more requests', async () => {
    const fetch = answer(429, { retryAfter: 30 });
    vi.stubGlobal('fetch', fetch);
    const first = await getProduct('9N0DX20HK701').catch((e: unknown) => e);
    expect((first as ApiError).response?.status).toBe(429);
    expect(isRateLimited()).toBe(true);

    const second = await getProduct('9N0DX20HK701').catch((e: unknown) => e);
    expect(second).toBeInstanceOf(RateLimitedError);
    expect(fetch).toHaveBeenCalledTimes(1);
    expect(getApiError(second)).toMatchObject({ status: 429, retryAfter: 30 });
  });
});
