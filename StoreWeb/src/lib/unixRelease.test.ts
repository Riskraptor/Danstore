import { describe, expect, it } from 'vitest';
import { checksumCommand, checksumFiles, filesOf, installCommand, parseUnixRelease, shellArg, unixManifestPath, type UnixRelease } from './unixRelease';

const FILES = 'https://github.com/Riskraptor/Danstore/releases/download/desktop-v1.4.0';
const SHA = 'a'.repeat(64);

// The manifests as release-manifest.sh writes them.
const LINUX = {
  version: '1.4.0',
  released: '2026-12-20T10:00:00Z',
  notes: 'DanStore for Linux and macOS.',
  appimage: {
    x64: { url: `${FILES}/DanStore-1.4.0-linux-x64.AppImage`, sha256: SHA, size: 42000000 },
    arm64: { url: `${FILES}/DanStore-1.4.0-linux-arm64.AppImage`, sha256: SHA, size: 41000000 },
  },
  deb: {
    x64: { url: `${FILES}/DanStore-1.4.0-linux-x64.deb`, sha256: 'B'.repeat(64), size: 30000000 },
    arm64: { url: `${FILES}/DanStore-1.4.0-linux-arm64.deb`, sha256: SHA, size: 29000000 },
  },
  tarball: { x64: { url: `${FILES}/DanStore-1.4.0-linux-x64.tar.gz`, sha256: SHA, size: 40000000 } },
};

const MACOS = {
  version: '1.4.0',
  dmg: {
    arm64: { url: `${FILES}/DanStore-1.4.0-macos-arm64.dmg`, sha256: SHA, size: 35000000 },
    x64: { url: `${FILES}/DanStore-1.4.0-macos-x64.dmg`, sha256: SHA, size: 36000000 },
  },
  zip: { arm64: { url: `${FILES}/DanStore-1.4.0-macos-arm64.zip`, sha256: SHA, size: 34000000 } },
};

const parsed = (system: 'linux' | 'macos', json: unknown): UnixRelease => {
  const release = parseUnixRelease(system, json);
  if (!release) throw new Error('expected a release');
  return release;
};

describe('parseUnixRelease', () => {
  it('reads the Linux manifest, every kind and processor', () => {
    const release = parsed('linux', LINUX);
    expect(unixManifestPath('linux')).toBe('/downloads/linux/latest.json');
    expect(release.version).toBe('1.4.0');
    expect(release.released).toBe('2026-12-20T10:00:00.000Z');
    expect(filesOf(release, 'deb').map((f) => f.fileName)).toEqual(['DanStore-1.4.0-linux-x64.deb', 'DanStore-1.4.0-linux-arm64.deb']);
    expect(filesOf(release, 'deb')[0].sha256).toBe('b'.repeat(64));
    expect(filesOf(release, 'tarball')).toHaveLength(1);
    expect(checksumFiles(release)).toHaveLength(5);
  });

  it('lists Apple silicon first on macOS, and leaves the update .zip out of the checksums', () => {
    const release = parsed('macos', MACOS);
    expect(filesOf(release, 'dmg').map((f) => f.arch)).toEqual(['arm64', 'x64']);
    expect(filesOf(release, 'zip')).toHaveLength(1);
    expect(checksumFiles(release).map((f) => f.kind)).toEqual(['dmg', 'dmg']);
  });

  it('refuses links anywhere but the site and DanStore’s own GitHub releases', () => {
    const elsewhere = (url: string) => parseUnixRelease('macos', { version: '1.4.0', dmg: { arm64: { url, sha256: SHA, size: 1 } } });
    expect(elsewhere('https://danstore.kavangi.co.ke/downloads/macos/DanStore.dmg')).not.toBeNull();
    expect(elsewhere('http://github.com/Riskraptor/Danstore/releases/download/v/DanStore.dmg')).toBeNull();
    expect(elsewhere('https://github.com/someone/else/releases/download/v/DanStore.dmg')).toBeNull();
    expect(elsewhere('https://github.com/Riskraptor/Danstore/archive/main.zip')).toBeNull();
    expect(elsewhere('https://github.com.evil.example/Riskraptor/Danstore/releases/download/v/x.dmg')).toBeNull();
    expect(elsewhere('https://user:pw@github.com/Riskraptor/Danstore/releases/download/v/x.dmg')).toBeNull();
    expect(elsewhere('javascript:alert(1)')).toBeNull();
  });

  it('means "no release yet" without a version or a file people download', () => {
    expect(parseUnixRelease('linux', null)).toBeNull();
    expect(parseUnixRelease('linux', { ...LINUX, version: 'soon' })).toBeNull();
    expect(parseUnixRelease('linux', { version: '1.4.0', tarball: LINUX.tarball })).toBeNull();
    expect(parseUnixRelease('macos', { version: '1.4.0', zip: MACOS.zip })).toBeNull();
    // A bad checksum or size is dropped, not shown.
    const odd = parsed('linux', { version: '1.4.0', deb: { x64: { url: LINUX.deb.x64.url, sha256: 'xyz', size: -1 } } });
    expect(filesOf(odd, 'deb')[0]).toMatchObject({ sha256: undefined, size: undefined });
    expect(checksumFiles(odd)).toEqual([]);
  });
});

describe('the commands the page shows', () => {
  it('installs a .deb with apt and runs an AppImage after marking it runnable', () => {
    const release = parsed('linux', LINUX);
    expect(installCommand(filesOf(release, 'deb')[0])).toEqual(['sudo apt install ./DanStore-1.4.0-linux-x64.deb']);
    expect(installCommand(filesOf(release, 'appimage')[1])).toEqual(['chmod +x DanStore-1.4.0-linux-arm64.AppImage', './DanStore-1.4.0-linux-arm64.AppImage']);
  });

  it('checks a file with each system’s own tool, quoting odd names', () => {
    expect(checksumCommand('linux', 'DanStore-1.4.0-linux-x64.deb')).toBe('sha256sum DanStore-1.4.0-linux-x64.deb');
    expect(checksumCommand('macos', 'DanStore-1.4.0-macos-arm64.dmg')).toBe('shasum -a 256 DanStore-1.4.0-macos-arm64.dmg');
    expect(shellArg("DanStore (1)'s.deb")).toBe(`'DanStore (1)'\\''s.deb'`);
  });
});
