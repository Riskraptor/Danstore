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
});
