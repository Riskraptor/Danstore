import { describe, expect, it } from 'vitest';
import { appFacts, danstoreLink, feedbackPath, formatCount, formatDate, formatSize } from './appFacts';

const whatsapp = {
  found: true,
  productId: '9NKSQGP7F2NH',
  title: 'WhatsApp',
  developer: 'WhatsApp Inc.',
  publisher: 'WhatsApp Inc.',
  productKind: 'Application',
  rating: 4.4,
  ratingCount: 2570894,
  category: 'Social',
  price: { amount: 0, currency: 'USD' },
  displayPrice: 'Free',
  releaseDate: '2019-03-13T00:00:00.0000000Z',
  lastUpdated: '2026-12-02T10:00:00Z',
  downloadSize: 220200960,
  architectures: ['x64', 'arm64'],
  capabilities: ['runFullTrust', 'internetClient', 'Microsoft.storeFilter.core.notSupported_8wekyb3d8bbwe'],
  minWindowsVersion: '10.0.19041.0',
  currentPackage: '5319275A.WhatsAppDesktop_2.2646.104.0_x64__cv1g1gvanyjgm',
  packageFamilyName: '5319275A.WhatsAppDesktop_cv1g1gvanyjgm',
  wuCategoryId: 'a6f4a5c4-1111-2222-3333-444455556666',
  websiteUrl: 'https://www.whatsapp.com/',
  privacyUrl: 'https://www.whatsapp.com/legal/privacy-policy',
};

describe('appFacts', () => {
  it('says what the listing gives, in plain words', () => {
    const facts = appFacts(whatsapp);
    expect(facts.name).toBe('WhatsApp');
    expect(facts.publisher).toBe('WhatsApp Inc.');
    expect(facts.rating).toEqual({ value: '4.4', count: '2.6M ratings' });
    expect(facts.details).toEqual(['Social', 'Free', '210 MB']);
    expect(facts.info).toEqual([
      { label: 'Published by', value: 'WhatsApp Inc.' },
      { label: 'Release date', value: '13 Mar 2019' },
      { label: 'Last updated', value: '2 Dec 2026' },
      { label: 'Approximate size', value: '210 MB' },
      { label: 'Category', value: 'Social' },
      { label: 'Works on', value: 'Windows 10 2004 or later' },
      { label: 'Processors', value: 'x64, arm64' },
      { label: 'Version', value: '2.2646.104.0' },
    ]);
    expect(facts.links).toEqual([
      { label: 'Website', url: 'https://www.whatsapp.com/' },
      { label: 'Privacy policy', url: 'https://www.whatsapp.com/legal/privacy-policy' },
    ]);
    expect(facts.permissions).toEqual(['Full trust (classic desktop app)', 'Internet access']);
    expect(facts.identifiers).toEqual([
      { label: 'Package family name', value: '5319275A.WhatsAppDesktop_cv1g1gvanyjgm' },
      { label: 'Windows Update category ID', value: 'a6f4a5c4-1111-2222-3333-444455556666' },
    ]);
  });

  it('leaves out what the listing doesn’t give, never "undefined" or "N/A"', () => {
    const facts = appFacts({ found: true, productId: '9NKSQGP7F2NH', rating: 0, ratingCount: 0, releaseDate: '0001-01-01T00:00:00Z', downloadSize: 0 });
    expect(facts.name).toBe('9NKSQGP7F2NH');
    expect(facts.publisher).toBeNull();
    expect(facts.rating).toBeNull();
    expect(facts.details).toEqual([]);
    expect(facts.info).toEqual([]);
    expect(facts.links).toEqual([]);
    expect(facts.permissions).toEqual([]);
    expect(facts.identifiers).toEqual([]);
    expect(JSON.stringify(facts)).not.toMatch(/undefined|N\/A|null"/);
  });

  it('names the developer only when it isn’t the publisher, and a Win32 app’s installer', () => {
    const facts = appFacts({ ...whatsapp, developer: 'Meta', isWin32: true, alternateIds: [{ type: 'LegacyWindowsStoreProductId', value: 'abc' }] });
    expect(facts.info.map((r) => r.label)).toEqual([
      'Published by',
      'Developed by',
      'Release date',
      'Last updated',
      'Approximate size',
      'Category',
      'Works on',
      'Processors',
      'Version',
      'Installs with',
    ]);
    expect(facts.info.find((r) => r.label === 'Installs with')?.value).toBe('The publisher’s own installer');
    expect(facts.identifiers.at(-1)).toEqual({ label: 'Legacy Windows Store Product ID', value: 'abc' });
  });

  it('a single rating is one rating', () => {
    expect(appFacts({ productId: '9NKSQGP7F2NH', rating: 5, ratingCount: 1 }).rating).toEqual({ value: '5.0', count: '1 rating' });
    expect(appFacts({ productId: '9NKSQGP7F2NH', rating: 3.25 }).rating).toEqual({ value: '3.3', count: null });
  });
});

describe('formatting', () => {
  it('writes dates, sizes and counts the same way on the server and in the browser', () => {
    expect(formatDate('2026-12-02T23:30:00Z')).toBe('2 Dec 2026');
    expect(formatDate('0001-01-01T00:00:00Z')).toBeNull();
    expect(formatDate('soon')).toBeNull();
    expect(formatSize(1536)).toBe('1.5 KB');
    expect(formatSize(220200960)).toBe('210 MB');
    expect(formatSize(0)).toBeNull();
    expect(formatCount(51000)).toBe('51K');
    expect(formatCount(950)).toBe('950');
  });

  it('links to DanStore and to the report form with the app’s ID and name', () => {
    expect(danstoreLink('9nksqgp7f2nh')).toBe('danstore://app/9NKSQGP7F2NH');
    expect(feedbackPath({ productId: '9NKSQGP7F2NH', title: 'WhatsApp & Co' })).toBe('/feedback?type=app&id=9NKSQGP7F2NH&name=WhatsApp%20%26%20Co');
  });
});
