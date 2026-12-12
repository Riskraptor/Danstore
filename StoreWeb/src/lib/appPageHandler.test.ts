import { afterEach, describe, expect, it, vi } from 'vitest';
import handler from '../../api/app/[id].js';

/**
 * The /product/:id function itself, with a fake backend: which chart it asks
 * for, and that a game's page doesn't wait on the apps chart it never shows.
 */

const TEMPLATE = `<!doctype html><html><head><title>DanStore</title>
<script type="module" crossorigin src="/assets/index-abc.js"></script>
</head><body><div id="root"></div></body></html>`;

const json = (body: unknown, status = 200, headers: Record<string, string> = {}) =>
  new Response(JSON.stringify(body), { status, headers: { 'content-type': 'application/json', ...headers } });

const chart = (media: 'apps' | 'games', title: string, productId: string) => ({
  chart: 'top-free',
  media,
  totalResults: 1,
  results: [{ productId, title, publisher: 'Someone', productKind: media === 'games' ? 'Game' : 'Application' }],
});

type Answers = Partial<Record<'query' | 'charts:apps' | 'charts:games', () => Promise<Response>>>;

/** A fake backend answering by path; returns what was asked for, in order. */
const backend = (answers: Answers) => {
  const asked: string[] = [];
  vi.stubGlobal(
    'fetch',
    vi.fn(async (url: string) => {
      const u = new URL(url);
      if (u.pathname === '/app-shell.html') return new Response(TEMPLATE);
      const key = (u.pathname === '/api/charts' ? `charts:${u.searchParams.get('media')}` : u.pathname.replace('/api/', '')) as keyof Answers;
      asked.push(key);
      const answer = answers[key];
      if (!answer) throw new Error(`unexpected request: ${url}`);
      return answer();
    }),
  );
  return asked;
};

const request = (id: string) => ({ query: { id }, headers: { host: 'danstore.kavangi.co.ke' } });

const fakeResponse = () => {
  const out = { code: 0, headers: {} as Record<string, string>, body: '' };
  const res = {
    setHeader: (name: string, value: string) => {
      out.headers[name] = value;
    },
    status: (code: number) => {
      out.code = code;
      return { send: (html: string) => void (out.body = html), end: () => undefined };
    },
  };
  return { res, out };
};

const never = () => new Promise<Response>(() => {});

afterEach(() => {
  vi.unstubAllGlobals();
});

describe('the app page function', () => {
  it('lists popular games on a game’s page, without waiting for the apps chart it won’t show', async () => {
    const asked = backend({
      query: async () => json({ found: true, productId: '9NBLGGH4R315', title: 'A Racing Game', productKind: 'Game' }),
      'charts:apps': never,
      'charts:games': async () => json(chart('games', 'Another Game', '9PNJXVCVWD4K')),
    });
    const { res, out } = fakeResponse();

    const finished = await Promise.race([
      handler(request('9NBLGGH4R315'), res).then(() => 'answered'),
      new Promise((resolve) => setTimeout(() => resolve('still waiting for the apps chart'), 1000)),
    ]);

    expect(finished).toBe('answered');
    expect(out.code).toBe(200);
    expect(out.body).toContain('Popular games on the Store');
    expect(out.body).toContain('Another Game');
    expect(out.body).not.toContain('Popular apps on the Store');
    expect(asked).toContain('charts:games');
  });

  it('asks for the apps chart alongside an app, and lists it on the app’s page', async () => {
    let answerLookup = () => {};
    const lookupAnswered = new Promise<void>((resolve) => (answerLookup = resolve));
    const asked = backend({
      query: async () => {
        await lookupAnswered;
        return json({ found: true, productId: '9NKSQGP7F2NH', title: 'WhatsApp', productKind: 'Application' });
      },
      'charts:apps': async () => json(chart('apps', 'Another App', '9WZDNCRFJ3TJ')),
    });
    const { res, out } = fakeResponse();

    const done = handler(request('9NKSQGP7F2NH'), res);
    // Both are on their way before the app's own answer is in.
    await vi.waitFor(() => expect(asked).toEqual(expect.arrayContaining(['query', 'charts:apps'])));
    answerLookup();
    await done;

    expect(out.code).toBe(200);
    expect(out.body).toContain('Popular apps on the Store');
    expect(out.body).toContain('Another App');
    expect(asked).not.toContain('charts:games');
  });

  it('still answers a game’s page when the games chart fails, just without the list', async () => {
    backend({
      query: async () => json({ found: true, productId: '9NBLGGH4R315', title: 'A Racing Game', productKind: 'Game' }),
      'charts:apps': never,
      'charts:games': async () => json({ error: 'down' }, 503),
    });
    const { res, out } = fakeResponse();

    const finished = await Promise.race([
      handler(request('9NBLGGH4R315'), res).then(() => 'answered'),
      new Promise((resolve) => setTimeout(() => resolve('still waiting'), 1000)),
    ]);

    expect(finished).toBe('answered');
    expect(out.code).toBe(200);
    expect(out.body).toContain('A Racing Game');
    expect(out.body).not.toContain('Another Game');
  });

  it('serves a membership such as Microsoft 365 Personal, not "App not found"', async () => {
    backend({
      query: async () => json({ found: true, productId: 'CFQ7TTC0K5BF', title: 'Microsoft 365 Personal', productKind: 'Pass' }),
      'charts:apps': async () => json(chart('apps', 'Another App', '9WZDNCRFJ3TJ')),
    });
    const { res, out } = fakeResponse();

    await handler(request('CFQ7TTC0K5BF'), res);

    expect(out.code).toBe(200);
    expect(out.body).toContain('Microsoft 365 Personal');
    expect(out.body).not.toContain('App not found');
  });

  it('keeps a whole page at the edge for hours', async () => {
    backend({
      query: async () => json({ found: true, productId: '9NBLGGH4R315', title: 'A Racing Game', productKind: 'Game', trailers: [] }),
      'charts:games': async () => json(chart('games', 'Another Game', '9PNJXVCVWD4K')),
    });
    const { res, out } = fakeResponse();

    await handler(request('9NBLGGH4R315'), res);

    expect(out.code).toBe(200);
    expect(out.headers['cache-control']).toBe('public, max-age=0, s-maxage=21600, stale-while-revalidate=86400');
  });

  it('keeps a page whose trailers weren’t in yet at the edge only briefly', async () => {
    // The backend answered before the storefront did, and says not to keep that answer.
    backend({
      query: async () =>
        json({ found: true, productId: '9NBLGGH4R315', title: 'A Racing Game', productKind: 'Game', trailers: [] }, 200, { 'cache-control': 'no-store' }),
      'charts:games': async () => json(chart('games', 'Another Game', '9PNJXVCVWD4K')),
    });
    const { res, out } = fakeResponse();

    await handler(request('9NBLGGH4R315'), res);

    expect(out.code).toBe(200);
    expect(out.body).toContain('A Racing Game');
    expect(out.headers['cache-control']).toBe('public, max-age=0, s-maxage=10');
  });
});
