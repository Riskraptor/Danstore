// Types for heroColor.js (plain JavaScript so api/_appPage.js can import it).

export interface ThemeColors {
  foreground: string;
  muted: string;
  link: string;
  accent: string;
  accentHover: string;
  onAccent: string;
  star: string;
}

export interface HeroColors extends ThemeColors {
  ring: string;
  control: string;
  hover: string;
  pressed: string;
  input: string;
  border: string;
}

export type HeroScheme = 'light' | 'dark';

export const THEME_COLORS: Record<HeroScheme, ThemeColors>;
export function heroColor(value: unknown): string | null;
export function luminance(hex: string): number;
export function contrast(a: string, b: string): number;
export function lightness(hex: string): number;
export function mix(a: string, b: string, amount: number): string;
export function hexToTriplet(hex: string): string;
export function tripletToHex(triplet: string): string;
export function heroPalette(tint: string): { scheme: HeroScheme; colors: HeroColors; vars: Record<string, string> };
export function heroStyle(product: { backgroundColor?: unknown } | null | undefined): {
  backgroundColor: string;
  scheme: HeroScheme;
  vars: Record<string, string>;
} | null;
