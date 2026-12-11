import { readFileSync } from 'node:fs';
import path from 'node:path';
import { describe, expect, it } from 'vitest';
import { THEME_COLORS, contrast, heroColor, heroPalette, heroStyle, lightness, tripletToHex } from './heroColor';

describe('heroColor: the app’s colour, or none', () => {
  it('treats white, transparent, missing and garbage as no colour', () => {
    expect(heroColor('#FFFFFF')).toBeNull();
    expect(heroColor('#ffffff')).toBeNull();
    expect(heroColor('#FFF')).toBeNull();
    expect(heroColor('transparent')).toBeNull();
    expect(heroColor('')).toBeNull();
    expect(heroColor('   ')).toBeNull();
    expect(heroColor(null)).toBeNull();
    expect(heroColor(undefined)).toBeNull();
    expect(heroColor(42)).toBeNull();
    expect(heroColor('not a colour')).toBeNull();
    expect(heroColor('#12345')).toBeNull();
    expect(heroColor('#GGGGGG')).toBeNull();
    expect(heroColor('rgb(37, 211, 102)')).toBeNull();
    // Three letters that happen to be hex digits are a word, not a colour.
    expect(heroColor('bad')).toBeNull();
  });

  it('keeps a real colour, written the one way', () => {
    expect(heroColor('#25D366')).toBe('#25D366');
    expect(heroColor(' #25d366 ')).toBe('#25D366');
    expect(heroColor('25D366')).toBe('#25D366');
    expect(heroColor('#000000')).toBe('#000000');
    expect(heroColor('#767676')).toBe('#767676');
    expect(heroColor('#0A0')).toBe('#00AA00');
  });

  it('reads 8 digits as #AARRGGBB (the Store’s order) and keeps only fully opaque colours', () => {
    expect(heroColor('#FF25D366')).toBe('#25D366');
    expect(heroColor('#8025D366')).toBeNull();
    expect(heroColor('#0025D366')).toBeNull();
    expect(heroColor('#FFFFFFFF')).toBeNull();
    // #ARGB, the short form.
    expect(heroColor('#8A00')).toBeNull();
    expect(heroColor('#FA00')).toBe('#AA0000');
  });
});

describe('heroPalette: text that reads on the colour', () => {
  it('uses dark text when the colour is light (lightness above 0.5), white when it is dark', () => {
    expect(lightness('#000000')).toBe(0);
    expect(lightness('#FFFFFF')).toBeCloseTo(1, 5);
    expect(lightness('#25D366')).toBeGreaterThan(0.5);
    expect(lightness('#767676')).toBeLessThan(0.5);

    expect(heroPalette('#25D366').scheme).toBe('light');
    expect(heroPalette('#000000').scheme).toBe('dark');
    expect(heroPalette('#767676').scheme).toBe('dark');
    expect(heroPalette('#F5F5F5').scheme).toBe('light');
    expect(heroPalette('#0D5CD3').scheme).toBe('dark');
  });

  /** Every guarantee the hero relies on, for one colour. */
  const check = (tint: string) => {
    const { colors: c } = heroPalette(tint);
    const surfaces = [tint, c.control, c.hover, c.pressed];
    const problems: string[] = [];
    const need = (label: string, ratio: number, minimum: number) => {
      if (ratio < minimum) problems.push(`${tint} ${label}: ${ratio.toFixed(2)}`);
    };
    for (const s of surfaces) {
      need(`text on ${s}`, contrast(c.foreground, s), 4.5);
      need(`secondary text on ${s}`, contrast(c.muted, s), 4.5);
    }
    need('link', contrast(c.link, tint), 4.5);
    need('star', contrast(c.star, tint), 3);
    need('main button against the colour', contrast(c.accent, tint), 3);
    need('main button text', contrast(c.onAccent, c.accent), 4.5);
    need('main button text, hovered', contrast(c.onAccent, c.accentHover), 4.5);
    need('focus ring', contrast(c.ring, tint), 3);
    return problems;
  };

  it.each(['#25D366', '#000000', '#767676', '#0D5CD3', '#4C9AFF', '#F5F5F5', '#FFFF00', '#FF0000', '#7F7F7F', '#808080', '#777777'])(
    'reads at 4.5:1 (3:1 for the star and the button’s edge) on %s',
    (tint) => {
      expect(check(tint)).toEqual([]);
    },
  );

  it('reads on every colour, mid-greys and the accent’s own blues included', () => {
    const problems: string[] = [];
    const steps = Array.from({ length: 18 }, (_, i) => Math.min(255, i * 15));
    for (const r of steps) for (const g of steps) for (const b of steps) {
      const tint = `#${[r, g, b].map((v) => v.toString(16).padStart(2, '0')).join('').toUpperCase()}`;
      problems.push(...check(tint));
    }
    // A sweep of greys, where white and dark text read about equally well.
    for (let v = 0; v <= 255; v++) problems.push(...check(`#${v.toString(16).padStart(2, '0').repeat(3).toUpperCase()}`));
    expect(problems).toEqual([]);
  });

  it('keeps the theme’s accent when it stands out, and fills the button with the text colour when it doesn’t', () => {
    // On black, the dark theme's blue stands out.
    expect(heroPalette('#000000').colors.accent).toBe(THEME_COLORS.dark.accent);
    // On the accent's own blue, it can't: the button turns plain.
    const blue = heroPalette('#4C9AFF');
    expect(blue.colors.accent).toBe(blue.colors.foreground);
  });

  it('gives the CSS variables as HSL triplets that land on the same colours', () => {
    const { colors, vars } = heroPalette('#25D366');
    expect(tripletToHex(vars['--foreground'])).toBe(colors.foreground);
    expect(tripletToHex(vars['--primary'])).toBe(colors.accent);
    expect(tripletToHex(vars['--muted-foreground'])).toBe(colors.muted);
    expect(tripletToHex(vars['--primary-text'])).toBe(colors.link);
    for (const value of Object.values(vars)) expect(value).toMatch(/^\d+(\.\d+)? \d+(\.\d+)?% \d+(\.\d+)?%$/);
  });
});

describe('heroStyle', () => {
  it('is nothing for an app without a colour, so the hero keeps the theme’s card surface', () => {
    expect(heroStyle({ backgroundColor: '#FFFFFF' })).toBeNull();
    expect(heroStyle({ backgroundColor: 'transparent' })).toBeNull();
    expect(heroStyle({})).toBeNull();
  });

  it('is the exact colour, with the text colours that read on it', () => {
    const style = heroStyle({ backgroundColor: '#25d366' })!;
    expect(style.backgroundColor).toBe('#25D366');
    expect(style.scheme).toBe('light');
    expect(style.vars['--foreground']).toBeDefined();
  });
});

describe('the theme colours the hero starts from', () => {
  const css = readFileSync(path.resolve(__dirname, '../index.css'), 'utf8');
  const block = (opener: string) => {
    const start = css.indexOf(opener);
    const body = css.slice(start + opener.length, css.indexOf('}', start));
    return Object.fromEntries([...body.matchAll(/--([\w-]+):\s*([^;]+);/g)].map(([, name, value]) => [name, value.trim()]));
  };
  const near = (a: string, b: string) =>
    Math.max(...[1, 3, 5].map((i) => Math.abs(parseInt(a.slice(i, i + 2), 16) - parseInt(b.slice(i, i + 2), 16))));

  it.each([
    ['light', ':root {'],
    ['dark', '.dark {'],
  ] as const)('match index.css (%s)', (name, opener) => {
    const theme = block(opener);
    const ours = THEME_COLORS[name];
    const pairs: [string, string][] = [
      [ours.foreground, theme.foreground],
      [ours.muted, theme['muted-foreground']],
      [ours.link, theme['primary-text']],
      [ours.accent, theme.primary],
      [ours.accentHover, theme['primary-hover']],
      [ours.onAccent, theme['primary-foreground']],
      [ours.star, theme.warning],
    ];
    for (const [hex, hsl] of pairs) {
      const [h, s, l] = hsl.replace(/%/g, '').split(/\s+/);
      expect(near(hex, tripletToHex(`${h} ${s}% ${l}%`)), `${hex} vs ${hsl}`).toBeLessThanOrEqual(1);
    }
  });
});
