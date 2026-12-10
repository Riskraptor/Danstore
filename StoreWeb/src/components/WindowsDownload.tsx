import { useEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import { ArrowRight, ChevronDown, Clock, Download, RotateCw, ShieldCheck } from 'lucide-react';
import { Button } from '@/components/ui/button';
import { Skeleton } from '@/components/ui/skeleton';
import { CopyButton } from '@/components/CopyButton';
import { useClientArch } from '@/hooks/useClientArch';
import {
  RELEASE_MANIFEST_PATH,
  archLabel,
  downloadChoices,
  formatDownloadSize,
  formatReleaseDate,
  parseWindowsRelease,
  primaryArch,
  type ReleaseFile,
  type WindowsArch,
  type WindowsRelease,
} from '@/lib/windowsRelease';

type ReleaseState =
  | { status: 'loading' }
  | { status: 'ready'; release: WindowsRelease }
  /** No release yet: the manifest is missing (404) or isn't a valid one. */
  | { status: 'unavailable' }
  /** The manifest couldn't be fetched (offline, server error). */
  | { status: 'error' };

const loadRelease = async (signal: AbortSignal): Promise<ReleaseState> => {
  const res = await fetch(RELEASE_MANIFEST_PATH, { cache: 'no-store', headers: { Accept: 'application/json' }, signal });
  if (!res.ok) return { status: res.status >= 500 ? 'error' : 'unavailable' };
  // The dev server answers unknown files with the app's HTML, which isn't JSON.
  const release = parseWindowsRelease(await res.json().catch(() => null));
  return release ? { status: 'ready', release } : { status: 'unavailable' };
};

/**
 * The latest release, fetched in the browser on every visit. Build-time
 * rendering never runs effects, so the prerendered page shows the loading
 * state rather than a version that may be out of date.
 */
const useWindowsRelease = () => {
  const [state, setState] = useState<ReleaseState>({ status: 'loading' });
  const [attempt, setAttempt] = useState(0);
  useEffect(() => {
    const controller = new AbortController();
    loadRelease(controller.signal)
      .catch((): ReleaseState => ({ status: 'error' }))
      .then((next) => {
        if (!controller.signal.aborted) setState(next);
      });
    return () => controller.abort();
  }, [attempt]);
  const retry = () => {
    setState({ status: 'loading' });
    setAttempt((n) => n + 1);
  };
  return { state, retry };
};

/** Facts separated by dots, each kept on one line. */
const Facts = ({ parts }: { parts: (string | undefined | false)[] }) => (
  <>
    {parts
      .filter((part): part is string => !!part)
      .map((part, i) => (
        <span key={part}>
          {i > 0 && ' · '}
          <span className="whitespace-nowrap">{part}</span>
        </span>
      ))}
  </>
);

/** PowerShell's checksum command for a downloaded file, quoted when its name needs it. */
const hashCommand = (fileName: string) =>
  `Get-FileHash ${/^[\w.-]+$/.test(fileName) ? `.\\${fileName}` : `'.\\${fileName.replace(/'/g, "''")}'`}`;

const otherSetupLabel = (file: ReleaseFile) => (file.arch === 'arm64' ? 'Setup for Arm PCs (ARM64)' : 'Setup for Intel and AMD PCs (x64)');

const FileLink = ({ file, label }: { file: ReleaseFile; label: string }) => {
  const size = formatDownloadSize(file.size);
  return (
    <a
      href={file.url}
      download={file.fileName}
      className="group inline-flex items-baseline gap-1.5 rounded-sm text-primary-text focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring"
    >
      <Download className="h-3.5 w-3.5 shrink-0 translate-y-0.5" aria-hidden="true" />
      <span className="font-medium underline-offset-4 group-hover:underline">{label}</span>
      {size && <span className="text-muted-foreground">{size}</span>}
    </a>
  );
};

const Checksums = ({ files, example }: { files: ReleaseFile[]; example: string }) => (
  <details className="group mt-5 border-t border-border pt-4">
    <summary className="flex cursor-pointer list-none items-center gap-2 rounded-sm text-sm font-medium text-foreground focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring [&::-webkit-details-marker]:hidden">
      <ShieldCheck className="h-4 w-4 text-muted-foreground" aria-hidden="true" />
      Verify download
      <ChevronDown className="ml-auto h-4 w-4 text-muted-foreground transition-transform group-open:rotate-180" aria-hidden="true" />
    </summary>
    <p className="mt-3 text-[0.8125rem] leading-relaxed text-muted-foreground">
      The SHA-256 checksum of the file you downloaded should match the one listed here.
    </p>
    <ul className="mt-3 space-y-3">
      {files.map((file) => (
        <li key={file.url} className="rounded-md border border-border bg-muted/40 px-3 py-2">
          <div className="flex items-center justify-between gap-2">
            <span className="min-w-0 truncate font-mono text-xs text-foreground" title={file.fileName}>
              {file.fileName}
            </span>
            <CopyButton value={file.sha256 ?? ''} label={`Copy the SHA-256 of ${file.fileName}`} />
          </div>
          <code className="mt-0.5 block break-all font-mono text-[0.6875rem] leading-relaxed text-muted-foreground">{file.sha256}</code>
        </li>
      ))}
    </ul>
    <p className="mt-4 text-[0.8125rem] leading-relaxed text-muted-foreground">
      To see a file’s checksum, run this in PowerShell in the folder you saved it to:
    </p>
    <div className="mt-2 flex items-center gap-2 rounded-md border border-border bg-muted/40 py-1.5 pl-3 pr-1.5">
      <code className="min-w-0 flex-1 break-all font-mono text-xs text-foreground">{hashCommand(example)}</code>
      <CopyButton value={hashCommand(example)} label="Copy the command" />
    </div>
  </details>
);

const Ready = ({ release, arch }: { release: WindowsRelease; arch: WindowsArch }) => {
  const { primary, otherSetup, portable, checksums } = downloadChoices(release, arch);
  return (
    <div>
      <Button asChild size="xl" className="w-full sm:w-auto">
        <a href={primary.url} download={primary.fileName}>
          <Download aria-hidden="true" />
          Download for Windows
        </a>
      </Button>
      <p className="mt-3 text-[0.8125rem] leading-relaxed text-muted-foreground">
        <Facts
          parts={[
            `Version ${release.version}`,
            `${archLabel(primary.arch)} setup`,
            formatDownloadSize(primary.size),
            release.released && `Released ${formatReleaseDate(release.released)}`,
          ]}
        />
      </p>

      {(otherSetup || portable.length > 0) && (
        <div className="mt-5">
          <h3 className="text-[0.8125rem] font-medium text-foreground">Other downloads</h3>
          <ul className="mt-2 space-y-1.5 text-sm">
            {otherSetup && (
              <li>
                <FileLink file={otherSetup} label={otherSetupLabel(otherSetup)} />
              </li>
            )}
            {portable.map((file) => (
              <li key={file.url}>
                <FileLink file={file} label={`Portable .zip (${archLabel(file.arch)})`} />
              </li>
            ))}
          </ul>
          <p className="mt-2 text-[0.8125rem] text-muted-foreground">
            Not sure which?{' '}
            <Link to="/guides/x64-vs-arm64" className="font-medium text-primary-text underline-offset-4 hover:underline">
              Check your PC’s processor
            </Link>
          </p>
        </div>
      )}

      {release.notes && (
        <div className="mt-5">
          <h3 className="text-[0.8125rem] font-medium text-foreground">What’s new in {release.version}</h3>
          <p className="mt-1 whitespace-pre-line text-[0.8125rem] leading-relaxed text-muted-foreground">{release.notes}</p>
        </div>
      )}

      {checksums.length > 0 && <Checksums files={checksums} example={primary.fileName} />}
    </div>
  );
};

const ComingSoon = () => (
  <div>
    <Button size="xl" className="w-full sm:w-auto" disabled>
      <Clock aria-hidden="true" />
      Coming soon
    </Button>
    <p className="mt-3 text-sm leading-relaxed text-muted-foreground">
      The first release isn’t out yet. Check back here soon. Until then, the website finds the package files for any
      Store app.
    </p>
    <Link to="/" className="mt-3 inline-flex items-center gap-1 text-sm font-medium text-primary-text underline-offset-4 hover:underline">
      Search the Microsoft Store
      <ArrowRight className="h-3.5 w-3.5" aria-hidden="true" />
    </Link>
  </div>
);

const LoadError = ({ onRetry }: { onRetry: () => void }) => (
  <div>
    <p className="text-sm font-medium text-foreground">Couldn’t load the download links</p>
    <p className="mt-1 text-sm leading-relaxed text-muted-foreground">Check your connection and try again.</p>
    <Button variant="outline" className="mt-4" onClick={onRetry}>
      <RotateCw aria-hidden="true" />
      Try again
    </Button>
  </div>
);

/** One placeholder bar, centred in a box as tall as the line of text it stands for. */
const Line = ({ box, bar }: { box: string; bar: string }) => (
  <div className={`flex flex-col justify-center ${box}`}>
    <Skeleton className={bar} />
  </div>
);

/**
 * Laid out line for line like <Ready> (the usual outcome), so the page
 * below doesn't move when the release arrives.
 */
const Loading = () => (
  <div>
    <span className="sr-only">Looking up the latest version…</span>
    <Skeleton className="h-11 w-full sm:w-60" />
    {/* The facts line wraps to two lines on phones. */}
    <div className="mt-3 flex h-[2.625rem] flex-col justify-center gap-2.5 sm:h-[1.3125rem]">
      <Skeleton className="h-3 w-64 max-w-full" />
      <Skeleton className="h-3 w-40 sm:hidden" />
    </div>
    <div className="mt-5">
      <Line box="h-5" bar="h-3 w-28" />
      <div className="mt-2 space-y-1.5">
        <Line box="h-5" bar="h-3.5 w-52 max-w-full" />
        <Line box="h-5" bar="h-3.5 w-44 max-w-full" />
      </div>
      <Line box="mt-2 h-5" bar="h-3 w-48 max-w-full" />
    </div>
    <div className="mt-5">
      <Line box="h-5" bar="h-3 w-32" />
      <Line box="mt-1 h-[1.3125rem]" bar="h-3 w-72 max-w-full" />
    </div>
    <div className="mt-5 border-t border-border pt-4">
      <Line box="h-5" bar="h-3.5 w-32" />
    </div>
  </div>
);

/**
 * The download box on /windows: the setup for the visitor's processor, the
 * other files, and their checksums, from the release manifest CI publishes.
 * Shows "Coming soon" until there is a release.
 */
export const WindowsDownload = () => {
  const { state, retry } = useWindowsRelease();
  // ARM64 PCs get the ARM64 setup first. Waiting for the answer keeps the
  // button from switching under the visitor's pointer.
  const { arch: detected, ready: archReady } = useClientArch();
  const loading = state.status === 'loading' || (state.status === 'ready' && !archReady);

  return (
    <section aria-labelledby="download-heading" aria-busy={loading} className="fluent-card p-5 sm:p-6">
      <h2 id="download-heading" className="sr-only">
        Download
      </h2>
      {loading ? (
        <Loading />
      ) : state.status === 'ready' ? (
        <Ready release={state.release} arch={primaryArch(state.release, detected)} />
      ) : state.status === 'error' ? (
        <LoadError onRetry={retry} />
      ) : (
        <ComingSoon />
      )}
    </section>
  );
};

export default WindowsDownload;
