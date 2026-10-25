import type { MouseEvent } from 'react';
import { Check, ChevronDown, Download } from 'lucide-react';
import { Checkbox } from '../ui/checkbox';
import { Button } from '../ui/button';
import { CopyButton } from '../CopyButton';
import { downloadPageUrl } from '@/lib/downloadPage';
import { openViaDownloadFrame } from '@/lib/downloadFrame';
import { safeDownloadUrl, safeText, urlHost } from '@/lib/safeUrl';
import { describeWindowsVersion, formatBytes, shortPackageName, verifyCommand, type PackageRow as Row } from '@/lib/packages';

const tag = 'rounded border border-border px-1.5 leading-[1.125rem]';

// Clicks the browser should handle itself: new tab or window, save link as.
const isModifiedClick = (e: MouseEvent) => e.button !== 0 || e.ctrlKey || e.metaKey || e.shiftKey || e.altKey;

// "eappx", "emsixbundle" ...: encrypted packages (mostly games) that only the
// Store can license and install.
const isEncrypted = (type: string) => /^e(appx|msix)/i.test(type);

// Win32 installers' install scope, in words.
const SCOPE_LABELS: Record<string, string> = { machine: 'All users', user: 'Current user' };

const formatDate = (iso?: string | null) => {
  if (!iso) return undefined;
  const d = new Date(iso);
  return Number.isNaN(d.getTime()) ? undefined : d.toLocaleDateString(undefined, { year: 'numeric', month: 'short', day: 'numeric' });
};

const Detail = ({ label, value, mono, hint, copy }: { label: string; value?: string | null; mono?: boolean; hint?: string; copy?: string }) => {
  const text = safeText(value, 600);
  if (!text) return null;
  return (
    <div className="min-w-0">
      <dt className="text-xs text-muted-foreground">{label}</dt>
      <dd className="mt-0.5 flex items-start gap-1">
        <span className={`min-w-0 flex-1 break-all text-[0.8125rem] text-foreground ${mono ? 'font-mono text-xs leading-5' : ''}`}>{text}</span>
        {copy && <CopyButton value={copy} label={`Copy ${label.toLowerCase()}`} className="-mt-1" />}
      </dd>
      {hint && <p className="mt-1 text-xs leading-snug text-muted-foreground">{hint}</p>}
    </div>
  );
};

interface PackageRowProps {
  row: Row;
  selected: boolean;
  recommended: boolean;
  expanded: boolean;
  expired: boolean;
  showLatestBadge: boolean;
  onToggleSelected: () => void;
  onToggleExpanded: () => void;
}

export const PackageRow = ({
  row,
  selected,
  recommended,
  expanded,
  expired,
  showLatestBadge,
  onToggleSelected,
  onToggleExpanded,
}: PackageRowProps) => {
  // Never put an unvalidated upstream URL in an href: a javascript:/data: URL
  // would execute, and an off-domain URL would turn a DanStore download
  // button into a link to someone else's binary.
  const downloadUrl = safeDownloadUrl(row.url);
  const name = safeText(row.name, 120) ?? 'Unknown package';
  const displayName = shortPackageName(name);
  const type = safeText(row.type, 24) ?? 'unknown';
  const arch = safeText(row.architecture, 16) ?? 'neutral';
  const detailsId = `pkg-details-${row.key}`;
  const algorithm = row.digestAlgorithm?.toUpperCase();
  const hashLabel = algorithm === 'SHA1' ? 'SHA-1' : algorithm === 'SHA256' ? 'SHA-256' : 'File digest';
  const verify = verifyCommand(row);
  const bundled = row.isBundle && row.bundledArchitectures?.length ? row.bundledArchitectures.join(' · ') : null;
  const fileName = safeText(row.fileName, 200);
  const scope = SCOPE_LABELS[(row.scope ?? '').toLowerCase()];
  // A plain click opens the download page in a new tab (see downloadPage.ts),
  // which starts the file there and stays open with help; this page is left
  // as it was. If a popup blocker stops the tab, the file starts from this
  // page instead, through the download frame like the tab would.
  const onDownloadClick = (e: MouseEvent<HTMLAnchorElement>) => {
    if (!downloadUrl || isModifiedClick(e)) return;
    e.preventDefault();
    const tab = window.open(downloadPageUrl({ url: downloadUrl, name: safeText(row.fileName, 200) ?? name, size: row.size }), '_blank');
    if (tab) {
      tab.opener = null;
      return;
    }
    const url = downloadUrl;
    void (url.startsWith('http:') ? openViaDownloadFrame(url) : Promise.resolve(false)).then((opened) => {
      if (!opened) window.location.assign(url);
    });
  };

  return (
    <li className={`group ${selected ? 'bg-primary/[0.05]' : ''}`}>
      <div className="flex items-start gap-3 px-3 py-3.5 sm:items-center sm:px-4">
        <Checkbox
          checked={selected}
          onCheckedChange={onToggleSelected}
          aria-label={`Select ${displayName} ${row.version ?? ''} ${arch}`}
          className="mt-1 sm:mt-0"
        />

        <div className="min-w-0 flex-1">
          <div className="flex flex-wrap items-center gap-x-2 gap-y-1">
            <span className="truncate text-sm font-medium text-foreground" title={safeText(row.fileName) ?? name}>
              {displayName}
            </span>
            {recommended && (
              <span className="inline-flex items-center gap-1 rounded bg-success/10 px-1.5 text-[0.6875rem] font-medium leading-[1.125rem] text-success">
                <Check className="h-3 w-3" strokeWidth={2.5} aria-hidden="true" />
                For your PC
              </span>
            )}
            {showLatestBadge && row.isLatest && (
              <span className={`${tag} text-[0.6875rem] font-medium text-foreground`}>Latest</span>
            )}
          </div>
          <div className="mt-1 flex flex-wrap items-center gap-1.5 text-xs text-muted-foreground">
            <span className="font-mono">{safeText(row.version, 40) ?? '–'}</span>
            <span aria-hidden="true">·</span>
            <span className={`${tag} font-mono text-[0.6875rem]`}>{type}</span>
            <span className={`${tag} font-mono text-[0.6875rem]`} title={bundled ? `Contains ${bundled}` : undefined}>
              {bundled ?? arch}
            </span>
            {isEncrypted(type) && (
              <span className={`${tag} border-destructive/30 text-[0.6875rem] text-destructive`} title="Encrypted package: only the Microsoft Store can install it">
                encrypted
              </span>
            )}
            {row.locales.length > 0 && (
              <span className={`${tag} text-[0.6875rem]`} title="Languages this file is offered in">
                {row.locales.join(', ')}
              </span>
            )}
            {scope && (
              <span className={`${tag} text-[0.6875rem]`} title="Who the installer installs for">
                {scope}
              </span>
            )}
            {row.size ? (
              <>
                <span aria-hidden="true">·</span>
                <span>{formatBytes(row.size)}</span>
              </>
            ) : null}
          </div>
          {fileName && (
            // Microsoft serves files without their names, so browsers save
            // them under a random one: this is what to rename it to.
            <div className="mt-1 flex min-w-0 items-center gap-0.5 text-muted-foreground">
              <span className="truncate font-mono text-[0.6875rem]" title={`Save as ${fileName}`}>
                {fileName}
              </span>
              <CopyButton value={fileName} label={`Copy the file name of ${displayName} ${arch}`} className="h-6 w-6 shrink-0" />
            </div>
          )}
        </div>

        <div className="flex shrink-0 items-center gap-1">
          {downloadUrl && !expired ? (
            <>
              <Button size="sm" variant="outline" asChild>
                {/* The href is Microsoft's real link, so right-click "Save
                    link as", download managers' link menus and ctrl-click
                    get the file itself; a plain click opens the download tab. */}
                <a href={downloadUrl} target="_blank" rel="noopener" onClick={onDownloadClick}>
                  <Download className="h-3.5 w-3.5" aria-hidden="true" />
                  <span className="hidden sm:inline">Download</span>
                  <span className="sr-only sm:hidden">Download {displayName}</span>
                </a>
              </Button>
              <CopyButton value={downloadUrl} label={`Copy download link for ${displayName}`} className="h-8 w-8" />
            </>
          ) : (
            <span className="px-2 text-xs text-muted-foreground" title={expired ? 'Refresh the links above' : 'DanStore only links to files served by Microsoft.'}>
              {expired ? 'Link expired' : 'No verified link'}
            </span>
          )}
          <button
            type="button"
            onClick={onToggleExpanded}
            aria-expanded={expanded}
            aria-controls={detailsId}
            className="flex h-8 w-8 items-center justify-center rounded-md text-muted-foreground transition-colors hover:bg-accent hover:text-foreground focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring"
          >
            <ChevronDown className={`h-4 w-4 transition-transform duration-200 ${expanded ? 'rotate-180' : ''}`} aria-hidden="true" />
            <span className="sr-only">
              {expanded ? 'Hide details for' : 'Show details for'} {displayName}
            </span>
          </button>
        </div>
      </div>

      {expanded && (
        <dl id={detailsId} className="grid grid-cols-1 gap-x-8 gap-y-4 border-t border-border bg-muted/40 px-4 py-4 sm:grid-cols-2 sm:pl-11">
          <Detail
            label="File name"
            value={row.fileName}
            mono
            copy={row.fileName}
            hint="Microsoft serves the file without its name, so browsers save it under a random one. Rename it to this, or use the download script, which does it for you."
          />
          <Detail label={hashLabel} value={row.digestHex ?? row.digest} mono copy={row.digestHex ?? row.digest} />
          {verify && (
            <Detail
              label="Verify in PowerShell"
              value={verify}
              mono
              copy={verify}
              hint="Run in the download folder: True means the file is exactly the one Microsoft published."
            />
          )}
          <Detail label="Requires" value={describeWindowsVersion(row.minWindowsVersion)} />
          <Detail label="Published" value={formatDate(row.modified)} />
          <Detail label="Installer type" value={row.installerType} />
          <Detail label="Install scope" value={row.scope} />
          <Detail label="Silent install switch" value={row.silentSwitch} mono copy={row.silentSwitch ?? undefined} />
          <Detail label="Update ID" value={row.updateId} mono copy={row.updateId} />
          <Detail label="Resource ID" value={row.resourceId} mono />
          <Detail label="Source" value={urlHost(downloadUrl)} />
          <Detail
            label="Download URL"
            value={downloadUrl}
            mono
            copy={downloadUrl}
            hint={
              downloadUrl?.startsWith('http:')
                ? 'Microsoft serves these files over HTTP, so browsers may warn about an insecure download. The checksum above proves the file is genuine.'
                : undefined
            }
          />
        </dl>
      )}
    </li>
  );
};

export default PackageRow;
