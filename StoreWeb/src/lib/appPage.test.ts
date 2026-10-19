import { describe, expect, it } from 'vitest';
import { escapeHtml, injectIntoTemplate, jsonForScript, renderAppBody, renderAppHead } from '../../api/_appPage.js';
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
