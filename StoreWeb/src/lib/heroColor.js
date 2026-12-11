// The app's own colour at the top of its page (the hero), as the Microsoft
// Store and the DanStore app use it. Shared by the product page
// (src/components/QueryTab.tsx) and its server-rendered copy
// (api/_appPage.js). Plain JavaScript so the function can import it as it is.
//
// Most listings give plain white (#FFFFFF), which is no colour at all and
// would glare in the dark theme: those, and apps with no colour, keep the
// theme's own card surface. An app with a real colour gets that exact colour,
// with text chosen to read on it, and any text colour that falls short made
// darker or lighter until it doesn't, the way the app's HeroBackdrop does.

/**
 * The colours of the site's two themes (src/index.css) that the hero starts
 * from. "light" is the light theme, with dark text; "dark" has white text.
 */
export const THEME_COLORS = {
  light: {
    foreground: '#1A1A1B',
    muted: '#606264',
    link: '#0A4DB3',
    accent: '#0D5CD2',
    accentHover: '#1A6CE0',
    onAccent: '#FFFFFF',
    star: '#9D5E00',
  },
  dark: {
    foreground: '#FFFFFF',
    muted: '#CCCDCF',
    link: '#8EC0FF',
    accent: '#4C9AFF',
    accentHover: '#6AADFF',
    onAccent: '#06142B',
    star: '#FCE300',
  },
};

// #RGB, #ARGB, #RRGGBB, #AARRGGBB; the long forms also without the "#".
const HEX = /^(?:#([0-9a-f]{3,4}|[0-9a-f]{6}|[0-9a-f]{8})|([0-9a-f]{6}|[0-9a-f]{8}))$/i;

/**
 * The app's colour as "#RRGGBB", or null when it has none worth showing:
 * missing, white, "transparent", not fully opaque, or not a colour at all.
 * Eight digits are read as #AARRGGBB, alpha first, the order the Store and
 * the DanStore app use.
 */
export const heroColor = (value) => {
  if (typeof value !== 'string') return null;
  const match = HEX.exec(value.trim());
  if (!match) return null;
  let digits = match[1] ?? match[2];
  if (digits.length <= 4) digits = [...digits].map((d) => d + d).join('');
  if (digits.length === 8) {
    if (digits.slice(0, 2).toUpperCase() !== 'FF') return null;
    digits = digits.slice(2);
  }
  const hex = `#${digits.toUpperCase()}`;
  return hex === '#FFFFFF' ? null : hex;
};

const channels = (hex) => [1, 3, 5].map((i) => parseInt(hex.slice(i, i + 2), 16));

const toHex = (rgb) =>
  `#${rgb
    .map((c) => Math.round(Math.min(255, Math.max(0, c))).toString(16).padStart(2, '0'))
    .join('')
    .toUpperCase()}`;

/** Relative luminance (WCAG): 0 for black, 1 for white. */
export const luminance = (hex) => {
  const [r, g, b] = channels(hex).map((v) => {
    const s = v / 255;
    return s <= 0.04045 ? s / 12.92 : ((s + 0.055) / 1.055) ** 2.4;
  });
  return 0.2126 * r + 0.7152 * g + 0.0722 * b;
};

/** The contrast ratio of two colours: 1 (none) to 21 (black on white). */
export const contrast = (a, b) => {
  const [hi, lo] = [luminance(a), luminance(b)].sort((x, y) => y - x);
  return (hi + 0.05) / (lo + 0.05);
};

/**
 * How light a colour looks, from 0 (black) to 1 (white): CIELAB's L*,
 * divided by 100. Its middle, 0.5, is where dark and white text read about
 * equally well; relative luminance's middle is not (WhatsApp's green has a
 * luminance under 0.5, yet white text on it is 2:1).
 */
export const lightness = (hex) => {
  const y = luminance(hex);
  const f = y > 216 / 24389 ? Math.cbrt(y) : ((24389 / 27) * y + 16) / 116;
  return Math.max(0, (116 * f - 16) / 100);
};

/** `a` moved `amount` (0 to 1) of the way towards `b`. */
export const mix = (a, b, amount) => {
  const from = channels(a);
  const to = channels(b);
  return toHex(from.map((c, i) => c + (to[i] - c) * amount));
};

/**
 * `color` made darker (or lighter) in small steps until it reaches
 * `minimum` against every colour in `against`. Unchanged when it already does.
 */
const atLeast = (color, minimum, darken, against) => {
  // Each step is a fixed share of the way from the original colour, so the
  // last one is black (or white) itself: stepping from the previous result
  // instead stalls a few levels short, where rounding undoes each step.
  const target = darken ? '#000000' : '#FFFFFF';
  let c = color;
  for (let step = 1; step <= 40 && !against.every((b) => contrast(c, b) >= minimum); step++) {
    c = mix(color, target, step / 40);
  }
  return c;
};

const reads = (color, minimum, against) => against.every((b) => contrast(color, b) >= minimum);

/**
 * A surface a little away from the colour, for the standard buttons and
 * their hover and pressed fills: lighter under dark text, darker under
 * white text, so the text reads better on it than on the colour itself.
 * When that makes no visible difference (white text on black, dark text on
 * near-white), a step towards the text instead, as long as the text still
 * reads on it.
 */
const surface = (tint, foreground, darkText, amount) => {
  const away = mix(tint, darkText ? '#FFFFFF' : '#000000', amount);
  if (contrast(away, tint) >= 1.1) return away;
  const toward = mix(tint, foreground, amount / 4);
  return contrast(foreground, toward) >= 4.5 ? toward : away;
};

const paletteIn = (scheme, tint) => {
  const theme = THEME_COLORS[scheme];
  const darkText = scheme === 'light';
  const foreground = atLeast(theme.foreground, 4.5, darkText, [tint]);
  const control = surface(tint, foreground, darkText, darkText ? 0.6 : 0.2);
  const hover = surface(tint, foreground, darkText, darkText ? 0.75 : 0.3);
  const pressed = surface(tint, foreground, darkText, darkText ? 0.45 : 0.25);
  const surfaces = [tint, control, hover, pressed];

  // Secondary text sits on the colour and on a pressed button; links and the star on the colour.
  let muted = atLeast(theme.muted, 4.5, darkText, surfaces);
  if (!reads(muted, 4.5, surfaces)) muted = foreground;
  let link = atLeast(theme.link, 4.5, darkText, [tint]);
  if (!reads(link, 4.5, [tint])) link = foreground;
  let star = atLeast(theme.star, 3, darkText, [tint]);
  if (!reads(star, 3, [tint])) star = foreground;

  // The main button must stand out from the colour (3:1). When the accent
  // doesn't, the button turns plain: filled with the text colour.
  let { accent, accentHover, onAccent } = theme;
  if (contrast(accent, tint) < 3) {
    accent = foreground;
    accentHover = mix(foreground, tint, 0.15);
    onAccent = contrast('#FFFFFF', accent) >= contrast('#000000', accent) ? '#FFFFFF' : '#000000';
  }
  const ring = contrast(theme.accent, tint) >= 3 ? theme.accent : foreground;

  return {
    foreground,
    muted,
    link,
    star,
    accent,
    accentHover,
    onAccent,
    ring,
    control,
    hover,
    pressed,
    input: mix(tint, foreground, 0.4),
    border: mix(tint, foreground, 0.12),
  };
};

/** A colour as the "H S% L%" triplet the theme's CSS variables hold. */
export const hexToTriplet = (hex) => {
  const [r, g, b] = channels(hex).map((v) => v / 255);
  const max = Math.max(r, g, b);
  const min = Math.min(r, g, b);
  const l = (max + min) / 2;
  const d = max - min;
  let h = 0;
  let s = 0;
  if (d > 0) {
    s = d / (1 - Math.abs(2 * l - 1));
    if (max === r) h = ((g - b) / d) % 6;
    else if (max === g) h = (b - r) / d + 2;
    else h = (r - g) / d + 4;
    h *= 60;
    if (h < 0) h += 360;
  }
  const round = (n) => Math.round(n * 100) / 100;
  return `${round(h)} ${round(s * 100)}% ${round(l * 100)}%`;
};

/** An "H S% L%" triplet back to "#RRGGBB". */
export const tripletToHex = (triplet) => {
  const [h, s, l] = String(triplet).replace(/%/g, '').trim().split(/\s+/).map(Number);
  const a = (s / 100) * Math.min(l / 100, 1 - l / 100);
  return toHex(
    [0, 8, 4].map((n) => {
      const k = (n + h / 30) % 12;
      return (l / 100 - a * Math.max(-1, Math.min(k - 3, 9 - k, 1))) * 255;
    }),
  );
};

/**
 * What the hero uses on the app's colour `tint` ("#RRGGBB"): `scheme` is
 * "light" (dark text) when the colour's lightness is above 0.5 and "dark"
 * (white text) otherwise. `colors` are hex values; `vars` are the theme's
 * CSS variables set to them, so the buttons and text inside the hero follow.
 */
export const heroPalette = (tint) => {
  const preferred = lightness(tint) > 0.5 ? 'light' : 'dark';
  let scheme = preferred;
  let colors = paletteIn(scheme, tint);
  // In the sliver of greys where the preferred text falls just short, the other one reads.
  if (contrast(colors.foreground, tint) < 4.5) {
    scheme = preferred === 'light' ? 'dark' : 'light';
    colors = paletteIn(scheme, tint);
  }
  const t = hexToTriplet;
  const vars = {
    '--foreground': t(colors.foreground),
    '--card-foreground': t(colors.foreground),
    '--muted-foreground': t(colors.muted),
    '--primary-text': t(colors.link),
    '--warning': t(colors.star),
    '--primary': t(colors.accent),
    '--primary-hover': t(colors.accentHover),
    '--primary-foreground': t(colors.onAccent),
    '--ring': t(colors.ring),
    '--control': t(colors.control),
    '--accent': t(colors.hover),
    '--accent-foreground': t(colors.foreground),
    '--muted': t(colors.pressed),
    '--input': t(colors.input),
    '--border': t(colors.border),
    // The gap between a focused button and its ring is the colour behind it.
    '--background': t(tint),
  };
  return { scheme, colors, vars };
};

/**
 * The hero's colour for a product, or null when it has none worth showing
 * (the hero then keeps the theme's card surface).
 */
export const heroStyle = (product) => {
  const tint = heroColor(product?.backgroundColor);
  if (!tint) return null;
  const { scheme, vars } = heroPalette(tint);
  return { backgroundColor: tint, scheme, vars };
};
