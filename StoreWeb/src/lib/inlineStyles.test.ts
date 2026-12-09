import { describe, expect, it } from 'vitest';
import { inlineStylesheets } from './inlineStyles.js';

const page = (head: string) => `<!doctype html><html><head>
  <script type="module" crossorigin src="/assets/main-abc.js"></script>
  <link rel="modulepreload" crossorigin href="/assets/react-abc.js">
  ${head}
</head><body><div id="root"></div></body></html>`;

describe('inlineStylesheets', () => {
  it('puts the linked stylesheet into a <style> element and leaves scripts alone', () => {
    const html = inlineStylesheets(page('<link rel="stylesheet" crossorigin href="/assets/main-abc.css">'), (href) =>
      href === '/assets/main-abc.css' ? 'body{margin:0}' : '',
    );
    expect(html).toContain('<style>body{margin:0}</style>');
    expect(html).not.toContain('rel="stylesheet"');
    expect(html).toContain('<script type="module" crossorigin src="/assets/main-abc.js"></script>');
    expect(html).toContain('<link rel="modulepreload" crossorigin href="/assets/react-abc.js">');
    expect(html).not.toMatch(/<script>|<script type="module">/);
  });

  it('keeps "$" sequences in the CSS as they are', () => {
    const html = inlineStylesheets(page('<link rel="stylesheet" href="/assets/a.css">'), () => '.a::after{content:"$&"}');
    expect(html).toContain('<style>.a::after{content:"$&"}</style>');
  });

  it('leaves a page with no stylesheet link unchanged', () => {
    const html = page('<style>body{margin:0}</style>');
    expect(inlineStylesheets(html, () => 'never read')).toBe(html);
  });

  it('refuses CSS that would close the <style> element early', () => {
    expect(() => inlineStylesheets(page('<link rel="stylesheet" href="/assets/a.css">'), () => 'a{}</style><b>')).toThrow(/cannot be inlined/);
  });
});
