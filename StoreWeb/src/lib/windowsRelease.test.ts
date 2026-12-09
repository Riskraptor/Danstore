import { describe, expect, it } from 'vitest';
import {
  downloadChoices,
  formatDownloadSize,
  formatReleaseDate,
  parseWindowsRelease,
  primaryArch,
  type WindowsRelease,
} from './windowsRelease';

const BASE = 'https://danstore.kavangi.co.ke/downloads/windows';
const SHA = 'a'.repeat(64);

// The manifest as CI writes it.
const MANIFEST = {
  version: '1.0.0',
  released: '2026-12-08T00:00:00Z',
  notes: 'First release.',
  setup: {
    x64: { url: `${BASE}/DanStore-1.0.0-x64-setup.exe`, sha256: SHA, size: 23456789 },
    arm64: { url: `${BASE}/DanStore-1.0.0-arm64-setup.exe`, sha256: 'B'.repeat(64), size: 22345678 },
  },
  portable: {
    x64: { url: `${BASE}/DanStore-1.0.0-x64-portable.zip`, sha256: 'c'.repeat(64), size: 30000000 },
    arm64: { url: `${BASE}/DanStore-1.0.0-arm64-portable.zip`, sha256: 'd'.repeat(64), size: 29000000 },
  },
};

const parsed = (json: unknown): WindowsRelease => {
  const release = parseWindowsRelease(json);
  if (!release) throw new Error('expected a release');
  return release;
};

describe('parseWindowsRelease', () => {
  it('reads a full manifest', () => {
    const release = parsed(MANIFEST);
    expect(release.version).toBe('1.0.0');
    expect(release.released).toBe('2026-12-08T00:00:00.000Z');
    expect(release.notes).toBe('First release.');
    expect(release.setup.x64).toEqual({
      kind: 'setup',
      arch: 'x64',
      url: `${BASE}/DanStore-1.0.0-x64-setup.exe`,
      fileName: 'DanStore-1.0.0-x64-setup.exe',
      sha256: SHA,
      size: 23456789,
    });
    expect(release.setup.arm64?.sha256).toBe('b'.repeat(64));
    expect(release.portable.arm64?.fileName).toBe('DanStore-1.0.0-arm64-portable.zip');
  });

  it('ignores the case of keys', () => {
    const release = parsed({
      Version: '1.2.0',
      RELEASED: '2027-01-02T00:00:00Z',
      Setup: { X64: { URL: `${BASE}/a.exe`, SHA256: SHA, Size: 10 } },
      Portable: { ARM64: { Url: `${BASE}/b.zip` } },
    });
    expect(release.version).toBe('1.2.0');
    expect(release.setup.x64).toMatchObject({ url: `${BASE}/a.exe`, sha256: SHA, size: 10 });
    expect(release.portable.arm64?.url).toBe(`${BASE}/b.zip`);
  });

  it('accepts a release without an ARM64 setup, portable files or notes', () => {
    const release = parsed({ version: '1.0.0', released: '2026-12-08T00:00:00Z', setup: { x64: MANIFEST.setup.x64 } });
    expect(release.setup.arm64).toBeUndefined();
    expect(release.portable).toEqual({ x64: undefined, arm64: undefined });
    expect(release.notes).toBeUndefined();
  });

  it('offers nothing without a version or an x64 setup', () => {
    expect(parseWindowsRelease(null)).toBeNull();
    expect(parseWindowsRelease('<!doctype html>')).toBeNull();
    expect(parseWindowsRelease([])).toBeNull();
    expect(parseWindowsRelease({})).toBeNull();
    expect(parseWindowsRelease({ ...MANIFEST, version: '' })).toBeNull();
    expect(parseWindowsRelease({ ...MANIFEST, version: 'latest<script>' })).toBeNull();
    expect(parseWindowsRelease({ ...MANIFEST, version: 1 })).toBeNull();
    expect(parseWindowsRelease({ ...MANIFEST, setup: { arm64: MANIFEST.setup.arm64 } })).toBeNull();
    expect(parseWindowsRelease({ ...MANIFEST, setup: { x64: { sha256: SHA } } })).toBeNull();
  });

  it('refuses download links that leave the site or could run script', () => {
    const withUrl = (url: string) => parseWindowsRelease({ version: '1.0.0', setup: { x64: { url } } });
    expect(withUrl('javascript:alert(1)')).toBeNull();
    expect(withUrl('data:application/octet-stream;base64,AAAA')).toBeNull();
    expect(withUrl('http://danstore.kavangi.co.ke/downloads/windows/a.exe')).toBeNull();
    expect(withUrl('https://example.com/DanStore-setup.exe')).toBeNull();
    expect(withUrl('https://danstore.kavangi.co.ke.example.com/a.exe')).toBeNull();
    expect(withUrl('https://user:pass@danstore.kavangi.co.ke/a.exe')).toBeNull();
    expect(withUrl('//example.com/a.exe')).toBeNull();
    // A path on the site itself is fine.
    expect(withUrl('/downloads/windows/DanStore-1.0.0-x64-setup.exe')?.setup.x64.fileName).toBe('DanStore-1.0.0-x64-setup.exe');
    // An unsafe optional file is dropped; the rest of the release stays.
    const release = parsed({ ...MANIFEST, portable: { x64: { url: 'https://example.com/a.zip' }, arm64: MANIFEST.portable.arm64 } });
    expect(release.portable.x64).toBeUndefined();
    expect(release.portable.arm64).toBeDefined();
  });

  it('drops a malformed checksum, size or date instead of showing it', () => {
    const release = parsed({
      version: 'v1.0.1',
      released: 'soon',
      setup: { x64: { url: `${BASE}/a.exe`, sha256: 'not-a-hash', size: -5 } },
    });
    expect(release.version).toBe('1.0.1');
    expect(release.released).toBeUndefined();
    expect(release.setup.x64.sha256).toBeUndefined();
    expect(release.setup.x64.size).toBeUndefined();
    expect(parsed({ ...MANIFEST, setup: { x64: { ...MANIFEST.setup.x64, size: '1024' } } }).setup.x64.size).toBe(1024);
  });
});

describe('primaryArch', () => {
  const full = parsed(MANIFEST);
  const x64Only = parsed({ version: '1.0.0', setup: { x64: MANIFEST.setup.x64 } });

  it('offers ARM64 only to ARM64 PCs, and only when there is an ARM64 setup', () => {
    expect(primaryArch(full, 'arm64')).toBe('arm64');
    expect(primaryArch(x64Only, 'arm64')).toBe('x64');
  });

  it('defaults to x64', () => {
    expect(primaryArch(full, 'x64')).toBe('x64');
    expect(primaryArch(full, 'x86')).toBe('x64');
    expect(primaryArch(full, null)).toBe('x64');
  });
});

describe('downloadChoices', () => {
  const full = parsed(MANIFEST);

  it('puts the primary architecture first everywhere', () => {
    const x64 = downloadChoices(full, 'x64');
    expect(x64.primary.fileName).toBe('DanStore-1.0.0-x64-setup.exe');
    expect(x64.otherSetup?.fileName).toBe('DanStore-1.0.0-arm64-setup.exe');
    expect(x64.portable.map((f) => f.arch)).toEqual(['x64', 'arm64']);
    expect(x64.checksums.map((f) => f.fileName)).toEqual([
      'DanStore-1.0.0-x64-setup.exe',
      'DanStore-1.0.0-arm64-setup.exe',
      'DanStore-1.0.0-x64-portable.zip',
      'DanStore-1.0.0-arm64-portable.zip',
    ]);

    const arm = downloadChoices(full, 'arm64');
    expect(arm.primary.arch).toBe('arm64');
    expect(arm.otherSetup?.arch).toBe('x64');
    expect(arm.portable.map((f) => f.arch)).toEqual(['arm64', 'x64']);
  });

  it('copes with a release that has only the x64 setup', () => {
    const choices = downloadChoices(parsed({ version: '1.0.0', setup: { x64: { url: `${BASE}/a.exe` } } }), 'arm64');
    expect(choices.primary.arch).toBe('x64');
    expect(choices.otherSetup).toBeUndefined();
    expect(choices.portable).toEqual([]);
    expect(choices.checksums).toEqual([]);
  });
});

describe('formatting', () => {
  it('formats download sizes', () => {
    expect(formatDownloadSize(23456789)).toBe('22.4 MB');
    expect(formatDownloadSize(30000000)).toBe('28.6 MB');
    expect(formatDownloadSize(1536)).toBe('1.5 KB');
    expect(formatDownloadSize(0)).toBeUndefined();
    expect(formatDownloadSize(undefined)).toBeUndefined();
  });

  it('formats release dates as the UTC day', () => {
    expect(formatReleaseDate('2026-12-08T00:00:00.000Z')).toBe('8 December 2026');
    expect(formatReleaseDate('2026-12-08T23:30:00.000Z')).toBe('8 December 2026');
    expect(formatReleaseDate(undefined)).toBeUndefined();
    expect(formatReleaseDate('nonsense')).toBeUndefined();
  });
});
