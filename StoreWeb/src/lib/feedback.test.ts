import { afterEach, describe, expect, it, vi } from 'vitest';
import { buildReport, sendReport, whatsappFallback } from './feedback';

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

  it('maps a network error to offline', async () => {
    vi.stubGlobal('fetch', vi.fn().mockRejectedValue(new TypeError('Failed to fetch')));
    const result = await sendReport(buildReport(appForm));
    expect(result).toMatchObject({ ok: false, reason: 'offline' });
  });

  it('treats an answer that is not JSON as the service being down', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(new Response('<html>Bad gateway</html>', { status: 502 })));
    expect(await sendReport(buildReport(appForm))).toMatchObject({ ok: false, reason: 'github-down' });
  });
});
