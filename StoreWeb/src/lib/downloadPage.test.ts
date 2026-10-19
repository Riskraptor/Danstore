import { describe, expect, it } from 'vitest';
import { downloadPageUrl, isLinkExpired, readDownloadRequest } from './downloadPage';

// A signed Windows Update link: the signature must survive untouched.
const signed =
  'http://tlu.dl.delivery.mp.microsoft.com/filestreamingservice/files/d8e5a058?P1=1792421988&P2=404&P3=2&P4=a%2Bb/c%3D%3D+x';

describe('download page address', () => {
  it('carries the signed link byte for byte', () => {
    const page = downloadPageUrl({ url: signed, name: 'Microsoft.UI.Xaml.2.8.appx', size: 4624500 });
    expect(page.startsWith('/download.html?')).toBe(true);
    const request = readDownloadRequest(page.slice(page.indexOf('?')));
    expect(request).toEqual({ url: signed, name: 'Microsoft.UI.Xaml.2.8.appx', size: 4624500 });
  });

  it('leaves out what it does not know', () => {
    const page = downloadPageUrl({ url: signed });
    expect(page).not.toContain('&n=');
    expect(page).not.toContain('&s=');
    expect(readDownloadRequest(page.slice(page.indexOf('?')))).toEqual({ url: signed, name: undefined, size: undefined });
  });

  it('only opens Microsoft download links', () => {
    expect(readDownloadRequest('?u=javascript%3Aalert(1)')).toBeNull();
    expect(readDownloadRequest('?u=https%3A%2F%2Fevil.example%2Fsetup.exe')).toBeNull();
    expect(readDownloadRequest('?u=https%3A%2F%2Ftlu.dl.delivery.mp.microsoft.com.evil.example%2Fx')).toBeNull();
    expect(readDownloadRequest('?n=setup.exe')).toBeNull();
    expect(readDownloadRequest('')).toBeNull();
  });

  it('ignores a size that is not a positive number', () => {
    expect(readDownloadRequest(`?u=${encodeURIComponent(signed)}&s=-5`)?.size).toBeUndefined();
    expect(readDownloadRequest(`?u=${encodeURIComponent(signed)}&s=lots`)?.size).toBeUndefined();
  });
});

describe('isLinkExpired', () => {
  const at = Date.UTC(2026, 9, 19, 12, 0, 0);
  it('reads the expiry Windows Update links carry in P1', () => {
    expect(isLinkExpired(signed, at)).toBe(false);
    expect(isLinkExpired(signed, 1792421988 * 1000)).toBe(true);
  });

  it('does not judge links without an expiry', () => {
    expect(isLinkExpired('https://cdn.storeedgefd.dsx.mp.microsoft.com/x/installer.exe', at)).toBe(false);
    expect(isLinkExpired('not a url', at)).toBe(false);
  });
});
