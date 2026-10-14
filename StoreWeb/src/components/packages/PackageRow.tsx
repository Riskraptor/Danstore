import { ChevronDown, Download, Sparkles } from 'lucide-react';
import { Checkbox } from '../ui/checkbox';
import { Button } from '../ui/button';
import { CopyButton } from '../CopyButton';
import { safeDownloadUrl, safeText, urlHost } from '@/lib/safeUrl';
import { describeWindowsVersion, formatBytes, shortPackageName, verifyCommand, type PackageRow as Row } from '@/lib/packages';

const TYPE_STYLES: Record<string, string> = {
  appx: 'bg-primary/15 text-primary',
  msix: 'bg-success/15 text-success',
  appxbundle: 'bg-accent/15 text-accent',
  msixbundle: 'bg-warning/15 text-warning',
};

const typeStyle = (type: string) => TYPE_STYLES[type.toLowerCase()] ?? 'bg-muted text-muted-foreground';

// "eappx", "emsixbundle" ...: encrypted packages (mostly games) that only the
// Store can license and install.
const isEncrypted = (type: string) => /^e(appx|msix)/i.test(type);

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
      <dt className="text-[10px] font-medium uppercase tracking-wider text-muted-foreground">{label}</dt>
      <dd className="mt-0.5 flex items-start gap-1">
        <span className={`min-w-0 flex-1 break-all text-xs text-foreground ${mono ? 'font-mono' : ''}`}>{text}</span>
        {copy && <CopyButton value={copy} label={`Copy ${label.toLowerCase()}`} className="-mt-1" />}
      </dd>
      {hint && <p className="mt-0.5 text-[10px] leading-snug text-muted-foreground">{hint}</p>}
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

  return (
    <li className={`group ${selected ? 'bg-primary/[0.04]' : ''}`}>
      <div className="flex items-start gap-3 px-3 py-3 sm:items-center sm:px-4">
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
              <span className="inline-flex items-center gap-1 rounded-full bg-success/15 px-2 py-0.5 text-[10px] font-semibold text-success">
                <Sparkles className="h-3 w-3" aria-hidden="true" />
                For your PC
              </span>
            )}
            {showLatestBadge && row.isLatest && (
              <span className="rounded-full bg-primary/10 px-2 py-0.5 text-[10px] font-semibold text-primary">Latest</span>
            )}
          </div>
          <div className="mt-1 flex flex-wrap items-center gap-1.5 text-[11px] text-muted-foreground">
            <span className="font-mono">{safeText(row.version, 40) ?? '–'}</span>
            <span aria-hidden="true">·</span>
            <span className={`rounded px-1.5 py-px font-medium ${typeStyle(type)}`}>{type}</span>
            <span className="rounded border border-border px-1.5 py-px font-medium text-foreground/80" title={bundled ? `Contains ${bundled}` : undefined}>
              {bundled ?? arch}
            </span>
            {isEncrypted(type) && (
              <span className="rounded bg-destructive/10 px-1.5 py-px font-medium text-destructive" title="Encrypted package: only the Microsoft Store can install it">
                encrypted
              </span>
            )}
            {row.size ? (
              <>
                <span aria-hidden="true">·</span>
                <span>{formatBytes(row.size)}</span>
              </>
            ) : null}
          </div>
        </div>

        <div className="flex shrink-0 items-center gap-1">
          {downloadUrl && !expired ? (
            <>
              <Button size="sm" asChild className="h-8 px-3 text-xs">
                {/* A plain link to the unmodified URL, so a download manager
                    can capture it. target=_blank keeps this page intact if an
                    extension cancels the navigation; rel=noopener (not
                    noreferrer) keeps the Referer the CDN may expect. */}
                <a href={downloadUrl} download target="_blank" rel="noopener">
                  <Download className="h-3.5 w-3.5" aria-hidden="true" />
                  <span className="hidden sm:inline">Download</span>
                  <span className="sr-only sm:hidden">Download {displayName}</span>
                </a>
              </Button>
              <CopyButton value={downloadUrl} label={`Copy download link for ${displayName}`} className="h-8 w-8" />
            </>
          ) : (
            <span className="px-2 text-[11px] text-muted-foreground" title={expired ? 'Refresh the links above' : 'DanStore only links to files served by Microsoft.'}>
              {expired ? 'Link expired' : 'No verified link'}
            </span>
          )}
          <button
            type="button"
            onClick={onToggleExpanded}
            aria-expanded={expanded}
            aria-controls={detailsId}
            className="flex h-8 w-8 items-center justify-center rounded-md text-muted-foreground transition-colors hover:bg-muted hover:text-foreground focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring"
          >
            <ChevronDown className={`h-4 w-4 transition-transform duration-200 ${expanded ? 'rotate-180' : ''}`} aria-hidden="true" />
            <span className="sr-only">
              {expanded ? 'Hide details for' : 'Show details for'} {displayName}
            </span>
          </button>
        </div>
      </div>

      {expanded && (
        <dl id={detailsId} className="grid grid-cols-1 gap-x-6 gap-y-3 border-t border-dashed border-border bg-muted/20 px-4 py-3 sm:grid-cols-2 sm:pl-11">
          <Detail
            label="File name"
            value={row.fileName}
            mono
            copy={row.fileName}
            hint="Browsers save this file under a random name. Rename it to this, or use the download script."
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
