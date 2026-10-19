/**
 * Hands a package download to whatever handles downloads on this machine: the
 * browser's own download manager or an extension such as IDM or FDM.
 *
 * The download is started in THIS tab, not a new one. A new tab opens, sees
 * the response is a file, and closes again within a fraction of a second,
 * and a download manager can miss a tab that short-lived. Navigating the
 * current tab to a file does not leave the page: the browser turns the
 * response into a download and the page stays. http files are opened through
 * a sandboxed frame (downloadFrame.ts), because Chrome silently drops an http
 * download that an https page opens itself.
 *
 * Each hand-off runs in three steps, one at a time across the whole page:
 *   1. a short spinner, so the click visibly registered before anything
 *      happens,
 *   2. the navigation to the unmodified URL, which the browser or extension
 *      captures,
 *   3. a capture window before the next hand-off may navigate. A navigation
 *      started before the previous one has its response replaces it, so
 *      clicking several Download buttons quickly would otherwise cancel all
 *      but the last.
 */

import { openViaDownloadFrame } from './downloadFrame';

/** Spinner shown before navigating. */
export const HANDOFF_DELAY_MS = 700;

/** Time the browser or extension gets to pick the download up. */
export const CAPTURE_WINDOW_MS = 2500;

/**
 * "queued": waiting for another download's capture window to end.
 * "starting": spinner; the navigation happens partway through.
 * "started": handed off; whatever happens next is up to the browser.
 * "idle": nothing in progress (also reported when a queued hand-off is cancelled).
 */
export type HandoffPhase = 'idle' | 'queued' | 'starting' | 'started';

export interface HandoffOptions {
  onPhase: (phase: HandoffPhase) => void;
  /** Cancels the hand-off if it has not navigated yet. */
  signal?: AbortSignal;
  /** Replaced in tests. */
  navigate?: (url: string) => void;
}

// http files open through the sandboxed download frame, so a browser that
// would drop them silently asks the visitor instead (see downloadFrame.ts).
const navigateTo = (url: string) => {
  if (!url.startsWith('http:')) {
    window.location.assign(url);
    return;
  }
  void openViaDownloadFrame(url).then((opened) => {
    if (!opened) window.location.assign(url);
  });
};

const wait = (ms: number) => new Promise<void>((resolve) => setTimeout(resolve, ms));

let tail: Promise<void> = Promise.resolve();
let pending = 0;

export const handOffDownload = (url: string, { onPhase, signal, navigate = navigateTo }: HandoffOptions): Promise<void> => {
  if (signal?.aborted) return Promise.resolve();
  onPhase(pending > 0 ? 'queued' : 'starting');
  pending++;

  const run = tail.then(async () => {
    try {
      if (signal?.aborted) return onPhase('idle');
      onPhase('starting');
      await wait(HANDOFF_DELAY_MS);
      if (signal?.aborted) return onPhase('idle');
      navigate(url);
      // Not cancellable: once navigated, the next hand-off must still wait.
      await wait(CAPTURE_WINDOW_MS);
      if (!signal?.aborted) onPhase('started');
    } finally {
      pending--;
    }
  });
  tail = run.catch(() => undefined);
  return run;
};
