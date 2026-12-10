import { afterEach, describe, expect, it, vi } from 'vitest';
import { buildReport, newReportId, sendReport, whatsappFallback } from './feedback';

const appForm = {
  kind: 'app-report' as const,
  reason: 'wont-install' as const,
  productId: '9NKSQGP7F2NH',
  appName: 'WhatsApp',
  message: 'It stops at 40 percent every time.',
  contact: '',
  website: '',
};

const reply = (status: number, body: unknown, headers: Record<string, string> = {}) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json', ...headers } });

afterEach(() => vi.unstubAllGlobals());

describe('buildReport', () => {
  it('for an app report carries id, name, reason', () => {
    const payload = buildReport(appForm);
    expect(payload).toMatchObject({
      kind: 'app-report',
      reason: 'wont-install',
      productId: '9NKSQGP7F2NH',
      appName: 'WhatsApp',
      message: 'It stops at 40 percent every time.',
      source: 'web',
      website: '',
    });
    expect(payload.reportId).toMatch(/^[0-9a-f-]{36}$/);
  });

  it('keeps the report id it is given, so a retry is the same report', () => {
    expect(buildReport({ ...appForm, reportId: 'abc' }).reportId).toBe('abc');
  });

  it('leaves out the app and the reason when the report is not about an app', () => {
    const payload = buildReport({ kind: 'idea', message: 'A dark mode for the list.', reason: 'other', productId: 'X', appName: 'Y' });
    expect(payload).not.toHaveProperty('reason');
    expect(payload).not.toHaveProperty('productId');
    expect(payload).not.toHaveProperty('appName');
  });

  it('keeps only the app name on an app suggestion, and trims the text', () => {
    const payload = buildReport({ kind: 'app-suggestion', appName: '  Notepad++ ', productId: 'X', message: '  Please add it.  ', contact: ' me@example.com ' });
    expect(payload.appName).toBe('Notepad++');
    expect(payload).not.toHaveProperty('productId');
    expect(payload.message).toBe('Please add it.');
    expect(payload.contact).toBe('me@example.com');
  });
});

describe('whatsappFallback', () => {
  it('never includes a log', () => {
    const payload = { ...buildReport(appForm), log: 'SECRET LOG LINE', errorText: 'SECRET ERROR' } as ReturnType<typeof buildReport>;
    const url = whatsappFallback(payload);
    expect(url.startsWith('https://wa.me/254715417220?text=')).toBe(true);
    const text = decodeURIComponent(url.split('?text=')[1]);
    expect(text).not.toContain('SECRET');
    expect(text).toContain('WhatsApp');
    expect(text).toContain('It stops at 40 percent every time.');
    expect(text).toContain('Report a problem');
  });
});

describe('sendReport', () => {
  it('says ok when the team has it', async () => {
    const fetchMock = vi.fn().mockResolvedValue(reply(200, { ok: true, grouped: false }));
    vi.stubGlobal('fetch', fetchMock);
    expect(await sendReport(buildReport(appForm))).toEqual({ ok: true });
    expect(fetchMock.mock.calls[0][0]).toBe('/api/feedback');
    expect(fetchMock.mock.calls[0][1].method).toBe('POST');
  });

  it('shows the server’s plain words on a refusal', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(reply(400, { error: 'invalid', message: 'Please say a little more.' })));
    expect(await sendReport(buildReport(appForm))).toEqual({ ok: false, reason: 'invalid', message: 'Please say a little more.' });
  });

  it.each([
    ['no answer at all', null],
    ['an answer without a code', { message: 'The JSON value could not be converted to System.String.' }],
    ['a code it doesn’t know', { error: 'Bad Request', message: 'One or more validation errors occurred.' }],
  ])('treats a 400 with %s as something in the form, in its own words, not as the service being down', async (_what, body) => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(body === null ? new Response('', { status: 400 }) : reply(400, body)));
    expect(await sendReport(buildReport(appForm))).toEqual({
      ok: false,
      reason: 'invalid',
      message: 'Something in the form isn’t right. Please check it and try again.',
    });
  });

  it('maps 429 to too-many with retryAfterSeconds', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(reply(429, { error: 'too-many', retryAfterSeconds: 90, message: 'Too many.' }, { 'Retry-After': '90' })));
    expect(await sendReport(buildReport(appForm))).toMatchObject({ ok: false, reason: 'too-many', retryAfterSeconds: 90 });
  });

  it('maps 503 answers to their reasons', async () => {
    for (const reason of ['not-set-up', 'github-refused', 'github-down'] as const) {
      vi.stubGlobal('fetch', vi.fn().mockResolvedValue(reply(503, { error: reason, message: 'Nope.' })));
      expect(await sendReport(buildReport(appForm))).toMatchObject({ ok: false, reason });
    }
  });

  it('maps a network error to offline, in its own words', async () => {
    vi.stubGlobal('fetch', vi.fn().mockRejectedValue(new TypeError('Failed to fetch')));
    const result = await sendReport(buildReport(appForm));
    expect(result).toEqual({ ok: false, reason: 'offline', message: 'You seem to be offline. Check your connection and try again.' });
  });

  it.each([
    [500, { error: 'Server Misconfigured', message: 'DANSTORE_API_SECRET is not set on the proxy.' }],
    [502, { error: 'Bad Gateway', message: 'The backend is unreachable (it may be waking up). Try again.' }],
    [403, { error: 'Forbidden', message: 'Invalid Origin/Referer' }],
  ])('keeps the proxy’s own %i words away from visitors', async (status, body) => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(reply(status, body)));
    const result = await sendReport(buildReport(appForm));
    expect(result).toMatchObject({ ok: false, reason: 'github-down' });
    if (result.ok) return;
    expect(result.message).toBe('We couldn’t send that. Please try again in a moment.');
    expect(result.message).not.toMatch(/DANSTORE|backend|Origin|proxy|secret/i);
  });

  it('uses the generic failure line when a known code comes without words', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(reply(503, { error: 'github-down' })));
    expect(await sendReport(buildReport(appForm))).toEqual({
      ok: false,
      reason: 'github-down',
      message: 'We couldn’t send that. Please try again in a moment.',
    });
  });

  it('treats an answer that is not JSON as the service being down', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(new Response('<html>Bad gateway</html>', { status: 502 })));
    expect(await sendReport(buildReport(appForm))).toMatchObject({ ok: false, reason: 'github-down' });
  });
});

describe('newReportId', () => {
  const uuid = /^[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/;

  it('uses crypto.randomUUID when the browser has it', () => {
    vi.stubGlobal('crypto', { randomUUID: () => 'from-the-browser' });
    expect(newReportId()).toBe('from-the-browser');
  });

  it('builds a version 4 id from random bytes on browsers without it', () => {
    vi.stubGlobal('crypto', { getRandomValues: (a: Uint8Array) => a.fill(255) });
    expect(newReportId()).toMatch(uuid);
    vi.stubGlobal('crypto', { getRandomValues: (a: Uint8Array) => a.fill(0) });
    expect(newReportId()).toBe('00000000-0000-4000-8000-000000000000');
  });

  it('gives a different id each time', () => {
    vi.stubGlobal('crypto', { getRandomValues: (a: Uint8Array) => a.map(() => Math.floor(Math.random() * 256)) });
    expect(newReportId()).not.toBe(newReportId());
  });
});
