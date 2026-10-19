/// <reference types="vite/client" />
/// <reference types="vite-plugin-pwa/react" />
/// <reference types="vite-plugin-pwa/client" />

interface ImportMetaEnv {
  /**
   * Ko-fi username used only when the backend cannot be reached, so the
   * donate page can always at least link to ko-fi.com. The backend's
   * DANSTORE_KOFI_USERNAME is the source of truth.
   */
  readonly VITE_KOFI_USERNAME?: string;
  /** Sentry project DSN. Error tracking is off when unset. */
  readonly VITE_SENTRY_DSN?: string;
  /** Environment name reported to Sentry ("production", "staging"). */
  readonly VITE_ENVIRONMENT?: string;
  /** Release name reported to Sentry, e.g. the commit SHA. */
  readonly VITE_RELEASE?: string;
}
