import { describe, expect, it } from 'vitest';
import { absolute, buildCatalog, sha256Of, versionOf, type Release } from '../../scripts/catalog-lib.mjs';

// DanStore's catalogue of the maker's apps: every file it lists must have an
// https link, a size and a SHA-256, because DanStore runs nothing else.

const hash = 'a'.repeat(64);
const site = 'https://danstore.kavangi.co.ke';

const source = {
  site,
  apps: [
    {
      id: 'dannify',
      name: 'Dannify',
      icon: '/catalog/icons/dannify.png',
      github: 'Riskraptor/Dannify',
      installers: [
        { os: 'windows', arch: 'x64', type: 'exe', asset: '^Dannify-Setup-[0-9.]+\\.exe$', silentArgs: ['--quiet'], detect: { displayName: 'Dannify' } },
        { os: 'linux', arch: 'x64', type: 'deb', asset: '^linux-dannify_[0-9.]+_amd64\\.deb$' },
      ],
    },
    {
      id: 'danstore',
      name: 'DanStore',
      danstoreRelease: true,
      screenshots: ['/screenshots/windows/home-dark.webp'],
      installers: [{ os: 'windows', arch: 'x64', type: 'exe', silentArgs: ['/VERYSILENT'] }],
    },
  ],
};

const dannify: Release = {
  tag_name: 'v5.3.0',
  html_url: 'https://github.com/Riskraptor/Dannify/releases/tag/v5.3.0',
  body: 'What is new',
  assets: [
    { name: 'Dannify-Setup-5.3.0.exe', browser_download_url: 'https://github.com/x/Dannify-Setup-5.3.0.exe', size: 100, digest: `sha256:${hash}` },
    { name: 'Dannify-Setup-5.3.0.exe.dsig', browser_download_url: 'https://github.com/x/sig', size: 1, digest: `sha256:${hash}` },
    { name: 'linux-dannify_5.3.0_amd64.deb', browser_download_url: 'https://github.com/x/d.deb', size: 50, digest: `sha256:${hash}` },
  ],
};

const latest = { version: '1.2.2', notes: 'DanStore 1.2.2', setup: { x64: { url: `${site}/downloads/windows/DanStore-1.2.2-x64-setup.exe`, sha256: hash.toUpperCase(), size: 16 } } };

describe('the app catalogue', () => {
  it('lists each app with its newest version and the files for every computer', () => {
    const { catalogue, warnings } = buildCatalog(source, { 'Riskraptor/Dannify': dannify }, latest, new Date('2026-12-16T00:00:00Z'));
    expect(warnings).toEqual([]);
    expect(catalogue.kind).toBe('danstore-catalog');
    const [app, danstore] = catalogue.apps;
    expect(app.version).toBe('5.3.0');
    expect(app.icon).toBe(`${site}/catalog/icons/dannify.png`);
    expect(app.installers).toEqual([
      { os: 'windows', arch: 'x64', type: 'exe', url: 'https://github.com/x/Dannify-Setup-5.3.0.exe', sha256: hash, size: 100, silentArgs: ['--quiet'], detect: { displayName: 'Dannify' } },
      { os: 'linux', arch: 'x64', type: 'deb', url: 'https://github.com/x/d.deb', sha256: hash, size: 50 },
    ]);
    expect(app.releaseNotesUrl).toBe(dannify.html_url);
    expect(danstore.version).toBe('1.2.2');
    expect(danstore.installers[0].sha256).toBe(hash);
    expect(danstore.screenshots).toEqual([`${site}/screenshots/windows/home-dark.webp`]);
  });

  it('leaves out a file GitHub gives no SHA-256 for, and says so', () => {
    const noHash = { ...dannify, assets: dannify.assets.map((a) => (a.name.endsWith('.deb') ? { ...a, digest: null } : a)) };
    const { catalogue, warnings } = buildCatalog(source, { 'Riskraptor/Dannify': noHash }, latest);
    expect(catalogue.apps[0].installers.map((i) => i.type)).toEqual(['exe']);
    expect(warnings).toEqual(['Dannify (linux x64 deb): linux-dannify_5.3.0_amd64.deb has no SHA-256 from GitHub']);
  });

  it('stops when an app would have nothing to install', () => {
    const empty = { ...dannify, assets: [] };
    expect(() => buildCatalog(source, { 'Riskraptor/Dannify': empty }, latest)).toThrow(/Dannify: nothing to install/);
  });

  it('never lists a file that is not https', () => {
    const plain = { ...dannify, assets: dannify.assets.map((a) => ({ ...a, browser_download_url: a.browser_download_url.replace('https:', 'http:') })) };
    expect(() => buildCatalog(source, { 'Riskraptor/Dannify': plain }, latest)).toThrow(/nothing to install/);
  });

  it('stops when a release is missing', () => {
    expect(() => buildCatalog(source, {}, latest)).toThrow(/no release found for Riskraptor\/Dannify/);
  });

  it('reads versions, hashes and links the way GitHub and the site write them', () => {
    expect(versionOf('v2.4.4')).toBe('2.4.4');
    expect(versionOf('v2027.1.0')).toBe('2027.1.0');
    expect(sha256Of({ digest: `sha256:${hash.toUpperCase()}` })).toBe(hash);
    expect(sha256Of({ digest: 'md5:abc' })).toBeNull();
    expect(absolute('/x.png', `${site}/`)).toBe(`${site}/x.png`);
    expect(absolute('https://raw.githubusercontent.com/a.webp', site)).toBe('https://raw.githubusercontent.com/a.webp');
  });
});
