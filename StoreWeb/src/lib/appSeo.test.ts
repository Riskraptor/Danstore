import { describe, expect, it } from 'vitest';
import { PRODUCT_ID_RE, appCategory, appDescription, appJsonLd, appPath, appTitle, clip, descriptionText, httpsUrl, wingetCommand } from './appSeo';

const terminal = {
  found: true,
  productId: '9N0DX20HK701',
  title: 'Windows Terminal',
  shortDescription: 'The new Windows Terminal.',
  description: 'The Windows Terminal is a modern, fast, efficient, powerful, and productive terminal application.',
  developer: 'Microsoft Corporation',
  publisher: 'Microsoft Corporation',
  category: 'Developer tools',
  productKind: 'Application',
  rating: 4.7,
  ratingCount: 12000,
  // As the catalogue returns it.
  logoImage: 'http://store-images.s-microsoft.com/image/apps.1.logo',
  price: { amount: 0, currency: 'USD' },
  currentPackage: 'Microsoft.WindowsTerminal_1.21.2361.0_neutral_~_8wekyb3d8bbwe',
  releaseDate: '2019-06-21T00:00:00Z',
  lastUpdated: '0001-01-01T00:00:00Z',
};

describe('app page metadata', () => {
  it('recognises both kinds of Store product ID', () => {
    expect(PRODUCT_ID_RE.test('9N0DX20HK701')).toBe(true);
    expect(PRODUCT_ID_RE.test('xp9khm4bk9fz7q')).toBe(true);
    expect(PRODUCT_ID_RE.test('CFQ7TTC0K5BF')).toBe(true);
    expect(PRODUCT_ID_RE.test('cfq7ttc0k5bf')).toBe(true);
    expect(PRODUCT_ID_RE.test('CFQ7TTC0K5BFX')).toBe(false);
    expect(PRODUCT_ID_RE.test('9N0DX20HK70')).toBe(false);
    expect(PRODUCT_ID_RE.test('../etc/passwd')).toBe(false);
  });

  it('builds canonical paths and the winget command from upper-case IDs', () => {
    expect(appPath('xp9khm4bk9fz7q')).toBe('/product/XP9KHM4BK9FZ7Q');
    expect(wingetCommand('9n0dx20hk701')).toBe('winget install --id 9N0DX20HK701 --source msstore');
  });

  it('upgrades catalogue image URLs to https and rejects other schemes', () => {
    expect(httpsUrl('//store-images.s-microsoft.com/image/x')).toBe('https://store-images.s-microsoft.com/image/x');
    expect(httpsUrl('http://store-images.s-microsoft.com/image/x')).toBe('https://store-images.s-microsoft.com/image/x');
    expect(httpsUrl('javascript:alert(1)')).toBeUndefined();
    expect(httpsUrl('data:image/png;base64,AAAA')).toBeUndefined();
  });

  it('clips at a word boundary', () => {
    expect(clip('one two three four five six', 20)).toBe('one two three four…');
    // Never cut back so far that most of the text is lost.
    expect(clip('a abcdefghijklmnopqrstuvwxyz', 12)).toBe('a abcdefghi…');
    expect(clip('  short\n text ', 50)).toBe('short text');
    expect(clip(undefined, 10)).toBe('');
  });

  it('maps Store categories to schema.org application categories', () => {
    expect(appCategory(terminal)).toBe('DeveloperApplication');
    expect(appCategory({ productKind: 'Game', category: 'Action & adventure' })).toBe('GameApplication');
    expect(appCategory({ category: 'Multimedia design' })).toBe('DesignApplication');
    expect(appCategory({ category: 'Something new' })).toBe('UtilitiesApplication');
  });

  it("uses the app's own summary, or a factual fallback", () => {
    expect(appTitle(terminal)).toBe('Windows Terminal for Windows: packages, installer & Product ID');
    expect(appDescription(terminal)).toBe('The new Windows Terminal.');
    expect(appDescription({ productId: '9N0DX20HK701', title: 'X', publisher: 'Acme' })).toMatch(/^X by Acme on the Microsoft Store/);
  });

  it('describes the app without third-party ratings or unknown fields', () => {
    const [app, breadcrumbs] = appJsonLd(terminal) as Record<string, unknown>[];
    expect(app['@type']).toBe('SoftwareApplication');
    expect(app.url).toBe('https://danstore.kavangi.co.ke/product/9N0DX20HK701');
    expect(app.operatingSystem).toBe('Windows');
    expect(app.softwareVersion).toBe('1.21.2361.0');
    expect(app.datePublished).toBe('2019-06-21');
    expect(app).not.toHaveProperty('dateModified'); // 0001-01-01 means unknown
    expect(app).not.toHaveProperty('aggregateRating');
    expect(app.image).toBe('https://store-images.s-microsoft.com/image/apps.1.logo');
    expect(app.offers).toEqual({ '@type': 'Offer', price: 0, priceCurrency: 'USD' });
    expect((breadcrumbs.itemListElement as unknown[]).length).toBe(2);
  });
});

describe('descriptionText', () => {
  it('keeps paragraphs and drops divider lines', () => {
    const text = 'No subscription fees*.\r\n\r\nPrivate messaging\r\n\r\n------------\r\n\r\nFeedback: Settings > Help';
    expect(descriptionText(text, 4000)).toBe('No subscription fees*.\n\nPrivate messaging\n\nFeedback: Settings > Help');
  });

  it('caps the length', () => {
    expect(descriptionText('abcdef', 4)).toBe('abc…');
  });
});
