import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { Suspense, lazy, useEffect, useState, type ReactNode } from "react";
import { BrowserRouter, Navigate, Routes, Route } from "react-router-dom";
import { SessionProvider } from "@/contexts/SessionContext";
import { ThemeProvider } from "@/contexts/ThemeContext";
import { RegionProvider } from "@/contexts/RegionContext";
import { SiteSchema } from "@/components/SEO";
import { AppShell } from "@/components/AppShell";
import { DonationProvider } from "@/contexts/DonationContext";
import Index from "./pages/Index";
import NotFound from "./pages/NotFound";
import { AutoUpdate } from "@/components/AutoUpdate";
import { InstallPrompt } from "@/components/InstallPrompt";
import { ScrollToTop } from "@/components/ScrollToTop";
import { AppPopup } from "@/components/AppPopup";
import { onNotice } from "@/lib/notify";

// Every page ships in the main bundle on purpose. Code-split chunks were a
// second download each page depended on: when one failed (flaky mobile data,
// or Googlebot skipping a resource), the page rendered the "Could not finish
// loading" screen, which Google indexes as a Soft 404.
import About from "./pages/legal/About";
import Privacy from "./pages/legal/Privacy";
import Terms from "./pages/legal/Terms";
import Disclaimer from "./pages/legal/Disclaimer";
import Copyright from "./pages/legal/Copyright";
import Contact from "./pages/legal/Contact";
import AffiliateDisclosure from "./pages/legal/AffiliateDisclosure";
import GuidesIndex from "./pages/guides/GuidesIndex";
import GuidePage from "./pages/guides/GuidePage";
import Donate from "./pages/Donate";
import Feedback from "./pages/Feedback";
import WindowsApp from "./pages/WindowsApp";
import Watch from "./pages/Watch";

const queryClient = new QueryClient({
  defaultOptions: {
    queries: {
      retry: (failureCount, error) => {
        // Never retry a rate-limited request: the window is server-side, so
        // retrying only produces more rejections. Covers both the server's 429
        // and the request blocked locally while the window is still open.
        const e = error as { response?: { status?: number }; status?: number } | null;
        if (e?.response?.status === 429 || e?.status === 429) return false;
        return failureCount < 3;
      },
      refetchOnWindowFocus: false, // Prevent refetching when user switches tabs (good for rate limits)
    },
    mutations: {
      retry: false, // Don't retry mutations by default
    }
  },
});

// The toaster loads with the first notice ("Link copied"), not with the page.
// If its chunk cannot be fetched the notice is skipped; the page carries on.
const Toasts = lazy(() =>
  import("@/components/Toasts").catch(() => ({ default: (): JSX.Element | null => null }))
);

const Notices = () => {
  const [wanted, setWanted] = useState(false);
  useEffect(() => onNotice(() => setWanted(true)), []);
  return wanted ? (
    <Suspense fallback={null}>
      <Toasts />
    </Suspense>
  ) : null;
};

/**
 * Every route, inside the router the caller supplies: BrowserRouter in the
 * browser, StaticRouter when pages are rendered to HTML at build time
 * (src/prerender.tsx).
 */
export const AppRoutes = () => {
  return (
    <DonationProvider>
      <AppShell>
        <Routes>
          <Route path="/" element={<Index />} />
          <Route path="/packages" element={<Index />} />
          <Route path="/packages/:id" element={<Index />} />
          <Route path="/query" element={<Index />} />
          <Route path="/product/:id" element={<Index />} />
          <Route path="/convert" element={<Index />} />
          {/* Donation is a standalone page. /donation and /dmca are old
              addresses: the server redirects them (vercel.json), and these
              cover visits the service worker answers. */}
          <Route path="/donate" element={<Donate />} />
          <Route path="/windows" element={<WindowsApp />} />
          <Route path="/feedback" element={<Feedback />} />
          <Route path="/donation" element={<Navigate to="/donate" replace />} />
          {/* A trailer, as the Windows app opens it. The player's own
              code (hls.js) loads only when a trailer plays. */}
          <Route path="/watch/:productId/:n" element={<Watch />} />
          <Route path="/user/:id" element={<Index />} />
          <Route path="/users/:id" element={<Index />} />

          {/* Static, crawlable content pages */}
          <Route path="/about" element={<About />} />
          <Route path="/contact" element={<Contact />} />
          <Route path="/privacy" element={<Privacy />} />
          <Route path="/terms" element={<Terms />} />
          <Route path="/disclaimer" element={<Disclaimer />} />
          <Route path="/copyright" element={<Copyright />} />
          <Route path="/dmca" element={<Navigate to="/copyright" replace />} />
          <Route path="/affiliate-disclosure" element={<AffiliateDisclosure />} />
          <Route path="/guides" element={<GuidesIndex />} />
          <Route path="/guides/:slug" element={<GuidePage />} />

          {/* ADD ALL CUSTOM ROUTES ABOVE THE CATCH-ALL "*" ROUTE */}
          <Route path="*" element={<NotFound />} />
        </Routes>
      </AppShell>
    </DonationProvider>
  );
};

/** Providers and app-wide pieces that sit outside the router. */
export const AppProviders = ({ children }: { children: ReactNode }) => (
  <ThemeProvider>
    <QueryClientProvider client={queryClient}>
      <RegionProvider>
        <SessionProvider>
          <SiteSchema />
          <AutoUpdate />
          <InstallPrompt />
          <Notices />
          {children}
        </SessionProvider>
      </RegionProvider>
    </QueryClientProvider>
  </ThemeProvider>
);

const App = () => (
  <AppProviders>
    <BrowserRouter>
      <ScrollToTop />
      {/* Before the page, so it comes first in the tab order. It renders
          nothing until React runs in the browser, never in build-time HTML. */}
      <AppPopup />
      <AppRoutes />
    </BrowserRouter>
  </AppProviders>
);

export default App;
