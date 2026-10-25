import { Fragment, useEffect, useMemo, useState, type ReactNode } from 'react';
import { Clock, FileCode2, Info, Link2, RefreshCw, X } from 'lucide-react';
import { Button } from '../ui/button';
import { Input } from '../ui/input';
import { Switch } from '../ui/switch';
import { Checkbox } from '../ui/checkbox';
import { CopyButton } from '../CopyButton';
import { PackageRow } from './PackageRow';
import { useClientArch, useNow } from '@/hooks/useClientArch';
import { copyToClipboard } from '@/lib/utils';
import { safeText } from '@/lib/safeUrl';
import { AppIcon } from '../AppIcon';
import {
  annotatePackages,
  buildLinkList,
  buildPowerShellScript,
  compareVersions,
  downloadText,
  formatBytes,
  recommendedKeys,
  safeFileName,
  shortPackageName,
  type ClientArch,
  type PackageRow as Row,
} from '@/lib/packages';
import type { PackagesResponse } from '@/services/api';
import { Link } from 'react-router-dom';
import { InstallOptions } from '../InstallOptions';
import { prepareDownloadFrame } from '@/lib/downloadFrame';
import { PRODUCT_ID_RE, appPath } from '@/lib/appSeo';

const ARCH_CHOICES: { id: ClientArch; label: string }[] = [
  { id: 'x64', label: 'x64 (Intel/AMD)' },
  { id: 'arm64', label: 'ARM64' },
  { id: 'x86', label: 'x86 (32-bit)' },
];

const formatCountdown = (ms: number) => {
  const total = Math.max(0, Math.floor(ms / 1000));
  const m = Math.floor(total / 60);
  const s = total % 60;
  return m > 0 ? `${m}m ${String(s).padStart(2, '0')}s` : `${s}s`;
};

interface PackageResultsProps {
  data: PackagesResponse;
  refreshing: boolean;
  onRefresh: () => void;
}

export const PackageResults = ({ data, refreshing, onRefresh }: PackageResultsProps) => {
  const { arch: detectedArch, ready: archReady } = useClientArch();
  const [chosenArch, setChosenArch] = useState<ClientArch | null>(null);
  const targetArch = chosenArch ?? detectedArch;

  const [latestOnly, setLatestOnly] = useState(true);
  const [filter, setFilter] = useState('');
  const [selected, setSelected] = useState<Set<string>>(new Set());
  const [expanded, setExpanded] = useState<string | null>(null);
  const [installAfter, setInstallAfter] = useState(false);
  const [allArchs, setAllArchs] = useState(false);

  const rows = useMemo(() => annotatePackages(data), [data]);
  const recommended = useMemo(() => recommendedKeys(rows, targetArch), [rows, targetArch]);

  // Ready before the first Download click, so it does not wait on a load.
  useEffect(() => {
    void prepareDownloadFrame();
  }, []);

  // A new listing (or refreshed links) starts with nothing selected or open.
  useEffect(() => {
    setSelected(new Set());
    setExpanded(null);
  }, [data]);

  const expiresAt = data.linksExpireAt ? new Date(data.linksExpireAt).getTime() : null;
  const now = useNow(1000, expiresAt !== null);
  const remaining = expiresAt !== null ? expiresAt - now : null;
  const expired = remaining !== null && remaining <= 0;

  const isWin32 = data.source === 'storefront';
  const hasHttpLinks = rows.some((r) => r.url?.startsWith('http:'));
  const hiddenOld = rows.filter((r) => !r.isLatest).length;
  const needle = filter.trim().toLowerCase();
  const visible = rows.filter(
    (r) =>
      (!latestOnly || r.isLatest || recommended.has(r.key)) &&
      (!needle ||
        r.name.toLowerCase().includes(needle) ||
        (r.version ?? '').includes(needle) ||
        (r.architecture ?? '').toLowerCase().includes(needle) ||
        r.type.toLowerCase().includes(needle))
  );
  const apps = visible.filter((r) => r.role === 'app');
  // Dependencies must match the processor, so by default only this PC's
  // builds are listed (recommended ones always are).
  const forThisPc = (r: Row) => {
    const arch = (r.architecture || 'neutral').toLowerCase();
    return !targetArch || arch === 'neutral' || arch === targetArch || recommended.has(r.key);
  };
  const allDeps = visible.filter((r) => r.role === 'dependency');
  const otherArchDeps = allDeps.filter((r) => !forThisPc(r)).length;
  // Grouped by package (with a heading when a package has several files),
  // the pick for this PC first, then newest first.
  const deps = allDeps
    .filter((r) => allArchs || forThisPc(r))
    .sort(
      (a, b) =>
        shortPackageName(a.name).localeCompare(shortPackageName(b.name)) ||
        Number(recommended.has(b.key)) - Number(recommended.has(a.key)) ||
        compareVersions(b.version, a.version) ||
        (a.architecture ?? '').localeCompare(b.architecture ?? ''),
    );

  const selectedRows = rows.filter((r) => selected.has(r.key));
  const selectedSize = selectedRows.reduce((sum, r) => sum + (r.size || 0), 0);
  const productName = safeText(data.name, 120) ?? data.productId;

  const toggle = (key: string) =>
    setSelected((prev) => {
      const next = new Set(prev);
      if (next.has(key)) next.delete(key);
      else next.add(key);
      return next;
    });

  const selectRecommended = () => setSelected(new Set(recommended));

  const exportScript = (list: Row[]) => {
    const script = buildPowerShellScript(list, { productName, install: installAfter });
    downloadText(`${safeFileName(productName).replace(/\s+/g, '-')}-download.ps1`, script, 'text/plain', true);
  };

  const renderGroup = (title: string, description: string, list: Row[], { byName = false, footer }: { byName?: boolean; footer?: ReactNode } = {}) =>
    list.length > 0 && (
      <section aria-label={title} className="overflow-hidden rounded-lg border border-border bg-card">
        <header className="flex items-center justify-between gap-3 border-b border-border px-4 py-3">
          <div className="min-w-0">
            <h3 className="text-sm font-semibold">
              {title} <span className="font-normal text-muted-foreground">{list.length}</span>
            </h3>
            <p className="mt-0.5 text-xs text-muted-foreground">{description}</p>
          </div>
          <label className="flex shrink-0 cursor-pointer items-center gap-2 text-xs text-muted-foreground">
            <Checkbox
              checked={list.every((r) => selected.has(r.key)) ? true : list.some((r) => selected.has(r.key)) ? 'indeterminate' : false}
              onCheckedChange={(checked) =>
                setSelected((prev) => {
                  const next = new Set(prev);
                  for (const r of list) {
                    if (checked) next.add(r.key);
                    else next.delete(r.key);
                  }
                  return next;
                })
              }
              aria-label={`Select all ${title.toLowerCase()}`}
            />
            All
          </label>
        </header>
        <ul className="divide-y divide-border">
          {list.map((row, i) => (
            <Fragment key={row.key}>
              {byName && (i === 0 || list[i - 1].name !== row.name) && list.filter((r) => r.name === row.name).length > 1 && (
                <li className="bg-muted/50 px-4 py-1.5 text-xs font-medium text-muted-foreground">
                  <span className="font-mono">{shortPackageName(safeText(row.name, 120) ?? '')}</span>
                </li>
              )}
              <PackageRow
                row={row}
                selected={selected.has(row.key)}
                recommended={recommended.has(row.key)}
                expanded={expanded === row.key}
                expired={expired}
                showLatestBadge={!latestOnly}
                onToggleSelected={() => toggle(row.key)}
                onToggleExpanded={() => setExpanded((cur) => (cur === row.key ? null : row.key))}
              />
            </Fragment>
          ))}
        </ul>
        {footer}
      </section>
    );

  return (
    <div className="animate-fade-in space-y-4">
      {/* Product header */}
      <div className="flex flex-col gap-3 rounded-lg border border-border bg-card p-4 sm:flex-row sm:items-center">
        <div className="flex min-w-0 flex-1 items-center gap-3.5">
          <AppIcon src={data.logoImage} size={48} className="rounded-lg" />
          <div className="min-w-0">
            <h2 className="truncate text-base font-semibold">
              {PRODUCT_ID_RE.test(data.productId) ? (
                <Link to={appPath(data.productId)} className="hover:text-primary hover:underline" title="App details">
                  {productName}
                </Link>
              ) : (
                productName
              )}
            </h2>
            <div className="mt-0.5 flex flex-wrap items-center gap-x-2 gap-y-0.5 text-xs text-muted-foreground">
              <span className="font-mono">{data.productId}</span>
              {data.packageFamilyName && (
                <span className="flex min-w-0 items-center">
                  <span className="truncate font-mono" title="Package family name">{data.packageFamilyName}</span>
                  <CopyButton value={data.packageFamilyName} label="Copy package family name" className="h-6 w-6" />
                </span>
              )}
              <span>
                {isWin32 ? 'Win32 installer' : 'MSIX / APPX'} · {rows.length} {rows.length === 1 ? 'file' : 'files'}
              </span>
            </div>
          </div>
        </div>

        {remaining !== null && (
          <div
            className={`flex items-center gap-2 self-start rounded-md border py-1 pl-3 pr-1 text-xs sm:self-auto ${
              expired
                ? 'border-destructive/30 bg-destructive/[0.06] text-destructive'
                : remaining < 3 * 60_000
                  ? 'border-warning/30 bg-warning/[0.08] text-warning'
                  : 'border-border text-muted-foreground'
            }`}
            role="status"
          >
            <Clock className="h-3.5 w-3.5" aria-hidden="true" />
            <span>{expired ? 'Links expired' : <>Links valid for <span className="font-mono">{formatCountdown(remaining)}</span></>}</span>
            <Button size="sm" variant={expired ? 'default' : 'ghost'} className="h-7 px-2" onClick={onRefresh} disabled={refreshing}>
              <RefreshCw className={`h-3.5 w-3.5 ${refreshing ? 'animate-spin' : ''}`} aria-hidden="true" />
              {expired ? 'Get fresh links' : 'Refresh'}
            </Button>
          </div>
        )}
      </div>

      {/* What this PC needs */}
      {archReady && (
        <div className="rounded-lg border border-border bg-card p-4">
          <div className="flex flex-col gap-4 lg:flex-row lg:items-center">
            <div className="min-w-0 flex-1">
              <p className="text-sm font-semibold">
                {targetArch
                  ? recommended.size > 0
                    ? `${recommended.size} ${recommended.size === 1 ? 'file installs' : 'files install'} this app on ${chosenArch ? 'an' : 'your'} ${targetArch} PC`
                    : `Nothing here runs on ${targetArch}`
                  : 'Which PC is this for?'}
              </p>
              <p className="mt-0.5 text-[0.8125rem] text-muted-foreground">
                {targetArch
                  ? isWin32
                    ? 'The installer built for this processor.'
                    : 'The newest app package plus the matching version of each dependency.'
                  : 'Pick the processor of the PC you will install on and DanStore picks the files it needs.'}
              </p>
              <div className="mt-3 inline-flex flex-wrap gap-1 rounded-md bg-muted p-0.5" role="group" aria-label="Target processor">
                {ARCH_CHOICES.map((choice) => (
                  <button
                    key={choice.id}
                    type="button"
                    onClick={() => setChosenArch(choice.id === detectedArch ? null : choice.id)}
                    aria-pressed={targetArch === choice.id}
                    className={`rounded-[5px] px-2.5 py-1 text-xs font-medium transition-colors focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring ${
                      targetArch === choice.id ? 'bg-background text-foreground shadow-sm' : 'text-muted-foreground hover:text-foreground'
                    }`}
                  >
                    {choice.label}
                    {choice.id === detectedArch && <span className="font-normal text-muted-foreground"> · this PC</span>}
                  </button>
                ))}
              </div>
            </div>
            {recommended.size > 0 && (
              <div className="flex shrink-0 flex-wrap gap-2">
                <Button variant="outline" onClick={selectRecommended}>
                  Select these
                </Button>
                <Button onClick={() => exportScript(rows.filter((r) => recommended.has(r.key)))} disabled={expired}>
                  <FileCode2 aria-hidden="true" />
                  Download script
                </Button>
              </div>
            )}
          </div>
        </div>
      )}

      {/* Filters */}
      <div className="flex flex-col gap-3 sm:flex-row sm:items-center">
        <Input
          type="search"
          placeholder="Filter by name, version, type…"
          value={filter}
          onChange={(e) => setFilter(e.target.value)}
          className="h-9 sm:max-w-xs md:text-sm"
          aria-label="Filter packages"
        />
        {hiddenOld > 0 && (
          <label className="flex cursor-pointer items-center gap-2 text-[0.8125rem] text-muted-foreground">
            <Switch checked={latestOnly} onCheckedChange={setLatestOnly} aria-label="Latest versions only" />
            Latest versions only
            {latestOnly && <span className="text-xs">({hiddenOld} older hidden)</span>}
          </label>
        )}
      </div>

      {hasHttpLinks && (
        <p className="flex gap-2.5 rounded-lg border border-border bg-muted/40 px-3.5 py-3 text-[0.8125rem] leading-relaxed text-muted-foreground">
          <Info className="mt-0.5 h-4 w-4 shrink-0" aria-hidden="true" />
          <span>
            Microsoft serves these files over plain HTTP and without their names. Your browser may call a download insecure (choose{' '}
            <strong className="font-medium text-foreground">Keep</strong>) and save it under a random name: rename it to the name shown
            under the file. Each file’s SHA-256, in its details, proves it is the one Microsoft published.{' '}
            <strong className="font-medium text-foreground">The download script</strong> does all of this for you.
          </span>
        </p>
      )}

      {visible.length === 0 ? (
        <p className="rounded-lg border border-border px-4 py-10 text-center text-sm text-muted-foreground">
          No files match “{filter}”.
        </p>
      ) : (
        <div id="package-list" className="space-y-4">
          {renderGroup(
            isWin32 ? 'Installers' : 'App',
            isWin32 ? 'The publisher’s installer, mirrored on Microsoft’s servers.' : 'The app itself. A bundle contains every architecture listed.',
            apps
          )}
          {renderGroup('Dependencies', 'Frameworks the app needs. Install these first, matching your processor.', deps, {
            byName: true,
            footer:
              targetArch && otherArchDeps > 0 ? (
                <div className="border-t border-border px-4 py-2.5 text-xs text-muted-foreground">
                  {allArchs ? 'Showing builds for every processor. ' : `Showing the ${targetArch} builds. `}
                  <button type="button" onClick={() => setAllArchs((v) => !v)} className="font-medium text-primary hover:underline">
                    {allArchs ? `Only ${targetArch}` : `Show all processors (${otherArchDeps} more)`}
                  </button>
                </div>
              ) : undefined,
          })}
        </div>
      )}

      {PRODUCT_ID_RE.test(data.productId) && <InstallOptions productId={data.productId} />}

      {/* Bulk actions */}
      {selectedRows.length > 0 && (
        <div className="sticky bottom-3 z-30 flex flex-col gap-3 rounded-lg border border-border bg-popover/95 p-3 shadow-lg backdrop-blur sm:flex-row sm:items-center">
          <div className="flex min-w-0 flex-1 items-center gap-2 pl-1 text-sm">
            <span className="font-medium">
              {selectedRows.length} selected
            </span>
            <span className="text-muted-foreground">· {formatBytes(selectedSize)}</span>
          </div>
          <label className="flex cursor-pointer items-center gap-2 text-[0.8125rem] text-muted-foreground">
            <Checkbox checked={installAfter} onCheckedChange={(c) => setInstallAfter(c === true)} />
            Install after download
          </label>
          <div className="flex flex-wrap gap-2">
            <Button onClick={() => exportScript(selectedRows)} disabled={expired}>
              <FileCode2 className="h-4 w-4" aria-hidden="true" />
              PowerShell script
            </Button>
            <Button
              variant="outline"
              disabled={expired}
              onClick={() => copyToClipboard(buildLinkList(selectedRows), `${selectedRows.length} links copied`)}
            >
              <Link2 className="h-4 w-4" aria-hidden="true" />
              Copy links
            </Button>
            <Button variant="ghost" size="icon" onClick={() => setSelected(new Set())} aria-label="Clear selection">
              <X className="h-4 w-4" aria-hidden="true" />
            </Button>
          </div>
        </div>
      )}
    </div>
  );
};

export default PackageResults;
