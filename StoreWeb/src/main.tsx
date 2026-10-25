import { createRoot } from "react-dom/client";
import { HelmetProvider } from "react-helmet-async";
import App from "./App.tsx";
// Self-hosted, so text never waits on a third-party font server. Each file
// only covers some scripts (unicode-range): browsers fetch what a page uses.
import "@fontsource/ibm-plex-sans/400.css";
import "@fontsource/ibm-plex-sans/500.css";
import "@fontsource/ibm-plex-sans/600.css";
import "@fontsource/ibm-plex-mono/400.css";
import "@fontsource/ibm-plex-mono/500.css";
import "./index.css";
import { initErrorTracking } from "./lib/sentry";
import { ErrorBoundary } from "./components/ErrorBoundary";

// Initialize error tracking
initErrorTracking();

// Offline support and faster repeat visits. Browsers with service workers
// blocked (privacy settings, some in-app browsers) reject the registration;
// the site works without it, so that is not an error.
if (import.meta.env.PROD && 'serviceWorker' in navigator) {
    window.addEventListener('load', () => {
        navigator.serviceWorker.register('/sw.js', { scope: '/' }).catch(() => {});
    });
}

createRoot(document.getElementById("root")!).render(
    <ErrorBoundary>
        <HelmetProvider>
            <App />
        </HelmetProvider>
    </ErrorBoundary>
);
