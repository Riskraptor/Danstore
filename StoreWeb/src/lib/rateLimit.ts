/**
 * Single source of truth for the "you are rate limited" state.
 *
 * The server is what actually enforces the limit — it returns 429 and this
 * module simply remembers when the limit is due to reset. Keeping that in one
 * place means the UI shows one countdown instead of a new toast per rejected
 * request, and the countdown survives a page reload.
 */

const STORAGE_KEY = 'danstore:rate-limited-until';
const MAX_WINDOW_SECONDS = 60 * 60; // ignore implausible Retry-After values

type Listener = (until: number) => void;

const listeners = new Set<Listener>();
let limitedUntil = 0;

const readStored = (): number => {
  try {
    const raw = window.localStorage.getItem(STORAGE_KEY);
    const parsed = raw ? Number(raw) : 0;
    return Number.isFinite(parsed) ? parsed : 0;
  } catch {
    return 0;
  }
};

const writeStored = (value: number) => {
  try {
    if (value > Date.now()) {
      window.localStorage.setItem(STORAGE_KEY, String(value));
    } else {
      window.localStorage.removeItem(STORAGE_KEY);
    }
  } catch {
    // Storage can be unavailable (private mode, blocked cookies); the
    // in-memory value still works for this page view.
  }
};

if (typeof window !== 'undefined') {
  limitedUntil = readStored();
  // Keep multiple tabs in sync.
  window.addEventListener('storage', (e) => {
    if (e.key !== STORAGE_KEY) return;
    limitedUntil = readStored();
    listeners.forEach((l) => l(limitedUntil));
  });
}

/** Milliseconds remaining, or 0 when not limited. */
export const rateLimitRemainingMs = () => Math.max(0, limitedUntil - Date.now());

export const isRateLimited = () => rateLimitRemainingMs() > 0;

/** Seconds remaining, rounded up, or 0 when not limited. */
export const rateLimitRemainingSeconds = () => Math.ceil(rateLimitRemainingMs() / 1000);

/** Records a limit reported by the server. Never shortens an active window. */
export const setRateLimited = (retryAfterSeconds: number) => {
  const seconds = Number.isFinite(retryAfterSeconds) && retryAfterSeconds > 0
    ? Math.min(retryAfterSeconds, MAX_WINDOW_SECONDS)
    : 60;
  const until = Date.now() + seconds * 1000;
  if (until <= limitedUntil) return;
  limitedUntil = until;
  writeStored(limitedUntil);
  listeners.forEach((l) => l(limitedUntil));
};

/** Clears the window once it has elapsed. */
export const clearRateLimit = () => {
  limitedUntil = 0;
  writeStored(0);
  listeners.forEach((l) => l(0));
};

export const subscribeRateLimit = (listener: Listener) => {
  listeners.add(listener);
  // Returns void, not Set.delete's boolean, so it is usable directly as a
  // React effect cleanup.
  return () => {
    listeners.delete(listener);
  };
};
