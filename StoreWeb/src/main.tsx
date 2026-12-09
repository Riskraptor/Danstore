import { createRoot } from "react-dom/client";
import { HelmetProvider } from "react-helmet-async";
import App from "./App.tsx";
// Text uses the system's own fonts (Segoe UI Variable on Windows 11, as in
// the desktop app), so there is no font to download and nothing shifts when
// one arrives. tailwind.config.ts lists the stacks.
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
