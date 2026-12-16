// Types for catalog-lib.mjs, so the site's TypeScript tests can use it.

export interface ReleaseAsset {
  name: string;
  browser_download_url: string;
  size: number;
  digest?: string | null;
}

export interface Release {
  tag_name: string;
  html_url?: string;
  body?: string;
  assets: ReleaseAsset[];
}

export interface CatalogInstaller {
  os: string;
  arch: string;
  type: string;
  url: string;
  sha256: string;
  size: number;
  silentArgs?: string[];
  detect?: { displayName?: string; packageName?: string; appBundle?: string };
}

export interface CatalogApp {
  id: string;
  name: string;
  publisher?: string;
  summary?: string;
  description?: string;
  icon?: string;
  homepage?: string;
  license?: string;
  version: string;
  releaseNotes?: string;
  releaseNotesUrl?: string;
  screenshots: string[];
  categories: string[];
  installers: CatalogInstaller[];
}

export interface CatalogPick {
  id: string;
  name: string;
  publisher?: string;
  summary?: string;
  category: string;
  icon?: string;
  homepage?: string;
  note?: string;
  packages: { os: string; ref: string }[];
}

export interface Catalogue {
  kind: 'danstore-catalog';
  version: 1;
  generated: string;
  apps: CatalogApp[];
  picks?: CatalogPick[];
}

export function versionOf(tag: unknown): string;
export function sha256Of(asset: { digest?: string | null } | null | undefined): string | null;
export function absolute(url: string | undefined, site: string): string | undefined;
/** DanStore's own signed latest.json for each system it ships on. */
export interface DanStoreManifests {
  windows: unknown;
  linux: unknown;
  macos: unknown;
}

export function danstoreManifests(latest: unknown): DanStoreManifests;
export function buildCatalog(
  source: unknown,
  releases: Record<string, Release>,
  danstoreLatest: unknown,
  now?: Date,
): { catalogue: Catalogue; warnings: string[] };
export function wingetManifestPath(id: string): string;
export function checkUrl(ref: string): string | null;
export function flathubIcon(appstream: unknown): string | undefined;
export function buildPicks(
  source: { categories?: string[]; picks: { id: string; name: string; publisher?: string; summary?: string; category: string; icon?: string; homepage?: string; note?: string; packages: { os: string; ref: string }[] }[] },
  found: Set<string>,
  icons?: Record<string, string>,
): { picks: CatalogPick[]; warnings: string[] };
