import { readFileSync } from 'node:fs';
import path from 'node:path';
import { describe, expect, it } from 'vitest';

/**
 * Every text colour in the site's theme (src/index.css) must stay readable,
 * at least 4.5:1 (WCAG AA), on every surface it can sit on in its theme:
 * the window, the header layer, cards (and their hover fill), flyouts,
 * controls and the muted and hover surfaces.
 */

const css = readFileSync(path.resolve(__dirname, '../index.css'), 'utf8');

/** The custom properties declared directly inside the block that opens with `opener`. */
const block = (opener: string) => {
  const start = css.indexOf(opener);
  if (start < 0) throw new Error(`No ${opener} block in index.css`);
  const body = css.slice(start + opener.length, css.indexOf('}', start));
  return Object.fromEntries([...body.matchAll(/--([\w-]+):\s*([^;]+);/g)].map(([, name, value]) => [name, value.trim()]));
};

const light = block(':root {');
const dark = block('.dark {');
const systemDark = block(':root:not(.light) {');

/** "216 88% 43.9%" to its sRGB channels, 0 to 1. */
const rgb = (hsl: string) => {
  const [h, s, l] = hsl.replace(/%/g, '').split(/\s+/).map(Number);
  const a = (s / 100) * Math.min(l / 100, 1 - l / 100);
  return [0, 8, 4].map((n) => {
    const k = (n + h / 30) % 12;
    return l / 100 - a * Math.max(-1, Math.min(k - 3, 9 - k, 1));
  });
};

/** How far, in 0 to 255 steps, an HSL value lands from a hex colour on its worst channel. */
const offBy = (hsl: string, hex: string) =>
  Math.max(...rgb(hsl).map((c, i) => Math.abs(Math.round(c * 255) - parseInt(hex.slice(1 + i * 2, 3 + i * 2), 16))));

const luminance = (hsl: string) => {
  const [r, g, b] = rgb(hsl).map((c) => (c <= 0.04045 ? c / 12.92 : ((c + 0.055) / 1.055) ** 2.4));
  return 0.2126 * r + 0.7152 * g + 0.0722 * b;
};

const contrast = (a: string, b: string) => {
  const [hi, lo] = [luminance(a), luminance(b)].sort((x, y) => y - x);
  return (hi + 0.05) / (lo + 0.05);
};

const TEXT = ['foreground', 'muted-foreground', 'primary-text'];
const SURFACES = ['background', 'layer', 'card', 'card-hover', 'popover', 'muted', 'accent', 'secondary', 'control'];

describe.each([
  ['light', light],
  ['dark', dark],
])('the %s theme', (_name, theme) => {
  for (const text of TEXT) {
    it(`${text} is at least 4.5:1 on every surface`, () => {
      for (const surface of SURFACES) {
        expect(contrast(theme[text], theme[surface]), `${text} on ${surface}`).toBeGreaterThanOrEqual(4.5);
      }
    });
  }

  it('text on the accent button is at least 4.5:1, resting and hovered', () => {
    expect(contrast(theme['primary-foreground'], theme.primary)).toBeGreaterThanOrEqual(4.5);
    expect(contrast(theme['primary-foreground'], theme['primary-hover'])).toBeGreaterThanOrEqual(4.5);
  });
});

it('the system dark theme matches the .dark theme', () => {
  expect(systemDark).toEqual(dark);
});

it('uses the app’s accents (App.axaml): AccentBrush for fills, AccentTextBrush for text', () => {
  const app = [
    [light.primary, '#0D5CD3'],
    [light['primary-text'], '#0A4DB3'],
    [dark.primary, '#4C9AFF'],
    [dark['primary-text'], '#8EC0FF'],
  ];
  for (const [hsl, hex] of app) expect(offBy(hsl, hex), `${hsl} is ${hex}`).toBeLessThanOrEqual(1);
});
