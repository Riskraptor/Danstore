import { describe, expect, it } from 'vitest';
import { DEFAULT_REGION, isValidRegion, regionFromLocales } from './region';

describe('regionFromLocales', () => {
  it('takes the market and language from the first locale that names a known market', () => {
    expect(regionFromLocales(['en-KE', 'en-US'])).toEqual({ market: 'KE', lang: 'en' });
    expect(regionFromLocales(['de-DE'])).toEqual({ market: 'DE', lang: 'de' });
    expect(regionFromLocales(['fr', 'fr-FR'])).toEqual({ market: 'FR', lang: 'fr' });
  });

  it('reads the market from scripted locales', () => {
    expect(regionFromLocales(['zh-Hant-TW'])).toEqual({ market: 'TW', lang: 'zh' });
  });

  it("uses the market's language when the browser's is not offered", () => {
    expect(regionFromLocales(['gsw-CH'])).toEqual({ market: 'CH', lang: 'de' });
  });

  it('keeps the default market for language-only or unknown locales', () => {
    expect(regionFromLocales(['es'])).toEqual({ market: 'US', lang: 'es' });
    expect(regionFromLocales(['xx-ZZ'])).toEqual(DEFAULT_REGION);
    expect(regionFromLocales([])).toEqual(DEFAULT_REGION);
  });
});

describe('isValidRegion', () => {
  it('accepts only offered markets and languages', () => {
    expect(isValidRegion({ market: 'KE', lang: 'sw' })).toBe(true);
    expect(isValidRegion({ market: 'ke', lang: 'sw' })).toBe(false);
    expect(isValidRegion({ market: 'KE', lang: 'xx' })).toBe(false);
    expect(isValidRegion('KE')).toBe(false);
    expect(isValidRegion(null)).toBe(false);
  });
});
