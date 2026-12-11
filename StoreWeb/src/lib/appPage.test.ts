import { describe, expect, it } from 'vitest';
import { escapeHtml, injectIntoTemplate, jsonForScript, relatedChart, renderAppBody, renderAppHead } from '../../api/_appPage.js';
import { renderSitemap } from '../../api/sitemap-apps.js';

const template = `<!doctype html><html><head>
  <title>DanStore: generic</title>
  <meta name="description"
    content="generic" data-rh="true" />
  <meta property="og:title" content="generic" data-rh="true" />
  <meta name="theme-color" content="#3b82f6">
  <script type="module" crossorigin src="/assets/index-abc.js"></script>
</head><body><div id="root"></div><noscript><h1>Fallback</h1></noscript></body></html>`;

const evil = {
  found: true,
  productId: '9N0DX20HK701',
  title: 'Evil </script><script>alert(1)</script> $& app',
  description: 'Line one\n<img src=x onerror=alert(1)> $1',
  publisher: 'Acme "Quotes"',
  images: [{ purpose: 'Screenshot', url: 'javascript:alert(1)' }, { purpose: 'Screenshot', url: 'https://store-images.s-microsoft.com/image/shot' }],
};

describe('app page pre-rendering', () => {
  it('escapes text and keeps JSON from closing its script element', () => {
    expect(escapeHtml(`<a href="x">'&`)).toBe('&lt;a href=&quot;x&quot;&gt;&#39;&amp;');
    const json = jsonForScript({ t: '</script><!--' });
    expect(json).not.toContain('<');
    expect(JSON.parse(json)).toEqual({ t: '</script><!--' });
  });

  it('replaces the generic tags and fills #root, leaving app text inert', () => {
    const html = injectIntoTemplate(template, renderAppHead(evil), renderAppBody(evil, []))!;
    expect(html).not.toContain('content="generic"');
    expect(html).not.toContain('DanStore: generic');
    expect(html).not.toContain('<noscript>');
    expect(html).toContain('<meta name="theme-color" content="#3b82f6">');
    expect(html).toContain('<script type="module" crossorigin src="/assets/index-abc.js"></script>');
    expect(html).toContain('<link rel="canonical" href="https://danstore.kavangi.co.ke/product/9N0DX20HK701" data-rh="true">');
    expect(html).not.toContain('<script>alert(1)');
    expect(html).not.toContain('<img src=x');
    expect(html).not.toContain('javascript:');
    expect(html).toContain('$&amp; app'); // "$&" is not a replacement pattern here
    expect(html).toContain('$1');
    expect(html.match(/<h1/g)).toHaveLength(1);
    expect(html).toContain('winget install --id 9N0DX20HK701 --source msstore');
    expect(html).toContain('https://store-images.s-microsoft.com/image/shot?w=640');
  });

  it('links popular apps except the page itself', () => {
    const body = renderAppBody(evil, [
      { productId: '9N0DX20HK701', title: 'Self' },
      { productId: '9nksqgp7f2nh', title: 'WhatsApp' },
      { productId: 42, title: 'Broken' },
    ]);
    expect(body).toContain('href="/product/9NKSQGP7F2NH"');
    expect(body).not.toContain('>Self<');
    expect(body).not.toContain('Broken');
  });

  it('calls the related row games for a game, as the page does, and lists games there', () => {
    const popular = [{ productId: '9NBLGGH2JHXJ', title: 'Minecraft Launcher' }];
    const game = { ...evil, productKind: 'Game' };
    expect(renderAppBody(game, popular)).toContain('>Popular games on the Store</h2>');
    expect(renderAppBody(game, popular)).not.toContain('Popular apps on the Store');
    expect(renderAppBody({ ...evil, productKind: 'Application' }, popular)).toContain('>Popular apps on the Store</h2>');
    expect(renderAppBody({ ...evil, productKind: 'GAME' }, popular)).toContain('Popular games on the Store');
    // The function behind the page asks the Store for the matching chart.
    expect(relatedChart(game)).toEqual({ media: 'games', title: 'Popular games on the Store' });
    expect(relatedChart({ ...evil, productKind: 'Application' })).toEqual({ media: 'apps', title: 'Popular apps on the Store' });
    expect(relatedChart({})).toEqual({ media: 'apps', title: 'Popular apps on the Store' });
  });

  it('falls back to the short description only when there is no description, as the page does', () => {
    const short = 'The short one.';
    // An empty description is still the description: the page shows none, so the copy shows none.
    expect(renderAppBody({ ...evil, description: '', shortDescription: short }, [])).not.toContain(short);
    expect(renderAppBody({ ...evil, description: '', shortDescription: short }, [])).not.toContain('id="description-heading"');
    expect(renderAppBody({ ...evil, description: undefined, shortDescription: short }, [])).toContain(short);
    expect(renderAppBody({ ...evil, description: null, shortDescription: short }, [])).toContain(short);
  });

  it('is laid out like the Store: Open in DanStore first, then the sections, then Report this app', () => {
    const body = renderAppBody(
      {
        found: true,
        productId: '9NKSQGP7F2NH',
        title: 'WhatsApp',
        publisher: 'WhatsApp Inc.',
        rating: 4.4,
        ratingCount: 2570894,
        category: 'Social',
        displayPrice: 'Free',
        releaseDate: '2019-03-13T00:00:00Z',
        description: 'Messages.',
        images: [{ purpose: 'Screenshot', url: 'https://store-images.s-microsoft.com/image/shot' }],
      },
      [],
    );
    const order = ['Open in DanStore', 'Get packages', 'Share', '>Screenshots<', '>Description<', '>Install with winget<', '>Additional information<', 'Report this app'];
    const at = order.map((text) => body.indexOf(text));
    expect(at.every((i) => i > 0)).toBe(true);
    expect([...at].sort((a, b) => a - b)).toEqual(at);
    expect(body).toContain('href="danstore://app/9NKSQGP7F2NH"');
    expect(body).toContain('href="/feedback?type=app&amp;id=9NKSQGP7F2NH&amp;name=WhatsApp"');
    expect(body).toContain('>Release date</dt>');
    expect(body).toContain('>13 Mar 2019</dd>');
    expect(body).toContain('2.6M ratings');
    expect(body).not.toMatch(/undefined|N\/A|NaN/);
    // No visible breadcrumb: the page itself has none (the structured data keeps it).
    expect(body).not.toContain('aria-label="Breadcrumb"');
  });

  it('puts trailers first in the row, as pictures linking to DanStore’s trailer page (no player)', () => {
    const halo = {
      found: true,
      productId: '9pp5g1f0c2b6',
      title: 'Halo "Infinite"',
      images: [{ purpose: 'Screenshot', url: 'https://store-images.s-microsoft.com/image/shot' }],
      trailers: [
        { title: 'Campaign', image: 'https://store-images.s-microsoft.com/image/apps.campaign', hls: 'https://cdn.trailers.xboxservices.com/a-AVS.m3u8' },
        { title: 'Multiplayer', image: '//store-images.s-microsoft.com/image/apps.multiplayer', hls: 'https://cdn.trailers.xboxservices.com/b-AVS.m3u8' },
      ],
    };
    const body = renderAppBody(halo, []);
    expect(body).toContain('>Trailers and screenshots</h2>');
    const first = body.indexOf('href="/watch/9PP5G1F0C2B6/1"');
    const second = body.indexOf('href="/watch/9PP5G1F0C2B6/2"');
    const shot = body.indexOf('image/shot?w=640');
    expect(first).toBeGreaterThan(0);
    expect(second).toBeGreaterThan(first);
    expect(shot).toBeGreaterThan(second);
    expect(body).toContain('aria-label="Play trailer 1 of 2: Halo &quot;Infinite&quot;"');
    expect(body).toContain('https://store-images.s-microsoft.com/image/apps.multiplayer?w=640');
    expect(body).not.toContain('<video');
    expect(body).not.toContain('.m3u8');

    const trailersOnly = renderAppBody({ ...halo, images: [], trailers: halo.trailers.slice(0, 1) }, []);
    expect(trailersOnly).toContain('>Trailers</h2>');
    expect(trailersOnly).toContain('aria-label="Play trailer: Halo &quot;Infinite&quot;"');
    expect(renderAppBody({ ...halo, trailers: [] }, [])).toContain('>Screenshots</h2>');
  });

  it('keeps the Product ID in view and the other IDs in a closed "Technical details"', () => {
    const body = renderAppBody(
      {
        found: true,
        productId: '9NKSQGP7F2NH',
        title: 'WhatsApp',
        packageFamilyName: '5319275A.WhatsAppDesktop_cv1g1gvanyjgm',
        skuId: '0010',
      },
      [],
    );
    const open = body.indexOf('<details');
    const close = body.indexOf('</details>');
    expect(open).toBeGreaterThan(0);
    const details = body.slice(open, close);
    expect(details).not.toMatch(/<details[^>]*\sopen/);
    expect(details).toMatch(/<summary[^>]*>[\s\S]*Technical details[\s\S]*<\/summary>/);
    expect(details).toContain('5319275A.WhatsAppDesktop_cv1g1gvanyjgm');
    expect(details).toContain('>SKU ID<');
    // The Product ID is outside it, and the old heading is gone.
    const productId = body.indexOf('data-testid="product-id"');
    expect(productId).toBeGreaterThan(0);
    expect(productId < open || productId > close).toBe(true);
    expect(body).not.toContain('>Identifiers<');
  });

  it('has no "Technical details" when there are no other IDs', () => {
    const body = renderAppBody({ found: true, productId: '9NKSQGP7F2NH', title: 'WhatsApp' }, []);
    expect(body).not.toContain('Technical details');
    expect(body).toContain('data-testid="product-id"');
  });

  it('tints the hero with a real colour and leaves white listings on the card surface', () => {
    const tinted = renderAppBody({ found: true, productId: '9NKSQGP7F2NH', title: 'WhatsApp', backgroundColor: '#25D366' }, []);
    expect(tinted).toMatch(/data-testid="app-hero"[^>]*style="background-color:#25D366;--foreground:[^"]+"/);
    for (const colour of ['#FFFFFF', 'transparent', '#8025D366', 'red; background:url(x)', undefined]) {
      const plain = renderAppBody({ found: true, productId: '9NKSQGP7F2NH', title: 'WhatsApp', backgroundColor: colour }, []);
      expect(plain).not.toContain('background-color:');
      expect(plain).toMatch(/data-testid="app-hero" class="[^"]*\bbg-card\b/);
    }
  });

  it('refuses a template that is not the built app', () => {
    expect(injectIntoTemplate('<html><body>hi</body></html>', '', '')).toBeNull();
    expect(injectIntoTemplate(null, '', '')).toBeNull();
  });
});

describe('app sitemap', () => {
  it('lists each valid product once at its canonical address', () => {
    const xml = renderSitemap(
      [{ productId: '9nksqgp7f2nh' }, { productId: '9NKSQGP7F2NH' }, { productId: 'XP9KHM4BK9FZ7Q' }, { productId: '<bad>' }, {}],
      '2026-10-19',
    );
    expect(xml.match(/<url>/g)).toHaveLength(2);
    expect(xml).toContain('<loc>https://danstore.kavangi.co.ke/product/9NKSQGP7F2NH</loc><lastmod>2026-10-19</lastmod>');
    expect(xml).not.toContain('bad');
  });
});
