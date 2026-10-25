import type { Package, PackagesResponse } from '@/services/api';

/** CPU architectures a Windows device can report. */
export type ClientArch = 'x64' | 'arm64' | 'x86';

/** A package plus the facts the UI derives from the whole listing. */
export interface PackageRow extends Package {
  /** Stable key: position in the response (names, URLs and versions can repeat). */
  key: string;
  /** "app" for the product itself, "dependency" for everything it needs. */
  role: 'app' | 'dependency';
  /** Newest version among packages with the same name, architecture and form. */
  isLatest: boolean;
  /**
   * Languages this file is listed for, e.g. ["en-US", "en-GB"]. Publishers
   * often list the very same installer once per language; those rows are
   * merged into one.
   */
  locales: string[];
}

/** "en-us" → "en-US", "zh-hans-cn" → "zh-Hans-CN": how language tags are usually written. */
export const formatLocale = (tag: string): string =>
  tag
    .split('-')
    .map((part, i) =>
      i === 0 ? part.toLowerCase() : part.length === 4 ? part[0].toUpperCase() + part.slice(1).toLowerCase() : part.toUpperCase(),
    )
    .join('-');

const digestOf = (p: Package) => (p.digestHex || p.digest || '').toLowerCase();

/**
 * Compares dotted version strings numerically ("10.0.2" > "9.9.9"). Missing
 * or non-numeric parts count as 0, so malformed input sorts first instead of
 * throwing.
 */
export const compareVersions = (a?: string | null, b?: string | null): number => {
  const pa = (a ?? '').split('.').map((p) => Number.parseInt(p, 10) || 0);
  const pb = (b ?? '').split('.').map((p) => Number.parseInt(p, 10) || 0);
  for (let i = 0; i < Math.max(pa.length, pb.length); i++) {
    const diff = (pa[i] ?? 0) - (pb[i] ?? 0);
    if (diff !== 0) return diff;
  }
  return 0;
};

const groupKey = (p: Package) =>
  `${p.name.toLowerCase()}|${(p.architecture || 'neutral').toLowerCase()}|${p.isBundle ? 'bundle' : 'single'}`;

/**
 * Annotates every package with its role and whether it is the newest of its
 * kind. Microsoft lists several historical versions of the app and of each
 * dependency; "latest" lets the UI hide the stale ones by default.
 */
export const annotatePackages = (response: Pick<PackagesResponse, 'packages' | 'mainPackageName' | 'source'>): PackageRow[] => {
  const newest = new Map<string, string>();
  for (const p of response.packages) {
    const key = groupKey(p);
    const current = newest.get(key);
    if (current === undefined || compareVersions(p.version, current) > 0) newest.set(key, p.version ?? '');
  }
  const main = response.mainPackageName?.toLowerCase();

  // The same file (same package, version and checksum) listed again for
  // another language becomes one row naming every language.
  const rows: PackageRow[] = [];
  const byFile = new Map<string, PackageRow>();
  response.packages.forEach((p, index) => {
    const digest = digestOf(p);
    const fileKey = digest
      ? [digest, p.name.toLowerCase(), p.version ?? '', (p.architecture || 'neutral').toLowerCase(), p.type.toLowerCase()].join('|')
      : null;
    const locale = p.locale ? formatLocale(p.locale) : null;
    const same = fileKey ? byFile.get(fileKey) : undefined;
    if (same) {
      if (locale && !same.locales.includes(locale)) same.locales.push(locale);
      return;
    }
    const row: PackageRow = {
      ...p,
      key: String(index),
      // Win32 listings only contain the app's own installers.
      role: response.source === 'storefront' || (main ? p.name.toLowerCase() === main : !p.isFramework) ? 'app' : 'dependency',
      isLatest: compareVersions(p.version, newest.get(groupKey(p))) === 0,
      locales: locale ? [locale] : [],
    };
    if (fileKey) byFile.set(fileKey, row);
    rows.push(row);
  });
  return rows;
};

/** Architectures each device can run natively or through emulation, best first. */
const RUNNABLE: Record<ClientArch, string[]> = {
  x64: ['x64', 'x86'],
  // Windows on ARM runs arm64 natively, and x64/x86 apps under emulation.
  arm64: ['arm64', 'x64', 'x86', 'arm'],
  x86: ['x86'],
};

/** Whether a package can be installed on a device of the given architecture. */
export const runsOn = (p: Package, arch: ClientArch): boolean => {
  const pkgArch = (p.architecture || 'neutral').toLowerCase();
  if (p.isBundle && p.bundledArchitectures && p.bundledArchitectures.length > 0) {
    return p.bundledArchitectures.some((a) => RUNNABLE[arch].includes(a.toLowerCase()));
  }
  return pkgArch === 'neutral' || RUNNABLE[arch].includes(pkgArch);
};

const archRank = (p: Package, arch: ClientArch): number => {
  if (p.isBundle) return 0; // a bundle installs its best-matching package itself
  const pkgArch = (p.architecture || 'neutral').toLowerCase();
  if (pkgArch === 'neutral') return 1;
  const index = RUNNABLE[arch].indexOf(pkgArch);
  return index === -1 ? 99 : index;
};

/**
 * The smallest set of files that installs the app on this device: the newest
 * app package that runs here (bundles preferred), plus the newest build of
 * each dependency in the device's native architecture. Frameworks must match
 * the device, which is why an x64 PC gets the x64 VCLibs, not x86 or ARM.
 */
export const recommendedKeys = (rows: PackageRow[], arch: ClientArch | null): Set<string> => {
  const picked = new Set<string>();
  if (!arch) return picked;

  const best = (candidates: PackageRow[]) =>
    [...candidates].sort((a, b) => compareVersions(b.version, a.version) || archRank(a, arch) - archRank(b, arch))[0];

  const apps = rows.filter((r) => r.role === 'app' && runsOn(r, arch));
  // Microsoft's own installers are a single file per architecture: take the
  // native one when it exists.
  const native = apps.filter((r) => (r.architecture || '').toLowerCase() === arch || r.isBundle);
  const app = best(native.length > 0 ? native : apps);
  if (app) picked.add(app.key);

  const byName = new Map<string, PackageRow[]>();
  for (const r of rows) {
    if (r.role !== 'dependency' || !runsOn(r, arch)) continue;
    const list = byName.get(r.name) ?? [];
    list.push(r);
    byName.set(r.name, list);
  }
  for (const list of byName.values()) {
    const nativeDeps = list.filter((r) => (r.architecture || '').toLowerCase() === arch);
    const dep = best(nativeDeps.length > 0 ? nativeDeps : list);
    if (dep) picked.add(dep.key);
  }
  return picked;
};

/**
 * The device's CPU architecture, when the browser reveals it and the device
 * runs Windows. Chromium reports it through User-Agent Client Hints; other
 * browsers only through the user-agent string, which can't tell ARM64 from
 * x64 reliably (ARM PCs often report "Win64; x64"), so that path never
 * claims arm64.
 */
export const detectClientArch = async (): Promise<ClientArch | null> => {
  if (typeof navigator === 'undefined') return null;
  type UAData = {
    platform?: string;
    getHighEntropyValues?: (hints: string[]) => Promise<{ architecture?: string; bitness?: string }>;
  };
  const uaData = (navigator as Navigator & { userAgentData?: UAData }).userAgentData;
  if (uaData?.getHighEntropyValues) {
    if (uaData.platform && uaData.platform !== 'Windows') return null;
    try {
      const { architecture, bitness } = await uaData.getHighEntropyValues(['architecture', 'bitness']);
      if (architecture === 'arm') return bitness === '64' ? 'arm64' : null;
      if (architecture === 'x86') return bitness === '64' ? 'x64' : 'x86';
    } catch {
      // Fall through to the user-agent string.
    }
  }
  const ua = navigator.userAgent;
  if (!/Windows NT/i.test(ua)) return null;
  if (/ARM64|aarch64/i.test(ua)) return 'arm64';
  if (/Win64|x64|WOW64/i.test(ua)) return 'x64';
  return 'x86';
};

/** Human-readable size: 6050794 → "5.8 MB". */
export const formatBytes = (bytes?: number | null): string => {
  if (!bytes || bytes <= 0 || !Number.isFinite(bytes)) return '–';
  const units = ['B', 'KB', 'MB', 'GB', 'TB'];
  const i = Math.min(units.length - 1, Math.floor(Math.log(bytes) / Math.log(1024)));
  const value = bytes / 1024 ** i;
  return `${value >= 100 || i === 0 ? Math.round(value) : value.toFixed(1)} ${units[i]}`;
};

// Windows 10/11 release names by build number.
const WINDOWS_RELEASES: [number, string][] = [
  [26100, 'Windows 11 24H2'],
  [22631, 'Windows 11 23H2'],
  [22621, 'Windows 11 22H2'],
  [22000, 'Windows 11'],
  [19045, 'Windows 10 22H2'],
  [19044, 'Windows 10 21H2'],
  [19043, 'Windows 10 21H1'],
  [19042, 'Windows 10 20H2'],
  [19041, 'Windows 10 2004'],
  [18363, 'Windows 10 1909'],
  [18362, 'Windows 10 1903'],
  [17763, 'Windows 10 1809'],
  [17134, 'Windows 10 1803'],
  [16299, 'Windows 10 1709'],
  [15063, 'Windows 10 1703'],
  [14393, 'Windows 10 1607'],
  [10586, 'Windows 10 1511'],
];

/** "10.0.19041.0" → "Windows 10 2004 or later"; null for versions that say nothing useful. */
export const describeWindowsVersion = (version?: string | null): string | null => {
  if (!version) return null;
  const [major, , build] = version.split('.').map((p) => Number.parseInt(p, 10));
  if (major !== 10 || !Number.isFinite(build)) return null;
  const release = WINDOWS_RELEASES.find(([min]) => build >= min);
  return release ? `${release[1]} or later` : 'Windows 10 or later';
};

/** "Microsoft.VCLibs.140.00.UWPDesktop" → "VCLibs.140.00.UWPDesktop" for compact display. */
export const shortPackageName = (name: string): string => name.replace(/^Microsoft\./, '');

// ----- Exports -------------------------------------------------------------

/** PowerShell single-quoted string literal. */
const psQuote = (value: string) => `'${value.replace(/'/g, "''")}'`;

/** A file name that is safe on Windows. */
export const safeFileName = (name: string): string =>
  // Brackets are legal on Windows but are wildcards to PowerShell paths.
  Array.from(name, (ch) => (ch.charCodeAt(0) < 0x20 || '<>:"/\\|?*[]'.includes(ch) ? '_' : ch))
    .join('')
    .replace(/[. ]+$/, '') || 'package';

export interface ScriptOptions {
  productName: string;
  generatedAt?: Date;
  /** Install the files after downloading them (dependencies first). */
  install?: boolean;
}

/**
 * A PowerShell script that downloads the selected files under their real
 * names, verifies each against the digest Microsoft published, and
 * optionally installs them. Browsers save these files under a meaningless
 * GUID, which is the main thing this solves.
 */
export const buildPowerShellScript = (rows: Package[], options: ScriptOptions): string => {
  const generated = options.generatedAt ?? new Date();
  const folder = safeFileName(options.productName).slice(0, 60);
  // Dependencies install before the app that needs them.
  const ordered = [...rows].sort((a, b) => Number(!!b.isFramework) - Number(!!a.isFramework));
  const entries = ordered.map((p) => {
    const algorithm = (p.digestAlgorithm || '').toUpperCase();
    const hash = p.digestHex && (algorithm === 'SHA1' || algorithm === 'SHA256') ? p.digestHex : '';
    return `    @{ Name = ${psQuote(safeFileName(p.fileName || `${p.name}.${p.type}`))}; Url = ${psQuote(p.url ?? '')}; Algorithm = ${psQuote(hash ? algorithm : '')}; Hash = ${psQuote(hash)}; Installer = ${psQuote(p.installerType ?? '')}; Args = ${psQuote(p.silentSwitch ?? '')} }`;
  });

  const lines = [
    `# Downloads ${options.productName} from Microsoft's servers. Generated by DanStore on ${generated.toISOString()}.`,
    '# Microsoft\'s download links expire after a few minutes: if a download fails with 403, generate a fresh script.',
    '# Run in PowerShell:  powershell -ExecutionPolicy Bypass -File .\\<this file>.ps1',
    '',
    "$ErrorActionPreference = 'Stop'",
    "$ProgressPreference = 'SilentlyContinue'  # the progress bar makes Invoke-WebRequest many times slower",
    `$folder = Join-Path (Get-Location) ${psQuote(folder)}`,
    'New-Item -ItemType Directory -Force -Path $folder | Out-Null',
    '',
    '$files = @(',
    entries.join(',\n'),
    ')',
    '',
    'foreach ($file in $files) {',
    '    $path = Join-Path $folder $file.Name',
    '    Write-Host "Downloading $($file.Name)"',
    '    Invoke-WebRequest -Uri $file.Url -OutFile $path -UseBasicParsing',
    '    if ($file.Hash) {',
    '        $actual = (Get-FileHash -Algorithm $file.Algorithm -LiteralPath $path).Hash',
    '        if ($actual -ne $file.Hash) { throw "Checksum mismatch for $($file.Name): the file is not the one Microsoft published." }',
    '        Write-Host "  $($file.Algorithm) verified" -ForegroundColor Green',
    '    }',
    '}',
  ];

  if (options.install) {
    lines.push(
      '',
      '# Install: dependencies first, then the app.',
      'foreach ($file in $files) {',
      '    $path = Join-Path $folder $file.Name',
      '    Write-Host "Installing $($file.Name)"',
      '    if ($file.Installer) {',
      '        if ($file.Args) { Start-Process -FilePath $path -ArgumentList $file.Args -Wait }',
      '        else { Start-Process -FilePath $path -Wait }',
      '    } else {',
      '        Add-AppxPackage -Path $path',
      '    }',
      '}',
    );
  }
  lines.push('', 'Write-Host "Done. Files are in $folder" -ForegroundColor Green', '');
  return lines.join('\n');
};

/** One URL per line, for download managers. */
export const buildLinkList = (rows: Package[]): string =>
  rows.map((p) => p.url).filter((u): u is string => !!u).join('\n');

/** The command that checks a downloaded file against Microsoft's digest. */
export const verifyCommand = (p: Package): string | null => {
  const algorithm = (p.digestAlgorithm || '').toUpperCase();
  if (!p.digestHex || (algorithm !== 'SHA1' && algorithm !== 'SHA256')) return null;
  const name = safeFileName(p.fileName || p.name);
  return `(Get-FileHash -Algorithm ${algorithm} -LiteralPath '${name.replace(/'/g, "''")}').Hash -eq '${p.digestHex}'`;
};

/** Triggers a browser download of generated text. */
export const downloadText = (fileName: string, text: string, type = 'text/plain', bom = false) => {
  // Windows PowerShell 5.1 reads a script without a BOM as ANSI, garbling
  // any non-ASCII app name; a UTF-8 BOM makes it read the file correctly.
  const blob = new Blob([bom ? '\uFEFF' : '', text], { type: `${type};charset=utf-8` });
  const url = URL.createObjectURL(blob);
  const a = document.createElement('a');
  a.href = url;
  a.download = fileName;
  document.body.appendChild(a);
  a.click();
  a.remove();
  // Keep the URL alive for a while: browsers start the download
  // asynchronously, and Safari on iOS reads the blob well after the click.
  setTimeout(() => URL.revokeObjectURL(url), 60_000);
};
