// Builds DanStore's app catalogue (public/catalog/apps.json) from
// catalog/apps.source.json and each app's newest release. Pure: the release
// job (build-catalog.mjs) fetches the releases and signs the result.
//
// DanStore installs only files the catalogue names with an https link, a
// size and a SHA-256, so an installer without all three is left out, and an
// app left with no installers stops the build rather than ship a hole.

const SHA256 = /^[0-9a-f]{64}$/;

/** "v5.3.0" → "5.3.0". */
export function versionOf(tag) {
  return String(tag ?? '').replace(/^v/i, '').trim();
}

/** GitHub writes an asset's hash as "sha256:<hex>". */
export function sha256Of(asset) {
  const digest = String(asset?.digest ?? '');
  const hex = digest.startsWith('sha256:') ? digest.slice(7).toLowerCase() : '';
  return SHA256.test(hex) ? hex : null;
}

/** A link on the site ("/catalog/icons/x.png") made absolute; others kept as they are. */
export function absolute(url, site) {
  if (!url) return undefined;
  return url.startsWith('/') ? site.replace(/\/$/, '') + url : url;
}

/** One installer from a GitHub release asset, or a reason it can't be used. */
function fromAsset(rule, assets) {
  const pattern = new RegExp(rule.asset);
  const asset = assets.find((a) => pattern.test(a.name));
  if (!asset) return { problem: `no file matches ${rule.asset}` };
  const sha256 = sha256Of(asset);
  if (!sha256) return { problem: `${asset.name} has no SHA-256 from GitHub` };
  return { installer: { url: asset.browser_download_url, sha256, size: asset.size } };
}

/**
 * DanStore's own signed latest.json for each system. Takes { windows, linux,
 * macos } or, as before Linux and macOS, Windows' latest.json on its own.
 */
export function danstoreManifests(latest) {
  if (latest && typeof latest === 'object' && !('setup' in latest) && ('windows' in latest || 'linux' in latest || 'macos' in latest)) {
    return { windows: latest.windows ?? null, linux: latest.linux ?? null, macos: latest.macos ?? null };
  }
  return { windows: latest ?? null, linux: null, macos: null };
}

/** Where each kind of DanStore file is listed in its system's latest.json. */
const DANSTORE_LISTS = { 'windows/exe': 'setup', 'linux/deb': 'deb', 'linux/appimage': 'appimage', 'macos/dmg': 'dmg' };

/**
 * One installer from DanStore's own signed latest.json. Every system's file
 * must be the same version as Windows', so the catalogue never mixes them.
 */
function fromDanStore(rule, manifests) {
  const list = DANSTORE_LISTS[`${rule.os}/${rule.type}`];
  if (!list) return { problem: `DanStore has no ${rule.os} ${rule.type} file` };
  const latest = manifests[rule.os];
  if (!latest) return { problem: `no latest.json for ${rule.os}` };
  const version = versionOf(manifests.windows?.version);
  if (rule.os !== 'windows' && versionOf(latest.version) !== version) {
    return { problem: `${rule.os} latest.json is ${versionOf(latest.version) || 'no version'}, not ${version}` };
  }
  const file = latest[list]?.[rule.arch];
  const what = list === 'setup' ? `${rule.arch} setup` : `${rule.arch} ${rule.type}`;
  if (!file) return { problem: `latest.json has no ${what}` };
  const sha256 = String(file.sha256 ?? '').toLowerCase();
  if (!SHA256.test(sha256)) return { problem: `the ${what} has no SHA-256` };
  return { installer: { url: file.url, sha256, size: file.size } };
}

function isUsable(installer) {
  return /^https:\/\//.test(installer.url ?? '') && SHA256.test(installer.sha256) && Number(installer.size) > 0;
}

/**
 * The catalogue. `releases` maps "owner/repo" to its latest GitHub release;
 * `danstoreLatest` is DanStore's latest.json for each system ({ windows,
 * linux, macos }, see danstoreManifests). Returns { catalogue, warnings };
 * throws when an app ends up with nothing to install.
 */
export function buildCatalog(source, releases, danstoreLatest, now = new Date()) {
  const warnings = [];
  const danstore = danstoreManifests(danstoreLatest);
  const apps = source.apps.map((app) => {
    const release = app.github ? releases[app.github] : null;
    if (app.github && !release) throw new Error(`${app.name}: no release found for ${app.github}`);
    const version = app.danstoreRelease ? versionOf(danstore.windows?.version) : versionOf(release?.tag_name);
    const installers = [];
    for (const rule of app.installers) {
      const { installer, problem } = app.danstoreRelease ? fromDanStore(rule, danstore) : fromAsset(rule, release.assets ?? []);
      if (problem || !isUsable(installer)) {
        warnings.push(`${app.name} (${rule.os} ${rule.arch} ${rule.type}): ${problem ?? 'not https, or no size'}`);
        continue;
      }
      installers.push({
        os: rule.os,
        arch: rule.arch,
        type: rule.type,
        ...installer,
        ...(rule.silentArgs ? { silentArgs: rule.silentArgs } : {}),
        ...(rule.detect ? { detect: rule.detect } : {}),
      });
    }
    if (installers.length === 0) throw new Error(`${app.name}: nothing to install (${warnings.filter((w) => w.startsWith(app.name)).join('; ')})`);
    const notes = app.danstoreRelease ? danstore.windows?.notes : release?.body;
    return {
      id: app.id,
      name: app.name,
      publisher: app.publisher,
      summary: app.summary,
      description: app.description,
      icon: absolute(app.icon, source.site),
      homepage: app.homepage,
      ...(app.license ? { license: app.license } : {}),
      version,
      ...(notes ? { releaseNotes: String(notes).trim().slice(0, 2000) } : {}),
      ...(release?.html_url ? { releaseNotesUrl: release.html_url } : {}),
      screenshots: (app.screenshots ?? []).map((s) => absolute(s, source.site)),
      categories: app.categories ?? [],
      installers,
    };
  });
  return {
    catalogue: { kind: 'danstore-catalog', version: 1, generated: now.toISOString(), apps },
    warnings,
  };
}

// ── Hand-picked apps ────────────────────────────────────────────────────

/** "Microsoft.VisualStudioCode" → "manifests/m/Microsoft/VisualStudioCode", its folder in microsoft/winget-pkgs. */
export function wingetManifestPath(id) {
  return `manifests/${id[0].toLowerCase()}/${id.split('.').join('/')}`;
}

/** Where the release job checks that a package exists, or null for a source it can't check. */
export function checkUrl(ref) {
  const colon = ref.indexOf(':');
  const source = ref.slice(0, colon);
  const id = ref.slice(colon + 1);
  switch (source) {
    case 'winget':
      return `https://api.github.com/repos/microsoft/winget-pkgs/contents/${wingetManifestPath(id).split('/').map(encodeURIComponent).join('/')}`;
    case 'homebrew':
      return id.startsWith('cask/')
        ? `https://formulae.brew.sh/api/cask/${encodeURIComponent(id.slice(5))}.json`
        : `https://formulae.brew.sh/api/formula/${encodeURIComponent(id)}.json`;
    case 'flatpak':
      return `https://flathub.org/api/v2/appstream/${encodeURIComponent(id)}`;
    default:
      return null;
  }
}

/** The icon Flathub lists for an app (its appstream answer), if any. */
export function flathubIcon(appstream) {
  const icon = appstream?.icon ?? appstream?.icons?.find((i) => i?.url)?.url;
  return typeof icon === 'string' && icon.startsWith('https://') ? icon : undefined;
}

/**
 * The picks for the catalogue: each keeps only the packages the release job
 * found (`found` holds their refs), and a pick with none left is dropped.
 * `icons` maps a pick's id to an icon found for it. Ordered by category.
 */
export function buildPicks(source, found, icons = {}) {
  const warnings = [];
  const order = source.categories ?? [];
  const picks = [];
  for (const pick of source.picks) {
    for (const p of pick.packages) if (!found.has(p.ref)) warnings.push(`${pick.name}: ${p.ref} wasn't found`);
    const packages = pick.packages.filter((p) => found.has(p.ref)).map((p) => ({ os: p.os, ref: p.ref }));
    if (packages.length === 0) {
      warnings.push(`${pick.name}: left out, none of its packages were found`);
      continue;
    }
    const icon = pick.icon ?? icons[pick.id];
    picks.push({
      id: pick.id,
      name: pick.name,
      ...(pick.publisher ? { publisher: pick.publisher } : {}),
      ...(pick.summary ? { summary: pick.summary } : {}),
      category: pick.category,
      ...(icon ? { icon } : {}),
      ...(pick.homepage ? { homepage: pick.homepage } : {}),
      ...(pick.note ? { note: pick.note } : {}),
      packages,
    });
  }
  const rank = (p) => (order.indexOf(p.category) < 0 ? order.length : order.indexOf(p.category));
  picks.sort((a, b) => rank(a) - rank(b));
  return { picks, warnings };
}
