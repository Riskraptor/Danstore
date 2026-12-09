import { createRoot, hydrateRoot } from "react-dom/client";
import { HelmetProvider } from "react-helmet-async";
import App from "./App.tsx";
// Text uses the system's own fonts (Segoe UI on Windows, as in
// the desktop app), so there is no font to download and nothing shifts when
// one arrives. tailwind.config.ts lists the stacks.
import "./index.css";
import { initErrorTracking } from "./lib/sentry";
import { ErrorBoundary } from "./components/ErrorBoundary";
import { PRERENDERED_ATTR, canHydrate } from "./lib/hydration";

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

const container = document.getElementById("root")!;
const app = (
    <ErrorBoundary>
        <HelmetProvider>
            <App />
        </HelmetProvider>
    </ErrorBoundary>
);

// Pages rendered at build time keep their HTML: React attaches to it instead
// of drawing the page again. Everything else (the app shell, server-rendered
// app pages, another page's HTML) is drawn from scratch, replacing #root.
if (canHydrate(container.getAttribute(PRERENDERED_ATTR), window.location.pathname, window.location.search)) {
    hydrateRoot(container, app);
} else {
    createRoot(container).render(app);
}
