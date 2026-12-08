import { formatBytes, type ClientArch } from './packages';
import { SITE } from './site';

/**
 * The DanStore for Windows release manifest, which CI publishes next to the
 * downloads at /downloads/windows/latest.json:
 *
 *   { "version": "1.0.0", "released": "2026-12-08T00:00:00Z", "notes": "…",
 *     "setup":    { "x64": { "url", "sha256", "size" }, "arm64": { … } },
 *     "portable": { "x64": { … }, "arm64": { … } } }
 *
 * Keys are case-insensitive. setup.arm64, portable and notes are optional.
 * Until the first release ships the file doesn't exist, so everything here
 * treats a missing or malformed manifest as "no release yet" rather than
 * guessing.
 */
export const RELEASE_MANIFEST_PATH = '/downloads/windows/latest.json';

export type WindowsArch = 'x64' | 'arm64';
export type ReleaseKind = 'setup' | 'portable';

export interface ReleaseFile {
  kind: ReleaseKind;
  arch: WindowsArch;
  url: string;
  /** The file's name, from the end of its URL. */
  fileName: string;
  /** Lower-case hex SHA-256, when the manifest gives a well-formed one. */
  sha256?: string;
  /** Bytes, when known. */
  size?: number;
}

export interface WindowsRelease {
  version: string;
  /** ISO timestamp, when the manifest gives a valid date. */
  released?: string;
  notes?: string;
  setup: { x64: ReleaseFile; arm64?: ReleaseFile };
  portable: { x64?: ReleaseFile; arm64?: ReleaseFile };
}

/**
 * Hosts a download button may point at. Downloads live on the site itself, so
 * anything else in the manifest (a typo, a tampered file) is refused rather
 * than turned into a button that serves someone else's binary.
 */
const DOWNLOAD_HOSTS = [new URL(SITE.url).hostname];

const VERSION_RE = /^\d+(\.\d+){0,3}(-[0-9A-Za-z.-]+)?(\+[0-9A-Za-z.-]+)?$/;
const SHA256_RE = /^[0-9a-f]{64}$/i;
const MAX_NOTES = 2000;

type Json = Record<string, unknown>;

const isObject = (value: unknown): value is Json => typeof value === 'object' && value !== null && !Array.isArray(value);

/** The object with its own keys lower-cased (one level), or null. */
const lowerKeys = (value: unknown): Json | null => {
  if (!isObject(value)) return null;
  const out: Json = {};
  for (const [key, v] of Object.entries(value)) out[key.toLowerCase()] = v;
  return out;
};

/** A download URL the site may link to: https on an allowed host, or a path on this site. */
const safeDownloadUrl = (value: unknown): string | null => {
  if (typeof value !== 'string') return null;
  const raw = value.trim();
  if (!raw) return null;
  // Root-relative paths stay on the site; "//host" would not.
  if (raw.startsWith('/') && !raw.startsWith('//') && !raw.includes('\\')) return raw;
  try {
    const url = new URL(raw);
    if (url.protocol !== 'https:' || url.username || url.password) return null;
    return DOWNLOAD_HOSTS.includes(url.hostname.toLowerCase()) ? url.href : null;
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

const parseSize = (value: unknown): number | undefined => {
  const n = typeof value === 'string' && value.trim() ? Number(value) : value;
  return typeof n === 'number' && Number.isFinite(n) && n > 0 ? Math.round(n) : undefined;
};

const parseFile = (value: unknown, kind: ReleaseKind, arch: WindowsArch): ReleaseFile | undefined => {
  const entry = lowerKeys(value);
  const url = entry && safeDownloadUrl(entry.url);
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
 * Reads the manifest. Returns null (no release to offer) when it isn't an
 * object, has no usable version, or has no x64 setup; the other files, the
 * date and the notes are dropped one by one when they are missing or invalid.
 */
export const parseWindowsRelease = (json: unknown): WindowsRelease | null => {
  const root = lowerKeys(json);
  if (!root) return null;

  const version = typeof root.version === 'string' ? root.version.trim().replace(/^v/i, '') : '';
  if (!VERSION_RE.test(version) || version.length > 40) return null;

  const setup = lowerKeys(root.setup);
  const portable = lowerKeys(root.portable);
  const setupX64 = setup ? parseFile(setup.x64, 'setup', 'x64') : undefined;
  if (!setupX64) return null;

  const releasedRaw = typeof root.released === 'string' ? root.released.trim() : '';
  const releasedMs = releasedRaw ? Date.parse(releasedRaw) : NaN;
  const notes = typeof root.notes === 'string' ? root.notes.trim().slice(0, MAX_NOTES) : '';

  return {
    version,
    released: Number.isNaN(releasedMs) ? undefined : new Date(releasedMs).toISOString(),
    notes: notes || undefined,
    setup: { x64: setupX64, arm64: setup ? parseFile(setup.arm64, 'setup', 'arm64') : undefined },
    portable: {
      x64: portable ? parseFile(portable.x64, 'portable', 'x64') : undefined,
      arm64: portable ? parseFile(portable.arm64, 'portable', 'arm64') : undefined,
    },
  };
};

/**
 * The setup to offer first: ARM64 when the visitor's browser reports an ARM64
 * Windows PC and the release has an ARM64 setup, x64 otherwise (including
 * when the browser doesn't say).
 */
export const primaryArch = (release: WindowsRelease, detected: ClientArch | null): WindowsArch =>
  detected === 'arm64' && release.setup.arm64 ? 'arm64' : 'x64';

export interface DownloadChoices {
  primary: ReleaseFile;
  /** The setup for the other architecture, if the release has one. */
  otherSetup?: ReleaseFile;
  /** Portable .zip files, the primary architecture first. */
  portable: ReleaseFile[];
  /** Every file with a checksum, in the order above. */
  checksums: ReleaseFile[];
}

/** Everything the download box shows, in the order it shows it. */
export const downloadChoices = (release: WindowsRelease, arch: WindowsArch): DownloadChoices => {
  const primary = release.setup[arch] ?? release.setup.x64;
  const other: WindowsArch = primary.arch === 'x64' ? 'arm64' : 'x64';
  const otherSetup = release.setup[other];
  const portable = [release.portable[primary.arch], release.portable[other]].filter((f): f is ReleaseFile => !!f);
  const checksums = [primary, otherSetup, ...portable].filter((f): f is ReleaseFile => !!f?.sha256);
  return { primary, otherSetup, portable, checksums };
};

/** "23456789" → "22.4 MB"; undefined when the size isn't known. */
export const formatDownloadSize = (bytes?: number): string | undefined => (bytes && bytes > 0 ? formatBytes(bytes) : undefined);

/** "2026-12-08T00:00:00Z" → "8 December 2026" (the UTC date, as the site writes dates). */
export const formatReleaseDate = (iso?: string): string | undefined => {
  if (!iso) return undefined;
  const date = new Date(iso);
  if (Number.isNaN(date.getTime())) return undefined;
  return date.toLocaleDateString('en-GB', { day: 'numeric', month: 'long', year: 'numeric', timeZone: 'UTC' });
};

/** "x64" / "arm64" as people read them. */
export const archLabel = (arch: WindowsArch): string => (arch === 'x64' ? 'x64' : 'ARM64');
