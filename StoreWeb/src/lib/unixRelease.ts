import { SITE } from './site';

/**
 * DanStore's Linux and macOS release manifests, which CI publishes at
 * /downloads/linux/latest.json and /downloads/macos/latest.json, signed like
 * Windows' (desktop/scripts/release-manifest.sh writes them):
 *
 *   Linux: { "version", "released", "notes",
 *            "appimage": { "x64": { "url", "sha256", "size" }, "arm64": … },
 *            "deb": { … }, "tarball": { … } }
 *   macOS: { "version", "released", "notes", "dmg": { "arm64": …, "x64": … }, "zip": { … } }
 *
 * The files themselves are on DanStore's GitHub release for the version. As
 * with Windows, a missing or malformed manifest means "no release yet", and
 * a link anywhere else is refused rather than turned into a button.
 */
export type UnixSystem = 'linux' | 'macos';
export type UnixArch = 'x64' | 'arm64';
export type LinuxKind = 'appimage' | 'deb' | 'tarball';
export type MacKind = 'dmg' | 'zip';
export type UnixKind = LinuxKind | MacKind;

export const unixManifestPath = (system: UnixSystem): string => `/downloads/${system}/latest.json`;

export interface UnixFile {
  kind: UnixKind;
  arch: UnixArch;
  url: string;
  /** The file's name, from the end of its URL. */
  fileName: string;
  /** Lower-case hex SHA-256, when the manifest gives a well-formed one. */
  sha256?: string;
  /** Bytes, when known. */
  size?: number;
}

export interface UnixRelease {
  system: UnixSystem;
  version: string;
  /** ISO timestamp, when the manifest gives a valid date. */
  released?: string;
  /** Every file, grouped by kind, x64 then arm64 (macOS: arm64 then x64). */
  files: Partial<Record<UnixKind, Partial<Record<UnixArch, UnixFile>>>>;
}

const KINDS: Record<UnixSystem, UnixKind[]> = { linux: ['deb', 'appimage', 'tarball'], macos: ['dmg', 'zip'] };
const ARCHES: Record<UnixSystem, UnixArch[]> = { linux: ['x64', 'arm64'], macos: ['arm64', 'x64'] };

/** The one GitHub folder DanStore's own release files come from. */
const RELEASE_FILES = 'https://github.com/Riskraptor/Danstore/releases/download/';
const SITE_HOST = new URL(SITE.url).hostname;

const VERSION_RE = /^\d+(\.\d+){0,3}$/;
const SHA256_RE = /^[0-9a-f]{64}$/i;

type Json = Record<string, unknown>;
const isObject = (value: unknown): value is Json => typeof value === 'object' && value !== null && !Array.isArray(value);
const lowerKeys = (value: unknown): Json | null => {
  if (!isObject(value)) return null;
  const out: Json = {};
  for (const [key, v] of Object.entries(value)) out[key.toLowerCase()] = v;
  return out;
};

/** https on this site, or a file on DanStore's own GitHub releases; nothing else. */
const safeUrl = (value: unknown): string | null => {
  if (typeof value !== 'string') return null;
  try {
    const url = new URL(value.trim());
    if (url.protocol !== 'https:' || url.username || url.password || url.port) return null;
    if (url.hostname.toLowerCase() === SITE_HOST && url.pathname.startsWith('/downloads/')) return url.href;
    return url.href.startsWith(RELEASE_FILES) ? url.href : null;
  } catch {
    return null;
  }
};

const fileNameOf = (url: string): string => {
  const last = url.split(/[?#]/)[0].split('/').pop() ?? '';
  try {
    return decodeURIComponent(last) || 'download';
  } catch {
    return last || 'download';
  }
};

const parseSize = (value: unknown): number | undefined =>
  typeof value === 'number' && Number.isFinite(value) && value > 0 ? Math.round(value) : undefined;

const parseFile = (value: unknown, kind: UnixKind, arch: UnixArch): UnixFile | undefined => {
  const entry = lowerKeys(value);
  const url = entry && safeUrl(entry.url);
  if (!entry || !url) return undefined;
  const sha = typeof entry.sha256 === 'string' ? entry.sha256.trim() : '';
  return {
    kind,
    arch,
    url,
    fileName: fileNameOf(url),
    sha256: SHA256_RE.test(sha) ? sha.toLowerCase() : undefined,
    size: parseSize(entry.size),
  };
};

/**
 * Reads a Linux or macOS manifest. Null (no release to offer) when it has no
 * usable version or no file people download (a .deb or AppImage on Linux, a
 * .dmg on macOS); bad entries are dropped one by one.
 */
export const parseUnixRelease = (system: UnixSystem, json: unknown): UnixRelease | null => {
  const root = lowerKeys(json);
  if (!root) return null;
  const version = typeof root.version === 'string' ? root.version.trim() : '';
  if (!VERSION_RE.test(version)) return null;

  const files: UnixRelease['files'] = {};
  for (const kind of KINDS[system]) {
    const list = lowerKeys(root[kind]);
    if (!list) continue;
    for (const arch of ARCHES[system]) {
      const file = parseFile(list[arch], kind, arch);
      if (file) files[kind] = { ...files[kind], [arch]: file };
    }
  }
  const offered = system === 'linux' ? !!(files.deb || files.appimage) : !!files.dmg;
  if (!offered) return null;

  const releasedMs = typeof root.released === 'string' ? Date.parse(root.released) : NaN;
  return { system, version, released: Number.isNaN(releasedMs) ? undefined : new Date(releasedMs).toISOString(), files };
};

/** A release's files of one kind, in the order the page lists them. */
export const filesOf = (release: UnixRelease, kind: UnixKind): UnixFile[] =>
  ARCHES[release.system].map((arch) => release.files[kind]?.[arch]).filter((f): f is UnixFile => !!f);

/** The files people download and check (not the macOS .zip, which is for updates). */
export const checksumFiles = (release: UnixRelease): UnixFile[] =>
  (release.system === 'linux' ? (['deb', 'appimage', 'tarball'] as const) : (['dmg'] as const))
    .flatMap((kind) => filesOf(release, kind))
    .filter((f) => !!f.sha256);

/** A file name as a shell argument: bare when it's plain, else in single quotes. */
export const shellArg = (name: string): string => (/^[\w.+-]+$/.test(name) ? name : `'${name.replace(/'/g, `'\\''`)}'`);

/** The commands each file's install step shows. */
export const installCommand = (file: UnixFile): string[] => {
  switch (file.kind) {
    case 'deb':
      return [`sudo apt install ./${shellArg(file.fileName)}`];
    case 'appimage':
      return [`chmod +x ${shellArg(file.fileName)}`, `./${shellArg(file.fileName)}`];
    case 'tarball':
      return [`tar -xzf ${shellArg(file.fileName)}`];
    default:
      return [];
  }
};

/** The command that prints a file's SHA-256 on that system. */
export const checksumCommand = (system: UnixSystem, fileName: string): string =>
  system === 'linux' ? `sha256sum ${shellArg(fileName)}` : `shasum -a 256 ${shellArg(fileName)}`;

/** How each processor is named on each system. */
export const unixArchLabel = (system: UnixSystem, arch: UnixArch): string =>
  system === 'macos' ? (arch === 'arm64' ? 'Apple silicon (M1 or newer)' : 'Intel') : arch === 'x64' ? 'x64 (Intel or AMD)' : 'ARM64';
