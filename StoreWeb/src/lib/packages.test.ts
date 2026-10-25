import { describe, expect, it } from 'vitest';
import type { Package } from '@/services/api';
import {
  annotatePackages,
  formatLocale,
  buildLinkList,
  buildPowerShellScript,
  compareVersions,
  describeWindowsVersion,
  formatBytes,
  recommendedKeys,
  runsOn,
  safeFileName,
  verifyCommand,
} from './packages';

const pkg = (over: Partial<Package>): Package => ({
  name: 'Microsoft.WindowsTerminal',
  type: 'msixbundle',
  architecture: 'neutral',
  version: '1.0.0.0',
  url: 'http://tlu.dl.delivery.mp.microsoft.com/filestreamingservice/files/x?P1=1&P2=a',
  ...over,
});

// The shape of the real Windows Terminal listing (versions abbreviated).
const TERMINAL = [
  pkg({ name: 'Microsoft.VCLibs.140.00.UWPDesktop', type: 'appx', architecture: 'arm', version: '14.0.33728.0', isFramework: true }),
  pkg({ name: 'Microsoft.VCLibs.140.00.UWPDesktop', type: 'appx', architecture: 'x86', version: '14.0.33728.0', isFramework: true }),
  pkg({ name: 'Microsoft.VCLibs.140.00.UWPDesktop', type: 'appx', architecture: 'x64', version: '14.0.33728.0', isFramework: true }),
  pkg({ name: 'Microsoft.VCLibs.140.00.UWPDesktop', type: 'appx', architecture: 'arm64', version: '14.0.33728.0', isFramework: true }),
  pkg({ version: '3001.24.10921.0', isBundle: true, bundledArchitectures: ['x64', 'x86', 'arm64'] }),
  pkg({ version: '3001.24.12741.0', isBundle: true, bundledArchitectures: ['x64', 'x86', 'arm64'] }),
  pkg({ version: '3001.12.10982.0', isBundle: true, bundledArchitectures: ['x64', 'x86', 'arm64'] }),
  pkg({ name: 'Microsoft.UI.Xaml.2.8', type: 'appx', architecture: 'x64', version: '8.2501.31001.0', isFramework: true }),
  pkg({ name: 'Microsoft.UI.Xaml.2.8', type: 'appx', architecture: 'arm64', version: '8.2501.31001.0', isFramework: true }),
  pkg({ name: 'Microsoft.UI.Xaml.2.8', type: 'appx', architecture: 'x86', version: '8.2501.31001.0', isFramework: true }),
];
const rows = annotatePackages({ packages: TERMINAL, mainPackageName: 'Microsoft.WindowsTerminal', source: 'windowsupdate' });

describe('compareVersions', () => {
  it('compares numerically, part by part', () => {
    expect(compareVersions('3001.24.12741.0', '3001.24.10921.0')).toBeGreaterThan(0);
    expect(compareVersions('10.0.0.0', '9.9.9.9')).toBeGreaterThan(0);
    expect(compareVersions('1.2', '1.2.0.0')).toBe(0);
    expect(compareVersions(undefined, '1.0')).toBeLessThan(0);
  });
});

describe('annotatePackages', () => {
  it('separates the app from its dependencies', () => {
    expect(rows.filter((r) => r.role === 'app')).toHaveLength(3);
    expect(rows.filter((r) => r.role === 'dependency')).toHaveLength(7);
  });

  it('marks only the newest version of each package as latest', () => {
    const latestApps = rows.filter((r) => r.role === 'app' && r.isLatest);
    expect(latestApps.map((r) => r.version)).toEqual(['3001.24.12741.0']);
    // Every architecture of a dependency is its own "latest".
    expect(rows.filter((r) => r.role === 'dependency' && r.isLatest)).toHaveLength(7);
  });

  it('treats every Win32 installer as the app', () => {
    const win32 = annotatePackages({
      packages: [pkg({ name: 'Visual Studio Code', type: 'exe', architecture: 'x64' })],
      mainPackageName: 'Visual Studio Code',
      source: 'storefront',
    });
    expect(win32[0].role).toBe('app');
  });

  it('lists the same installer once, naming each language it is offered in', () => {
    // VLC: one x64 installer listed for two languages, plus an arm64 one.
    const hash = '20ad191348684b470ddc4e05204316f3d8e39655f412b3e392a0eef97639daaf';
    const vlc = annotatePackages({
      packages: [
        pkg({ name: 'VLC', type: 'exe', architecture: 'x64', digestHex: hash, locale: 'en-um', scope: 'machine' }),
        pkg({ name: 'VLC', type: 'exe', architecture: 'x64', digestHex: hash, locale: 'en-gb', scope: 'machine' }),
        pkg({ name: 'VLC', type: 'exe', architecture: 'arm64', digestHex: 'f1fe', locale: 'en' }),
      ],
      mainPackageName: 'VLC',
      source: 'storefront',
    });
    expect(vlc.map((r) => [r.key, r.architecture, r.locales])).toEqual([
      ['0', 'x64', ['en-UM', 'en-GB']],
      ['2', 'arm64', ['en']],
    ]);
  });

  it('keeps files without a checksum apart', () => {
    const rowsWithout = annotatePackages({
      packages: [pkg({ name: 'A', type: 'exe', architecture: 'x64' }), pkg({ name: 'A', type: 'exe', architecture: 'x64' })],
      source: 'storefront',
    });
    expect(rowsWithout).toHaveLength(2);
  });
});

describe('formatLocale', () => {
  it('writes language tags the usual way', () => {
    expect(formatLocale('en-us')).toBe('en-US');
    expect(formatLocale('zh-hans-cn')).toBe('zh-Hans-CN');
    expect(formatLocale('EN')).toBe('en');
  });
});

describe('recommendedKeys', () => {
  const picked = (arch: 'x64' | 'arm64' | 'x86') =>
    rows.filter((r) => recommendedKeys(rows, arch).has(r.key)).map((r) => `${r.name}@${r.architecture}@${r.version}`);

  it('picks the newest app bundle and native dependencies on x64', () => {
    expect(picked('x64')).toEqual([
      'Microsoft.VCLibs.140.00.UWPDesktop@x64@14.0.33728.0',
      'Microsoft.WindowsTerminal@neutral@3001.24.12741.0',
      'Microsoft.UI.Xaml.2.8@x64@8.2501.31001.0',
    ]);
  });

  it('picks arm64 dependencies on ARM devices', () => {
    expect(picked('arm64')).toEqual([
      'Microsoft.VCLibs.140.00.UWPDesktop@arm64@14.0.33728.0',
      'Microsoft.WindowsTerminal@neutral@3001.24.12741.0',
      'Microsoft.UI.Xaml.2.8@arm64@8.2501.31001.0',
    ]);
  });

  it('recommends nothing when the device is unknown', () => {
    expect(recommendedKeys(rows, null).size).toBe(0);
  });

  it('prefers the native Win32 installer', () => {
    const win32 = annotatePackages({
      packages: [
        pkg({ name: 'Code', type: 'exe', architecture: 'x64', isBundle: false }),
        pkg({ name: 'Code', type: 'exe', architecture: 'arm64', isBundle: false }),
      ],
      mainPackageName: 'Code',
      source: 'storefront',
    });
    const keys = recommendedKeys(win32, 'arm64');
    expect(win32.filter((r) => keys.has(r.key)).map((r) => r.architecture)).toEqual(['arm64']);
  });
});

describe('runsOn', () => {
  it('knows which architectures each device can run', () => {
    expect(runsOn(pkg({ architecture: 'x86', isBundle: false }), 'x64')).toBe(true);
    expect(runsOn(pkg({ architecture: 'arm64', isBundle: false }), 'x64')).toBe(false);
    expect(runsOn(pkg({ architecture: 'x64', isBundle: false }), 'arm64')).toBe(true);
    expect(runsOn(pkg({ isBundle: true, bundledArchitectures: ['arm64'] }), 'x86')).toBe(false);
  });
});

describe('buildPowerShellScript', () => {
  const files = [
    pkg({ version: '3001.24.12741.0', fileName: "Terminal's_bundle.msixbundle", digestAlgorithm: 'SHA1', digestHex: 'abc123' }),
    pkg({ name: 'Microsoft.VCLibs', fileName: 'VCLibs_x64.appx', isFramework: true, digestAlgorithm: 'SHA1', digestHex: 'def456' }),
  ];

  it('downloads every file under its real name and verifies it', () => {
    const script = buildPowerShellScript(files, { productName: 'Windows Terminal', generatedAt: new Date('2026-10-13T00:00:00Z') });
    expect(script).toContain("Name = 'Terminal''s_bundle.msixbundle'");
    expect(script).toContain("Algorithm = 'SHA1'; Hash = 'abc123'");
    expect(script).toContain('Get-FileHash -Algorithm $file.Algorithm');
    expect(script).toContain("Join-Path (Get-Location) 'Windows Terminal'");
    expect(script).not.toContain('Add-AppxPackage');
    // Dependencies come first so installing in order works.
    expect(script.indexOf('VCLibs_x64.appx')).toBeLessThan(script.indexOf('bundle.msixbundle'));
  });

  it('adds install steps on request', () => {
    expect(buildPowerShellScript(files, { productName: 'X', install: true })).toContain('Add-AppxPackage -Path $path');
  });

  it('never claims a hash it cannot verify', () => {
    const script = buildPowerShellScript([pkg({ fileName: 'a.appx', digestHex: 'abc', digestAlgorithm: null })], { productName: 'X' });
    expect(script).toContain("Algorithm = ''; Hash = ''");
  });
});

describe('small helpers', () => {
  it('formats sizes', () => {
    expect(formatBytes(6050794)).toBe('5.8 MB');
    expect(formatBytes(22314574)).toBe('21.3 MB');
    expect(formatBytes(512)).toBe('512 B');
    expect(formatBytes(0)).toBe('–');
    expect(formatBytes(undefined)).toBe('–');
  });

  it('names Windows releases', () => {
    expect(describeWindowsVersion('10.0.19041.0')).toBe('Windows 10 2004 or later');
    expect(describeWindowsVersion('10.0.22000.0')).toBe('Windows 11 or later');
    expect(describeWindowsVersion('10.0.10042.0')).toBe('Windows 10 or later');
    expect(describeWindowsVersion('6.3.0.0')).toBeNull();
    expect(describeWindowsVersion(null)).toBeNull();
  });

  it('sanitises file names for Windows', () => {
    expect(safeFileName('a<b>:c"d/e\\f|g?h*i')).toBe('a_b__c_d_e_f_g_h_i');
    expect(safeFileName('App [Beta]')).toBe('App _Beta_');
    expect(safeFileName('name. ')).toBe('name');
    expect(safeFileName('')).toBe('package');
  });

  it('lists links and verification commands', () => {
    expect(buildLinkList([pkg({ url: 'u1' }), pkg({ url: '' }), pkg({ url: 'u2' })])).toBe('u1\nu2');
    expect(verifyCommand(pkg({ fileName: 'a.appx', digestHex: 'ff', digestAlgorithm: 'SHA1' }))).toBe(
      "(Get-FileHash -Algorithm SHA1 -LiteralPath 'a.appx').Hash -eq 'ff'"
    );
    expect(verifyCommand(pkg({ digestHex: 'ff', digestAlgorithm: 'MD5' }))).toBeNull();
  });
});
