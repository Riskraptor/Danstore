import { createRoot } from "react-dom/client";
import { HelmetProvider } from "react-helmet-async";
import App from "./App.tsx";
import "./index.css";
import { initErrorTracking } from "./lib/sentry";
import { ErrorBoundary } from "./components/ErrorBoundary";

// Initialize error tracking
initErrorTracking();

createRoot(document.getElementById("root")!).render(
    <ErrorBoundary>
        <HelmetProvider>
            <App />
        </HelmetProvider>
    </ErrorBoundary>
);
