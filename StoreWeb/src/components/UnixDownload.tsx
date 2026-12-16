import { useEffect, useState } from 'react';
import { ChevronDown, Download, RotateCw, ShieldCheck } from 'lucide-react';
import { Button } from '@/components/ui/button';
import { Skeleton } from '@/components/ui/skeleton';
import { CopyButton } from '@/components/CopyButton';
import { formatDownloadSize, formatReleaseDate } from '@/lib/windowsRelease';
import {
  checksumCommand,
  checksumFiles,
  filesOf,
  installCommand,
  parseUnixRelease,
  unixArchLabel,
  unixManifestPath,
  type UnixFile,
  type UnixKind,
  type UnixRelease,
  type UnixSystem,
} from '@/lib/unixRelease';

type State = { status: 'loading' } | { status: 'ready'; release: UnixRelease } | { status: 'unavailable' } | { status: 'error' };

/** The system's latest.json, fetched in the browser on every visit (the prerendered page shows the loading state). */
const useUnixRelease = (system: UnixSystem) => {
  const [state, setState] = useState<State>({ status: 'loading' });
  const [attempt, setAttempt] = useState(0);
  useEffect(() => {
    const controller = new AbortController();
    fetch(unixManifestPath(system), { cache: 'no-store', headers: { Accept: 'application/json' }, signal: controller.signal })
      .then(async (res): Promise<State> => {
        if (!res.ok) return { status: res.status >= 500 ? 'error' : 'unavailable' };
        // The dev server answers unknown files with the app's HTML, which isn't JSON.
        const release = parseUnixRelease(system, await res.json().catch(() => null));
        return release ? { status: 'ready', release } : { status: 'unavailable' };
      })
      .catch((): State => ({ status: 'error' }))
      .then((next) => {
        if (!controller.signal.aborted) setState(next);
      });
    return () => controller.abort();
  }, [system, attempt]);
  const retry = () => {
    setState({ status: 'loading' });
    setAttempt((n) => n + 1);
  };
  return { state, retry };
};

const NAMES: Record<UnixSystem, string> = { linux: 'Linux', macos: 'macOS' };

const FileLink = ({ file, label }: { file: UnixFile; label: string }) => {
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

/** A command to type, with a button that copies it. */
const Command = ({ text }: { text: string }) => (
  <div className="mt-1.5 flex items-center gap-2 rounded-md border border-border bg-muted/40 py-1.5 pl-3 pr-1.5">
    <code className="min-w-0 flex-1 break-all font-mono text-xs text-foreground">{text}</code>
    <CopyButton value={text} label="Copy the command" />
  </div>
);

/** One kind of file: its links for each processor, then how to install it. */
const Kind = ({ release, kind, title, how }: { release: UnixRelease; kind: UnixKind; title: string; how?: string }) => {
  const files = filesOf(release, kind);
  if (files.length === 0) return null;
  const commands = installCommand(files[0]);
  return (
    <div className="mt-5">
      <h4 className="text-[0.8125rem] font-medium text-foreground">{title}</h4>
      <ul className="mt-2 space-y-1.5 text-sm">
        {files.map((file) => (
          <li key={file.url}>
            <FileLink file={file} label={unixArchLabel(release.system, file.arch)} />
          </li>
        ))}
      </ul>
      {how && commands.length > 0 && (
        <>
          <p className="mt-2 text-[0.8125rem] leading-relaxed text-muted-foreground">{how}</p>
          {commands.map((command) => (
            <Command key={command} text={command} />
          ))}
        </>
      )}
    </div>
  );
};

const Checksums = ({ release }: { release: UnixRelease }) => {
  const files = checksumFiles(release);
  if (files.length === 0) return null;
  return (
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
        To see a file’s checksum, run this in Terminal in the folder you saved it to:
      </p>
      <Command text={checksumCommand(release.system, files[0].fileName)} />
    </details>
  );
};

const Facts = ({ release }: { release: UnixRelease }) => (
  <p className="mt-1 text-[0.8125rem] text-muted-foreground">
    Version {release.version}
    {release.released && ` · Released ${formatReleaseDate(release.released)}`}
  </p>
);

const LinuxReady = ({ release }: { release: UnixRelease }) => (
  <>
    <Facts release={release} />
    <Kind release={release} kind="deb" title="Ubuntu, Debian, Linux Mint and others (.deb)" how="Install it, from the folder you saved it to:" />
    <Kind release={release} kind="appimage" title="Any Linux (AppImage)" how="Allow it to run, then open it:" />
    <Kind release={release} kind="tarball" title="The app folder (.tar.gz)" />
    <p className="mt-4 text-[0.8125rem] leading-relaxed text-muted-foreground">
      The .deb and the AppImage keep themselves up to date. With the .tar.gz, download each new version here.
    </p>
    <Checksums release={release} />
  </>
);

const MacReady = ({ release }: { release: UnixRelease }) => (
  <>
    <Facts release={release} />
    <Kind release={release} kind="dmg" title="DanStore for Mac (.dmg)" />
    <ol className="mt-4 list-decimal space-y-1.5 pl-5 text-[0.8125rem] leading-relaxed text-muted-foreground">
      <li>Open the .dmg and drag DanStore into Applications.</li>
      <li>Open DanStore from Applications.</li>
      <li>
        The first time, your Mac says it can’t check DanStore, because DanStore doesn’t have a paid Apple developer
        certificate yet. Choose <strong className="font-semibold text-foreground">Done</strong>, then open{' '}
        <strong className="font-semibold text-foreground">System Settings &gt; Privacy &amp; Security</strong>, scroll down and
        choose <strong className="font-semibold text-foreground">Open Anyway</strong>. You only do this once.
      </li>
    </ol>
    <p className="mt-3 text-[0.8125rem] leading-relaxed text-muted-foreground">DanStore keeps itself up to date after that.</p>
    <Checksums release={release} />
  </>
);

const Loading = () => (
  <div className="mt-2">
    <span className="sr-only">Looking up the latest version…</span>
    <Skeleton className="h-3 w-48" />
    <Skeleton className="mt-5 h-3 w-56 max-w-full" />
    <Skeleton className="mt-3 h-3.5 w-44 max-w-full" />
    <Skeleton className="mt-2 h-3.5 w-40 max-w-full" />
  </div>
);

/**
 * DanStore for Linux or macOS on /windows (#linux, #macos): its files for
 * each processor, how to install them, and their checksums, from the
 * system's signed latest.json.
 */
export const UnixDownload = ({ system }: { system: UnixSystem }) => {
  const { state, retry } = useUnixRelease(system);
  const name = NAMES[system];
  return (
    <section id={system} aria-labelledby={`${system}-heading`} aria-busy={state.status === 'loading'} className="fluent-card scroll-mt-24 p-5 sm:p-6">
      <h3 id={`${system}-heading`} className="text-body font-semibold text-foreground">
        DanStore for {name}
      </h3>
      {state.status === 'loading' ? (
        <Loading />
      ) : state.status === 'ready' ? (
        system === 'linux' ? (
          <LinuxReady release={state.release} />
        ) : (
          <MacReady release={state.release} />
        )
      ) : state.status === 'error' ? (
        <div className="mt-2">
          <p className="text-sm text-muted-foreground">Couldn’t load the download links. Check your connection and try again.</p>
          <Button variant="outline" className="mt-3" onClick={retry}>
            <RotateCw aria-hidden="true" />
            Try again
          </Button>
        </div>
      ) : (
        <p className="mt-2 text-sm leading-relaxed text-muted-foreground">
          DanStore for {name} isn’t out yet. Check back here soon.
        </p>
      )}
    </section>
  );
};

export default UnixDownload;
