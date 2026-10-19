// Error tracking with Sentry. Off unless VITE_SENTRY_DSN is set at build
// time; when it is, the SDK loads as its own chunk after start-up, so it
// never delays the first render and costs nothing when tracking is off.
// Errors only: no performance tracing, no session replay, no personal data.

type SentryModule = typeof import('./sentryClient');

export const sentryConfig = {
  dsn: import.meta.env.VITE_SENTRY_DSN,
  environment: import.meta.env.VITE_ENVIRONMENT || import.meta.env.MODE || 'production',
  enabled: !!import.meta.env.VITE_SENTRY_DSN,
};

let sentry: Promise<SentryModule | null> | null = null;

// Noise that says nothing about DanStore's own code: browser quirks,
// extensions, aborted or offline requests, and the rate limit (expected).
const IGNORE_ERRORS: (string | RegExp)[] = [
  'ResizeObserver loop limit exceeded',
  'ResizeObserver loop completed with undelivered notifications',
  'Network Error',
  'Load failed',
  'Failed to fetch',
  'AbortError',
  'canceled',
  'Rate limit reached',
  /^Request failed with status code (4\d\d)$/,
];

const DENY_URLS = [/extensions\//i, /^chrome(-extension)?:\/\//i, /^moz-extension:\/\//i, /^safari-(web-)?extension:\/\//i];

export const initErrorTracking = () => {
  if (!sentryConfig.enabled || sentry) return;

  // Errors thrown before the SDK has loaded are held and sent once it has.
  const early: unknown[] = [];
  const onError = (e: ErrorEvent) => early.push(e.error ?? e.message);
  const onRejection = (e: PromiseRejectionEvent) => early.push(e.reason);
  window.addEventListener('error', onError);
  window.addEventListener('unhandledrejection', onRejection);

  sentry = import('./sentryClient')
    .then((Sentry) => {
      Sentry.init({
        dsn: sentryConfig.dsn,
        environment: sentryConfig.environment,
        release: import.meta.env.VITE_RELEASE,
        sendDefaultPii: false,
        tracesSampleRate: 0,
        ignoreErrors: IGNORE_ERRORS,
        denyUrls: DENY_URLS,
      });
      return Sentry;
    })
    .catch((error) => {
      // A blocked or failed chunk must never break the app.
      console.warn('[DanStore] Error tracking unavailable:', error);
      return null;
    })
    .finally(() => {
      window.removeEventListener('error', onError);
      window.removeEventListener('unhandledrejection', onRejection);
    });

  void sentry.then((Sentry) => early.forEach((error) => Sentry?.captureException(error)));
};

/** Reports a caught error (for example from an error boundary). */
export const reportError = (error: unknown, context?: Record<string, unknown>) => {
  void sentry?.then((Sentry) => Sentry?.captureException(error, context ? { extra: context } : undefined));
};
