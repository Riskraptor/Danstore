import { readFileSync } from 'node:fs';
import { describe, expect, it } from 'vitest';
import { STATIC_PAGES } from '@/content/staticPages';

interface Rewrite {
  source: string;
  destination: string;
}

const vercel = JSON.parse(readFileSync(new URL('../../vercel.json', import.meta.url), 'utf8')) as { rewrites: Rewrite[] };

/** Where vercel.json sends a path: a simplified path-to-regexp match (":name(a|b)" and ":name" segments). */
const destinationFor = (path: string): string | null => {
  for (const { source, destination } of vercel.rewrites) {
    const names: string[] = [];
    const pattern = source.replace(/:(\w+)(\(([^)]*)\))?/g, (_, name: string, _group, alternatives?: string) => {
      names.push(name);
      return alternatives ? `(${alternatives})` : '([^/]+)';
    });
    const match = new RegExp(`^${pattern}$`).exec(path);
    if (!match) continue;
    return names.reduce((dest, name, i) => dest.replace(`:${name}`, match[i + 1]), destination);
  }
  return null;
};

describe('vercel.json routing', () => {
  it('serves every prerendered page from its own HTML file', () => {
    for (const path of STATIC_PAGES) expect(destinationFor(path), path).toBe(`${path}.html`);
  });

  it('leaves unknown pages and guides unmatched, so they get the 404 page', () => {
    expect(destinationFor('/no-such-page')).toBeNull();
    expect(destinationFor('/guides/no-such-guide')).toBeNull();
    expect(destinationFor('/favicon.ico')).toBeNull();
  });

  it('keeps the app routes that take an ID', () => {
    expect(destinationFor('/packages/9NKSQGP7F2NH')).toBe('/packages.html');
    expect(destinationFor('/product/9NKSQGP7F2NH')).toBe('/api/app/9NKSQGP7F2NH');
  });

  it('serves the trailer page from the app shell, for any product ID and trailer number', () => {
    expect(destinationFor('/watch/9PP5G1F0C2B6/1')).toBe('/app-shell.html');
    expect(destinationFor('/watch/9pp5g1f0c2b6/12')).toBe('/app-shell.html');
    expect(destinationFor('/watch/9PP5G1F0C2B6')).toBeNull();
  });

  // api/[...path].js only catches one segment after /api/ (live, December 2026:
  // /api/donate reached the proxy, /api/donate/supporters got Vercel's own 404).
  // The function still reads the address asked for, so the proxy forwards it as is.
  it('sends the nested API addresses the site and the app call to the proxy', () => {
    expect(destinationFor('/api/donate/supporters')).toBe('/api');
    expect(destinationFor('/api/feedback/status')).toBe('/api');
  });

  it('leaves the API addresses that have their own functions alone', () => {
    expect(destinationFor('/api/app/9NKSQGP7F2NH')).toBeNull();
    expect(destinationFor('/api/share/abc123')).toBeNull();
    expect(destinationFor('/api/donate')).toBeNull();
    expect(destinationFor('/api/feedback')).toBeNull();
  });
});

describe('vercel.json headers for the trailer page', () => {
  const { headers } = JSON.parse(readFileSync(new URL('../../vercel.json', import.meta.url), 'utf8')) as {
    headers: { source: string; headers: { key: string; value: string }[] }[];
  };

  it('keeps it out of search engines, even those that don’t run the page’s script', () => {
    const watch = headers.find((h) => h.source.startsWith('/watch/'));
    expect(watch?.headers).toContainEqual({ key: 'X-Robots-Tag', value: 'noindex' });
    expect(new RegExp(`^${watch!.source.replace('(.*)', '.*')}$`).test('/watch/9PP5G1F0C2B6/1')).toBe(true);
  });
});

describe('vercel.json content security policy', () => {
  const { headers } = JSON.parse(readFileSync(new URL('../../vercel.json', import.meta.url), 'utf8')) as {
    headers: { source: string; headers: { key: string; value: string }[] }[];
  };
  const csp = headers[0].headers.find((h) => h.key === 'Content-Security-Policy')?.value ?? '';
  const directive = (name: string) =>
    csp
      .split(';')
      .map((d) => d.trim())
      .find((d) => d.startsWith(`${name} `)) ?? '';

  it('runs scripts only from the site’s own files', () => {
    expect(directive('script-src')).toBe("script-src 'self'");
  });

  it('allows the inline stylesheet the prerendered pages carry', () => {
    expect(directive('style-src')).toContain("'unsafe-inline'");
  });

  it('lets trailers play: video from the trailer server through the page’s own player (blob:), and its worker', () => {
    expect(directive('media-src')).toBe("media-src 'self' blob: https:");
    expect(directive('worker-src')).toBe("worker-src 'self' blob:");
  });

  it('changes nothing else in the policy', () => {
    expect(csp).toBe(
      "default-src 'self'; base-uri 'self'; object-src 'none'; frame-ancestors 'none'; form-action 'self'; img-src 'self' data: https:; media-src 'self' blob: https:; font-src 'self'; style-src 'self' 'unsafe-inline'; script-src 'self'; connect-src 'self' https:; worker-src 'self' blob:; manifest-src 'self'; upgrade-insecure-requests",
    );
  });
});
