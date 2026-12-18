/// <reference types="vite/client" />
/// <reference types="vite-plugin-pwa/react" />
/// <reference types="vite-plugin-pwa/client" />

interface ImportMetaEnv {
  /** Sentry project DSN. Error tracking is off when unset. */
  readonly VITE_SENTRY_DSN?: string;
  /** Environment name reported to Sentry ("production", "staging"). */
  readonly VITE_ENVIRONMENT?: string;
  /** Release name reported to Sentry, e.g. the commit SHA. */
  readonly VITE_RELEASE?: string;
}
