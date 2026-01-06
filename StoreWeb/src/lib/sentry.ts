// Sentry Error Tracking Configuration
// To enable: Add VITE_SENTRY_DSN to your environment variables

interface SentryConfig {
    dsn: string | undefined;
    environment: string;
    enabled: boolean;
}

export const sentryConfig: SentryConfig = {
    dsn: import.meta.env.VITE_SENTRY_DSN,
    environment: import.meta.env.VITE_ENVIRONMENT || import.meta.env.MODE || 'production',
    enabled: !!import.meta.env.VITE_SENTRY_DSN,
};

// Lightweight error tracking (no external dependencies required)
// If you want full Sentry, install @sentry/react and uncomment below
export const initErrorTracking = () => {
    if (!sentryConfig.enabled) {
        console.log('[DanStore] Error tracking disabled (no VITE_SENTRY_DSN set)');
        return;
    }

    // Global error handler
    window.addEventListener('error', (event) => {
        console.error('[DanStore Error]', {
            message: event.message,
            filename: event.filename,
            lineno: event.lineno,
            colno: event.colno,
            error: event.error,
        });

        // Send to Sentry if configured (manual beacon)
        if (sentryConfig.dsn) {
            const errorData = {
                message: event.message,
                filename: event.filename,
                lineno: event.lineno,
                environment: sentryConfig.environment,
                timestamp: new Date().toISOString(),
                userAgent: navigator.userAgent,
                url: window.location.href,
            };

            // Log for now - replace with actual Sentry SDK if needed
            console.log('[Sentry] Would report:', errorData);
        }
    });

    // Unhandled promise rejection handler
    window.addEventListener('unhandledrejection', (event) => {
        console.error('[DanStore Unhandled Promise]', event.reason);
    });

    console.log(`[DanStore] Error tracking initialized (${sentryConfig.environment})`);
};

// Optional: Full Sentry integration
// Uncomment and install @sentry/react if you want full Sentry features
/*
import * as Sentry from '@sentry/react';

export const initSentry = () => {
  if (sentryConfig.dsn) {
    Sentry.init({
      dsn: sentryConfig.dsn,
      environment: sentryConfig.environment,
      integrations: [
        Sentry.browserTracingIntegration(),
      ],
      tracesSampleRate: 0.1, // 10% of transactions
      replaysSessionSampleRate: 0.1,
      replaysOnErrorSampleRate: 1.0,
    });
  }
};
*/

export default { initErrorTracking, sentryConfig };
