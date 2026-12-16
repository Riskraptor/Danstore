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

/** One installer from DanStore's own signed latest.json (setup files by processor). */
function fromDanStore(rule, latest) {
  const file = latest?.setup?.[rule.arch];
  if (!file) return { problem: `latest.json has no ${rule.arch} setup` };
  const sha256 = String(file.sha256 ?? '').toLowerCase();
  if (!SHA256.test(sha256)) return { problem: `the ${rule.arch} setup has no SHA-256` };
  return { installer: { url: file.url, sha256, size: file.size } };
}

function isUsable(installer) {
  return /^https:\/\//.test(installer.url ?? '') && SHA256.test(installer.sha256) && Number(installer.size) > 0;
}

/**
 * The catalogue. `releases` maps "owner/repo" to its latest GitHub release;
 * `danstoreLatest` is DanStore's latest.json. Returns { catalogue, warnings };
 * throws when an app ends up with nothing to install.
 */
export function buildCatalog(source, releases, danstoreLatest, now = new Date()) {
  const warnings = [];
  const apps = source.apps.map((app) => {
    const release = app.github ? releases[app.github] : null;
    if (app.github && !release) throw new Error(`${app.name}: no release found for ${app.github}`);
    const version = app.danstoreRelease ? versionOf(danstoreLatest?.version) : versionOf(release?.tag_name);
    const installers = [];
    for (const rule of app.installers) {
      const { installer, problem } = app.danstoreRelease ? fromDanStore(rule, danstoreLatest) : fromAsset(rule, release.assets ?? []);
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
    const notes = app.danstoreRelease ? danstoreLatest?.notes : release?.body;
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
