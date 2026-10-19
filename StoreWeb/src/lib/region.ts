/**
 * The Microsoft Store market and language requests are made in. The market
 * decides availability, prices and currency, and the charts; the language
 * decides the text Microsoft returns. Both are passed to the API as
 * `market` and `lang`.
 */
export interface Region {
  /** ISO 3166 country code, upper case ("KE"). */
  market: string;
  /** ISO 639 language code, lower case ("en"). */
  lang: string;
}

export const DEFAULT_REGION: Region = { market: 'US', lang: 'en' };

/** Markets offered in the picker, each with the language its Store uses by default. */
export const MARKETS: { id: string; name: string; lang: string }[] = [
  { id: 'AR', name: 'Argentina', lang: 'es' },
  { id: 'AU', name: 'Australia', lang: 'en' },
  { id: 'AT', name: 'Austria', lang: 'de' },
  { id: 'BE', name: 'Belgium', lang: 'nl' },
  { id: 'BR', name: 'Brazil', lang: 'pt' },
  { id: 'CA', name: 'Canada', lang: 'en' },
  { id: 'CL', name: 'Chile', lang: 'es' },
  { id: 'CN', name: 'China', lang: 'zh' },
  { id: 'CO', name: 'Colombia', lang: 'es' },
  { id: 'CZ', name: 'Czechia', lang: 'cs' },
  { id: 'DK', name: 'Denmark', lang: 'da' },
  { id: 'EG', name: 'Egypt', lang: 'ar' },
  { id: 'FI', name: 'Finland', lang: 'fi' },
  { id: 'FR', name: 'France', lang: 'fr' },
  { id: 'DE', name: 'Germany', lang: 'de' },
  { id: 'GH', name: 'Ghana', lang: 'en' },
  { id: 'GR', name: 'Greece', lang: 'el' },
  { id: 'HK', name: 'Hong Kong', lang: 'zh' },
  { id: 'HU', name: 'Hungary', lang: 'hu' },
  { id: 'IN', name: 'India', lang: 'en' },
  { id: 'ID', name: 'Indonesia', lang: 'id' },
  { id: 'IE', name: 'Ireland', lang: 'en' },
  { id: 'IL', name: 'Israel', lang: 'he' },
  { id: 'IT', name: 'Italy', lang: 'it' },
  { id: 'JP', name: 'Japan', lang: 'ja' },
  { id: 'KE', name: 'Kenya', lang: 'en' },
  { id: 'KR', name: 'Korea', lang: 'ko' },
  { id: 'MY', name: 'Malaysia', lang: 'en' },
  { id: 'MX', name: 'Mexico', lang: 'es' },
  { id: 'MA', name: 'Morocco', lang: 'fr' },
  { id: 'NL', name: 'Netherlands', lang: 'nl' },
  { id: 'NZ', name: 'New Zealand', lang: 'en' },
  { id: 'NG', name: 'Nigeria', lang: 'en' },
  { id: 'NO', name: 'Norway', lang: 'nb' },
  { id: 'PK', name: 'Pakistan', lang: 'en' },
  { id: 'PE', name: 'Peru', lang: 'es' },
  { id: 'PH', name: 'Philippines', lang: 'en' },
  { id: 'PL', name: 'Poland', lang: 'pl' },
  { id: 'PT', name: 'Portugal', lang: 'pt' },
  { id: 'RO', name: 'Romania', lang: 'ro' },
  { id: 'SA', name: 'Saudi Arabia', lang: 'ar' },
  { id: 'SG', name: 'Singapore', lang: 'en' },
  { id: 'ZA', name: 'South Africa', lang: 'en' },
  { id: 'ES', name: 'Spain', lang: 'es' },
  { id: 'SE', name: 'Sweden', lang: 'sv' },
  { id: 'CH', name: 'Switzerland', lang: 'de' },
  { id: 'TW', name: 'Taiwan', lang: 'zh' },
  { id: 'TZ', name: 'Tanzania', lang: 'en' },
  { id: 'TH', name: 'Thailand', lang: 'th' },
  { id: 'TR', name: 'Türkiye', lang: 'tr' },
  { id: 'UG', name: 'Uganda', lang: 'en' },
  { id: 'UA', name: 'Ukraine', lang: 'uk' },
  { id: 'AE', name: 'United Arab Emirates', lang: 'en' },
  { id: 'GB', name: 'United Kingdom', lang: 'en' },
  { id: 'US', name: 'United States', lang: 'en' },
  { id: 'VN', name: 'Vietnam', lang: 'vi' },
];

/** Languages offered in the picker, by their own names. */
export const LANGUAGES: { id: string; name: string }[] = [
  { id: 'ar', name: 'العربية' },
  { id: 'cs', name: 'Čeština' },
  { id: 'da', name: 'Dansk' },
  { id: 'de', name: 'Deutsch' },
  { id: 'el', name: 'Ελληνικά' },
  { id: 'en', name: 'English' },
  { id: 'es', name: 'Español' },
  { id: 'fi', name: 'Suomi' },
  { id: 'fr', name: 'Français' },
  { id: 'he', name: 'עברית' },
  { id: 'hu', name: 'Magyar' },
  { id: 'id', name: 'Bahasa Indonesia' },
  { id: 'it', name: 'Italiano' },
  { id: 'ja', name: '日本語' },
  { id: 'ko', name: '한국어' },
  { id: 'nb', name: 'Norsk bokmål' },
  { id: 'nl', name: 'Nederlands' },
  { id: 'pl', name: 'Polski' },
  { id: 'pt', name: 'Português' },
  { id: 'ro', name: 'Română' },
  { id: 'sv', name: 'Svenska' },
  { id: 'sw', name: 'Kiswahili' },
  { id: 'th', name: 'ไทย' },
  { id: 'tr', name: 'Türkçe' },
  { id: 'uk', name: 'Українська' },
  { id: 'vi', name: 'Tiếng Việt' },
  { id: 'zh', name: '中文' },
];

const marketOf = (id: string) => MARKETS.find((m) => m.id === id);
const hasLanguage = (id: string) => LANGUAGES.some((l) => l.id === id);

export const isValidRegion = (value: unknown): value is Region =>
  !!value &&
  typeof (value as Region).market === 'string' &&
  typeof (value as Region).lang === 'string' &&
  !!marketOf((value as Region).market) &&
  hasLanguage((value as Region).lang);

/**
 * A starting region from the browser's languages ("en-KE" → Kenya, English).
 * The first locale that names a known market wins; a language-only locale
 * keeps the default market. Unknown languages fall back to the market's own.
 */
export const regionFromLocales = (locales: readonly string[]): Region => {
  for (const locale of locales) {
    const [langPart, ...rest] = locale.split(/[-_]/);
    const lang = langPart?.toLowerCase() ?? '';
    // "zh-Hant-TW": the market is the two-letter part.
    const market = marketOf(rest.find((p) => /^[a-z]{2}$/i.test(p))?.toUpperCase() ?? '');
    if (market) return { market: market.id, lang: hasLanguage(lang) ? lang : market.lang };
  }
  const lang = locales[0]?.split(/[-_]/)[0]?.toLowerCase() ?? '';
  return hasLanguage(lang) ? { market: DEFAULT_REGION.market, lang } : DEFAULT_REGION;
};

const STORAGE_KEY = 'danstore:region';

/** The region the visitor picked, if any. Storage can be unavailable (private mode). */
export const readSavedRegion = (): Region | null => {
  try {
    const parsed = JSON.parse(localStorage.getItem(STORAGE_KEY) ?? 'null');
    return isValidRegion(parsed) ? { market: parsed.market, lang: parsed.lang } : null;
  } catch {
    return null;
  }
};

export const saveRegion = (region: Region): void => {
  try {
    localStorage.setItem(STORAGE_KEY, JSON.stringify(region));
  } catch {
    // Not persisted; the choice still applies until the page is closed.
  }
};

export const marketName = (id: string): string => marketOf(id)?.name ?? id;
export const languageName = (id: string): string => LANGUAGES.find((l) => l.id === id)?.name ?? id;
