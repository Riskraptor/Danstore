import { describe, expect, it } from 'vitest';
import { absolute, buildCatalog, buildPicks, danstoreManifests, checkUrl, flathubIcon, sha256Of, versionOf, wingetManifestPath, type Release } from '../../scripts/catalog-lib.mjs';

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

  it("lists DanStore's Linux and macOS files from their own latest.json, at Windows' version only", () => {
    const everywhere = {
      site,
      apps: [
        {
          id: 'danstore',
          name: 'DanStore',
          danstoreRelease: true,
          installers: [
            { os: 'windows', arch: 'x64', type: 'exe' },
            { os: 'linux', arch: 'x64', type: 'deb', detect: { packageName: 'danstore' } },
            { os: 'linux', arch: 'arm64', type: 'appimage' },
            { os: 'macos', arch: 'arm64', type: 'dmg', detect: { appBundle: 'DanStore.app' } },
          ],
        },
      ],
    };
    const files = 'https://github.com/Riskraptor/Danstore/releases/download/desktop-v1.2.2';
    const linux = {
      version: '1.2.2',
      deb: { x64: { url: `${files}/DanStore-1.2.2-linux-x64.deb`, sha256: hash, size: 30 } },
      appimage: { arm64: { url: `${files}/DanStore-1.2.2-linux-arm64.AppImage`, sha256: hash, size: 40 } },
      tarball: { x64: { url: `${files}/DanStore-1.2.2-linux-x64.tar.gz`, sha256: hash, size: 45 } },
    };
    const macos = { version: '1.2.2', dmg: { arm64: { url: `${files}/DanStore-1.2.2-macos-arm64.dmg`, sha256: hash.toUpperCase(), size: 50 } } };

    const { catalogue, warnings } = buildCatalog(everywhere, {}, { windows: latest, linux, macos });
    expect(warnings).toEqual([]);
    expect(catalogue.apps[0].version).toBe('1.2.2');
    expect(catalogue.apps[0].installers).toEqual([
      { os: 'windows', arch: 'x64', type: 'exe', url: latest.setup.x64.url, sha256: hash, size: 16 },
      { os: 'linux', arch: 'x64', type: 'deb', url: linux.deb.x64.url, sha256: hash, size: 30, detect: { packageName: 'danstore' } },
      { os: 'linux', arch: 'arm64', type: 'appimage', url: linux.appimage.arm64.url, sha256: hash, size: 40 },
      { os: 'macos', arch: 'arm64', type: 'dmg', url: macos.dmg.arm64.url, sha256: hash, size: 50, detect: { appBundle: 'DanStore.app' } },
    ]);

    // A system still on another version, or with no latest.json yet, is left out, and the build says so.
    const behind = buildCatalog(everywhere, {}, { windows: latest, linux: { ...linux, version: '1.2.1' }, macos: null });
    expect(behind.catalogue.apps[0].installers.map((i) => i.os)).toEqual(['windows']);
    expect(behind.warnings).toEqual([
      'DanStore (linux x64 deb): linux latest.json is 1.2.1, not 1.2.2',
      'DanStore (linux arm64 appimage): linux latest.json is 1.2.1, not 1.2.2',
      'DanStore (macos arm64 dmg): no latest.json for macos',
    ]);

    // Windows' latest.json on its own still works as it did.
    expect(danstoreManifests(latest)).toEqual({ windows: latest, linux: null, macos: null });
    expect(buildCatalog(everywhere, {}, latest).catalogue.apps[0].installers.map((i) => i.os)).toEqual(['windows']);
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

// Hand-picked apps (Android Studio, VS Code, Microsoft 365…): only packages
// found in their source this release reach the catalogue.
describe('the hand-picked apps', () => {
  const picksSource = {
    categories: ['Developer tools', 'Office and notes'],
    picks: [
      { id: 'm365', name: 'Microsoft 365 apps', category: 'Office and notes', note: 'Sign in to use them.',
        packages: [{ os: 'windows', ref: 'winget:Microsoft.Office' }] },
      { id: 'android-studio', name: 'Android Studio', category: 'Developer tools',
        packages: [{ os: 'windows', ref: 'winget:Google.AndroidStudio' }, { os: 'linux', ref: 'flatpak:com.google.AndroidStudio' }, { os: 'macos', ref: 'homebrew:cask/android-studio' }] },
      { id: 'gone', name: 'Gone App', category: 'Developer tools', packages: [{ os: 'windows', ref: 'winget:Nobody.Gone' }] },
    ],
  };

  it('keeps only the packages found, in category order, with icons found for them', () => {
    const found = new Set(['winget:Microsoft.Office', 'winget:Google.AndroidStudio', 'flatpak:com.google.AndroidStudio']);
    const { picks, warnings } = buildPicks(picksSource, found, { 'android-studio': 'https://dl.flathub.org/icon.png' });
    expect(picks.map((p) => p.id)).toEqual(['android-studio', 'm365']);
    expect(picks[0].packages).toEqual([{ os: 'windows', ref: 'winget:Google.AndroidStudio' }, { os: 'linux', ref: 'flatpak:com.google.AndroidStudio' }]);
    expect(picks[0].icon).toBe('https://dl.flathub.org/icon.png');
    expect(picks[1].note).toBe('Sign in to use them.');
    expect(warnings).toEqual([
      "Android Studio: homebrew:cask/android-studio wasn't found",
      "Gone App: winget:Nobody.Gone wasn't found",
      'Gone App: left out, none of its packages were found',
    ]);
  });

  it('checks each package where its own source keeps it', () => {
    expect(wingetManifestPath('Microsoft.VisualStudioCode')).toBe('manifests/m/Microsoft/VisualStudioCode');
    expect(wingetManifestPath('Python.Python.3.13')).toBe('manifests/p/Python/Python/3/13');
    expect(checkUrl('winget:Notepad++.Notepad++')).toBe('https://api.github.com/repos/microsoft/winget-pkgs/contents/manifests/n/Notepad%2B%2B/Notepad%2B%2B');
    expect(checkUrl('homebrew:cask/visual-studio-code')).toBe('https://formulae.brew.sh/api/cask/visual-studio-code.json');
    expect(checkUrl('homebrew:git')).toBe('https://formulae.brew.sh/api/formula/git.json');
    expect(checkUrl('flatpak:org.videolan.VLC')).toBe('https://flathub.org/api/v2/appstream/org.videolan.VLC');
    expect(checkUrl('npm:typescript')).toBeNull();
  });

  it('takes an https icon from Flathub and nothing else', () => {
    expect(flathubIcon({ icon: 'https://dl.flathub.org/a.png' })).toBe('https://dl.flathub.org/a.png');
    expect(flathubIcon({ icons: [{ url: 'https://dl.flathub.org/b.png' }] })).toBe('https://dl.flathub.org/b.png');
    expect(flathubIcon({ icon: 'http://insecure.example/a.png' })).toBeUndefined();
    expect(flathubIcon(null)).toBeUndefined();
  });
});
