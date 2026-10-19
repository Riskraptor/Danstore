/**
 * Starts package downloads from a hidden, sandboxed frame instead of the page.
 *
 * Microsoft serves package files over plain http only (https on its download
 * hosts answers with another company's certificate). When an https page
 * opens an http file itself, Chrome counts the download as mixed content and
 * drops it without any message, on Android and desktop alike: the button
 * appears to work and nothing arrives. Opened from a sandboxed frame, whose
 * origin is opaque, the same file is an ordinary insecure download instead:
 * Chrome asks whether to keep it (a Keep dialog on Android; on desktop an
 * "Insecure download blocked" entry with Download insecure file) and the
 * visitor decides. Download managers capture it either way.
 *
 * The frame is public/download-frame.html. If it cannot load (an old service
 * worker, a blocked header) or does not confirm a request, the caller falls
 * back to opening the file from the page.
 */

const FRAME_URL = '/download-frame.html';
const READY_TIMEOUT_MS = 4000;
const ACK_TIMEOUT_MS = 600;

type FrameMessage =
  | { type: 'danstore:download-frame-ready' }
  | { type: 'danstore:download-started'; url: string };

let frame: HTMLIFrameElement | null = null;
let ready: Promise<boolean> | null = null;

const isFrameMessage = (data: unknown): data is FrameMessage =>
  !!data && typeof data === 'object' && typeof (data as { type?: unknown }).type === 'string';

/** Loads the frame ahead of the first click; resolves to whether it is usable. */
export const prepareDownloadFrame = (): Promise<boolean> => {
  if (ready) return ready;
  ready = new Promise<boolean>((resolve) => {
    if (typeof document === 'undefined' || !document.body) return resolve(false);
    const el = document.createElement('iframe');
    // No allow-same-origin: the opaque origin is the point.
    el.setAttribute('sandbox', 'allow-scripts allow-top-navigation allow-downloads');
    el.setAttribute('aria-hidden', 'true');
    el.tabIndex = -1;
    el.title = 'Download helper';
    el.style.cssText = 'position:absolute;width:0;height:0;border:0;visibility:hidden';

    const finish = (ok: boolean) => {
      window.clearTimeout(timer);
      window.removeEventListener('message', onMessage);
      if (ok) frame = el;
      else el.remove();
      resolve(ok);
    };
    const onMessage = (event: MessageEvent) => {
      if (event.source === el.contentWindow && isFrameMessage(event.data) && event.data.type === 'danstore:download-frame-ready') {
        finish(true);
      }
    };
    const timer = window.setTimeout(() => finish(false), READY_TIMEOUT_MS);
    window.addEventListener('message', onMessage);
    el.src = FRAME_URL;
    document.body.appendChild(el);
  });
  return ready;
};

/**
 * Asks the frame to open `url` in this tab. Resolves to true once the frame
 * confirms, false when the frame is unavailable or stays silent.
 */
export const openViaDownloadFrame = async (url: string): Promise<boolean> => {
  if (!(await prepareDownloadFrame()) || !frame?.contentWindow) return false;
  const target = frame.contentWindow;
  return new Promise<boolean>((resolve) => {
    const done = (ok: boolean) => {
      window.clearTimeout(timer);
      window.removeEventListener('message', onMessage);
      resolve(ok);
    };
    const onMessage = (event: MessageEvent) => {
      if (event.source === target && isFrameMessage(event.data) && event.data.type === 'danstore:download-started' && event.data.url === url) {
        done(true);
      }
    };
    const timer = window.setTimeout(() => done(false), ACK_TIMEOUT_MS);
    window.addEventListener('message', onMessage);
    // The frame's origin is opaque, so there is no origin to target; the
    // message is only a public Microsoft URL.
    target.postMessage({ type: 'danstore:download', url }, '*');
  });
};
