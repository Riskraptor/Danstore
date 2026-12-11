import { expect, test, type Page, type Route } from './fixtures';

// DanStore's trailer page, /watch/{productId}/{n}: the address the Windows
// app's trailer button opens. The API and the trailer server are stubbed;
// the trailer server's playlists mirror the Store's (fMP4 rungs from 180p to
// 1080p, audio in separate tracks, captions off by default).

const CDN = 'https://cdn.trailers.xboxservices.com';
const BASE = `${CDN}/trailers/53D0C6AE/is/content/microsoftassets/`;
const LONG_TITLE = 'Master Chief stands on a ridge above a burning Banished outpost at dusk, rifle raised';

const halo = {
  found: true,
  productId: '9PP5G1F0C2B6',
  title: 'Halo Infinite',
  productKind: 'Game',
  publisher: 'Xbox Game Studios',
  images: [],
  trailers: [
    { title: 'Halo Infinite - Campaign', image: 'https://store-images.s-microsoft.com/image/apps.campaign', width: 1920, height: 1080, hls: `${BASE}e6307196-AVS.m3u8` },
    { title: LONG_TITLE, image: 'https://store-images.s-microsoft.com/image/apps.operation', width: 1920, height: 1080, hls: `${BASE}d8418c63-AVS.m3u8` },
  ],
};

// Listed in the Store's own odd order: the first rung is not the one to start on.
const MASTER = `#EXTM3U
#EXT-X-VERSION:7
#EXT-X-INDEPENDENT-SEGMENTS
#EXT-X-MEDIA:TYPE=AUDIO,GROUP-ID="audio",LANGUAGE="en",NAME="[Original]",DEFAULT=YES,AUTOSELECT=YES,CHANNELS="2",URI="audio-en.mp4.m3u8"
#EXT-X-MEDIA:TYPE=AUDIO,GROUP-ID="audio",LANGUAGE="fr",NAME="Français",DEFAULT=NO,AUTOSELECT=YES,CHANNELS="2",URI="audio-fr.mp4.m3u8"
#EXT-X-MEDIA:TYPE=SUBTITLES,GROUP-ID="subs",LANGUAGE="en",NAME="English",DEFAULT=NO,AUTOSELECT=NO,URI="subs-en.m3u8"
#EXT-X-STREAM-INF:BANDWIDTH=1200000,RESOLUTION=640x360,CODECS="avc1.64001e,mp4a.40.2",AUDIO="audio",SUBTITLES="subs"
v360.mp4.m3u8
#EXT-X-STREAM-INF:BANDWIDTH=300000,RESOLUTION=320x180,CODECS="avc1.64000d,mp4a.40.2",AUDIO="audio",SUBTITLES="subs"
v180.mp4.m3u8
#EXT-X-STREAM-INF:BANDWIDTH=4000000,RESOLUTION=1280x720,CODECS="avc1.64001f,mp4a.40.2",AUDIO="audio",SUBTITLES="subs"
v720.mp4.m3u8
#EXT-X-STREAM-INF:BANDWIDTH=8000000,RESOLUTION=1920x1080,CODECS="avc1.640028,mp4a.40.2",AUDIO="audio",SUBTITLES="subs"
v1080.mp4.m3u8
`;

const media = (name: string) => `#EXTM3U
#EXT-X-VERSION:7
#EXT-X-TARGETDURATION:35
#EXT-X-PLAYLIST-TYPE:VOD
#EXT-X-MAP:URI="${name}-init.mp4"
#EXTINF:34.0,
${name}-1.m4s
#EXT-X-ENDLIST
`;

const stubApi = (page: Page, product: object | null) =>
  page.route('**/api/**', (route) => {
    const url = new URL(route.request().url());
    if (url.pathname === '/api/query') {
      return product
        ? route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify(product) })
        : route.fulfill({ status: 404, contentType: 'application/json', body: '{"error":"Product not found"}' });
    }
    return route.fulfill({ status: 404, contentType: 'application/json', body: '{"error":"not stubbed"}' });
  });

const CORS = { 'Access-Control-Allow-Origin': '*' };
const notFound = (route: Route) => route.fulfill({ status: 404, headers: CORS, body: '' });

/**
 * Stubs the trailer server. Playlists answer (or, with `gone`, the trailer's
 * own playlist is a 404, as for a trailer taken down); what a piece of video
 * gets is up to `onMedia`, a 404 by default. Returns the files asked for, in
 * order.
 */
const stubTrailers = async (page: Page, { gone = false, onMedia = notFound }: { gone?: boolean; onMedia?: (route: Route) => Promise<void> | void } = {}) => {
  const asked: string[] = [];
  await page.route(`${CDN}/**`, (route) => {
    const file = new URL(route.request().url()).pathname.split('/').pop()!;
    asked.push(file);
    const playlist = (body: string) => route.fulfill({ status: 200, contentType: 'application/x-mpegURL', headers: CORS, body });
    if (file.endsWith('-AVS.m3u8')) return gone ? notFound(route) : playlist(MASTER);
    if (file.endsWith('.m3u8')) return playlist(media(file.replace(/\.m3u8$/, '')));
    return onMedia(route);
  });
  await page.route('**/store-images.s-microsoft.com/**', (route) => route.fulfill({ status: 404, body: '' }));
  return asked;
};

test.describe('The trailer page', () => {
  test('starts the trailer at 720p, with the playlist’s own sound and captions off', async ({ page }) => {
    await stubApi(page, halo);
    const asked = await stubTrailers(page);
    // The Windows app opens the page with the product ID in any case.
    await page.goto('/watch/9pp5g1f0c2b6/1');

    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Halo Infinite');
    await expect(page.getByText('Trailer 1 of 2')).toBeVisible();
    await expect(page.getByText('Halo Infinite - Campaign')).toBeVisible();
    await expect(page.getByRole('link', { name: 'Back to Halo Infinite' })).toHaveAttribute('href', '/product/9PP5G1F0C2B6');
    await expect(page.getByRole('button', { name: 'Full screen' })).toBeVisible();
    await expect(page.locator('video')).toHaveAttribute('aria-label', 'Halo Infinite: Trailer 1 of 2');
    await expect(page.locator('meta[name="robots"]')).toHaveAttribute('content', /noindex/);

    // The 720p rung first, though the playlist lists 360p first.
    await expect.poll(() => asked.find((f) => /^v\d+\.mp4\.m3u8$/.test(f))).toBe('v720.mp4.m3u8');
    // Sound in the playlist's default language; no other language and no captions fetched.
    await expect.poll(() => asked).toContain('audio-en.mp4.m3u8');
    expect(asked).not.toContain('audio-fr.mp4.m3u8');
    expect(asked).not.toContain('subs-en.m3u8');
    expect(await page.locator('video').evaluate((v: HTMLVideoElement) => v.muted)).toBe(false);

    // Full screen: the video and its controls, nothing else.
    await page.getByRole('button', { name: 'Full screen' }).click();
    await expect.poll(() => page.evaluate(() => document.fullscreenElement?.contains(document.querySelector('video')) ?? false)).toBe(true);
    expect(await page.evaluate(() => document.fullscreenElement?.querySelector('h1') ?? null)).toBeNull();
  });

  test('a trailer that won’t play says so, can try again, and offers the video file', async ({ page }) => {
    await stubApi(page, halo);
    const asked = await stubTrailers(page, { gone: true });
    await page.goto('/watch/9PP5G1F0C2B6/1');

    const status = page.getByRole('status');
    await expect(status).toContainText('This trailer won’t play right now.');
    await expect(status.getByRole('link', { name: 'Open the video file' })).toHaveAttribute('href', `${BASE}e6307196-AVS.m3u8`);
    const masters = asked.filter((f) => f.endsWith('-AVS.m3u8')).length;

    await status.getByRole('button', { name: 'Try again' }).click();
    await expect.poll(() => asked.filter((f) => f.endsWith('-AVS.m3u8')).length).toBeGreaterThan(masters);
    await expect(page.getByRole('status')).toContainText('This trailer won’t play right now.');
  });

  test('asks for a click when the browser won’t start it with sound, and never mutes it', async ({ page }) => {
    // The browser's autoplay rule: no playing with sound before the visitor clicks.
    await page.addInitScript(() => {
      let clicked = false;
      document.addEventListener('pointerdown', () => (clicked = true), true);
      HTMLMediaElement.prototype.play = function (this: HTMLMediaElement) {
        if (!clicked && !this.muted) return Promise.reject(new DOMException('Autoplay is not allowed', 'NotAllowedError'));
        this.dispatchEvent(new Event('playing'));
        return Promise.resolve();
      };
    });
    await stubApi(page, halo);
    // Pieces of video never arrive, so the page stays waiting rather than failing.
    let release = () => {};
    const held = new Promise<void>((resolve) => (release = resolve));
    await stubTrailers(page, {
      onMedia: async (route) => {
        await held;
        await notFound(route).catch(() => {});
      },
    });
    await page.goto('/watch/9PP5G1F0C2B6/1');

    const play = page.getByRole('button', { name: 'Play trailer' });
    await expect(play).toBeVisible();
    expect(await page.locator('video').evaluate((v: HTMLVideoElement) => v.muted)).toBe(false);
    await play.click();
    await expect(play).toHaveCount(0);
    expect(await page.locator('video').evaluate((v: HTMLVideoElement) => v.muted)).toBe(false);
    release();
  });

  test('offline, it says so, and starts once the connection is back', async ({ page }) => {
    await page.addInitScript(() => {
      Object.defineProperty(Navigator.prototype, 'onLine', { configurable: true, get: () => (window as unknown as { danstoreOnline?: boolean }).danstoreOnline ?? false });
    });
    await stubApi(page, halo);
    const asked = await stubTrailers(page);
    await page.goto('/watch/9PP5G1F0C2B6/1');

    await expect(page.getByRole('status')).toHaveText('You’re offline. Connect to the internet to watch this trailer.');
    expect(asked).toEqual([]);

    await page.evaluate(() => {
      (window as unknown as { danstoreOnline?: boolean }).danstoreOnline = true;
      window.dispatchEvent(new Event('online'));
    });
    await expect.poll(() => asked).toContain('e6307196-AVS.m3u8');
  });

  test('shows the Store’s trailer title only when it is short', async ({ page }) => {
    await stubApi(page, halo);
    await stubTrailers(page);
    await page.goto('/watch/9PP5G1F0C2B6/2');

    await expect(page.getByText('Trailer 2 of 2')).toBeVisible();
    await expect(page.getByText(LONG_TITLE)).toHaveCount(0);
  });

  test('a trailer number the app doesn’t have links back to the app', async ({ page }) => {
    await stubApi(page, halo);
    await stubTrailers(page);
    for (const n of ['3', '0', 'first']) {
      await page.goto(`/watch/9PP5G1F0C2B6/${n}`);
      // Trailer 3 is looked for once more (about 3 s) before the page says it isn't there.
      await expect(page.getByRole('heading', { level: 1 })).toHaveText('We couldn’t find this trailer.', { timeout: 10_000 });
      await expect(page.getByRole('link', { name: 'Back to Halo Infinite' })).toHaveAttribute('href', '/product/9PP5G1F0C2B6');
    }
  });

  /**
   * Answers /api/query with each of `answers` in turn (the last one again after that); returns
   * how many times it was asked. Also notes, in the page, whether "couldn’t find" ever showed.
   */
  const stubAnswersInTurn = async (page: Page, answers: object[]) => {
    let asked = 0;
    await page.addInitScript(() => {
      new MutationObserver(() => {
        if (document.querySelector('h1')?.textContent?.includes('We couldn’t find this trailer.')) {
          (window as unknown as { danstoreSaidMissing?: boolean }).danstoreSaidMissing = true;
        }
      }).observe(document, { childList: true, subtree: true, characterData: true });
    });
    await page.route('**/api/**', (route) => {
      if (new URL(route.request().url()).pathname !== '/api/query') {
        return route.fulfill({ status: 404, contentType: 'application/json', body: '{"error":"not stubbed"}' });
      }
      const answer = answers[Math.min(asked, answers.length - 1)];
      asked += 1;
      return route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify(answer) });
    });
    return {
      asked: () => asked,
      saidMissing: () => page.evaluate(() => (window as unknown as { danstoreSaidMissing?: boolean }).danstoreSaidMissing ?? false),
    };
  };

  test('a trailer not in the first answer is looked for once more, with no “couldn’t find” in between', async ({ page }) => {
    // The backend answered before the Store's trailers were in; a moment later it has them.
    const api = await stubAnswersInTurn(page, [{ ...halo, trailers: [] }, halo]);
    const files = await stubTrailers(page);
    await page.goto('/watch/9PP5G1F0C2B6/1');

    // While it looks again, it still says it's loading.
    await expect(page.getByRole('status')).toHaveText('Loading trailer');
    await expect(page.locator('video')).toHaveAttribute('aria-label', 'Halo Infinite: Trailer 1 of 2', { timeout: 10_000 });
    await expect(page.getByText('Trailer 1 of 2')).toBeVisible();
    await expect.poll(() => files).toContain('e6307196-AVS.m3u8');
    expect(api.asked()).toBe(2);
    expect(await api.saidMissing()).toBe(false);
  });

  test('a trailer in neither answer gets the plain “couldn’t find”, after looking only once more', async ({ page }) => {
    const api = await stubAnswersInTurn(page, [{ ...halo, trailers: [] }]);
    await stubTrailers(page);
    await page.goto('/watch/9PP5G1F0C2B6/1');

    await expect(page.getByRole('status')).toHaveText('Loading trailer');
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('We couldn’t find this trailer.', { timeout: 10_000 });
    await expect(page.getByRole('link', { name: 'Back to Halo Infinite' })).toHaveAttribute('href', '/product/9PP5G1F0C2B6');
    expect(api.asked()).toBe(2);
    // And no more than that.
    await page.waitForTimeout(3_500);
    expect(api.asked()).toBe(2);
  });

  test('an app that isn’t on the Store links to the home page', async ({ page }) => {
    await stubApi(page, null);
    await page.goto('/watch/9NXXXXXXXXXX/1');
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('We couldn’t find this trailer.');
    await expect(page.getByRole('link', { name: 'Go to the home page' })).toHaveAttribute('href', '/');

    // Not even a product ID: nothing to ask the API about.
    await page.goto('/watch/not-an-app/1');
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('We couldn’t find this trailer.');
  });

  test('the player’s code loads only to play a trailer', async ({ page }) => {
    const scripts: string[] = [];
    page.on('request', (request) => {
      if (request.resourceType() === 'script') scripts.push(new URL(request.url()).pathname);
    });
    await stubApi(page, { ...halo, trailers: [] });
    await stubTrailers(page);
    await page.goto('/product/9PP5G1F0C2B6');
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Halo Infinite');
    await page.goto('/');
    await expect(page.getByRole('heading', { level: 1 })).toBeVisible();
    expect(scripts.filter((s) => /\/assets\/hls[-.]/.test(s))).toEqual([]);

    await page.unrouteAll({ behavior: 'ignoreErrors' });
    await stubApi(page, halo);
    await stubTrailers(page);
    await page.goto('/watch/9PP5G1F0C2B6/1');
    await expect.poll(() => scripts.filter((s) => /\/assets\/hls[-.]/.test(s)).length).toBeGreaterThan(0);
  });
});
