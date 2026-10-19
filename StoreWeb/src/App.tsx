import { Toaster } from "@/components/ui/toaster";
import { Toaster as Sonner } from "sonner";
import { TooltipProvider } from "@/components/ui/tooltip";
import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { BrowserRouter, Routes, Route } from "react-router-dom";
import { SessionProvider } from "@/contexts/SessionContext";
import { ThemeProvider, useTheme } from "@/contexts/ThemeContext";
import { RegionProvider } from "@/contexts/RegionContext";
import { SEO } from "@/components/SEO";
import { AppShell } from "@/components/AppShell";
import { DonationProvider } from "@/contexts/DonationContext";
import Index from "./pages/Index";
import NotFound from "./pages/NotFound";
import { AutoUpdate } from "@/components/AutoUpdate";
import { InstallPrompt } from "@/components/InstallPrompt";
import { ScrollToTop } from "@/components/ScrollToTop";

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

// Copy confirmations and other notices, in the page's own theme and type.
const Notices = () => {
  const { resolvedTheme } = useTheme();
  return <Sonner theme={resolvedTheme} toastOptions={{ className: "font-sans" }} />;
};

const AppContent = () => {
  return (
    <BrowserRouter>
      <ScrollToTop />
      <DonationProvider>
        <AppShell>
          <Routes>
            <Route path="/" element={<Index />} />
            <Route path="/packages" element={<Index />} />
            <Route path="/packages/:id" element={<Index />} />
            <Route path="/query" element={<Index />} />
            <Route path="/product/:id" element={<Index />} />
            <Route path="/convert" element={<Index />} />
            {/* Donation is a standalone page; /donation is a legacy alias. */}
            <Route path="/donate" element={<Donate />} />
            <Route path="/donation" element={<Donate />} />
            <Route path="/user/:id" element={<Index />} />
            <Route path="/users/:id" element={<Index />} />

            {/* Static, crawlable content pages */}
            <Route path="/about" element={<About />} />
            <Route path="/contact" element={<Contact />} />
            <Route path="/privacy" element={<Privacy />} />
            <Route path="/terms" element={<Terms />} />
            <Route path="/disclaimer" element={<Disclaimer />} />
            <Route path="/copyright" element={<Copyright />} />
            {/* /dmca is an alias for the copyright/DMCA policy */}
            <Route path="/dmca" element={<Copyright />} />
            <Route path="/affiliate-disclosure" element={<AffiliateDisclosure />} />
            <Route path="/guides" element={<GuidesIndex />} />
            <Route path="/guides/:slug" element={<GuidePage />} />

            {/* ADD ALL CUSTOM ROUTES ABOVE THE CATCH-ALL "*" ROUTE */}
            <Route path="*" element={<NotFound />} />
          </Routes>
        </AppShell>
      </DonationProvider>
    </BrowserRouter>
  );
};

const App = () => (
  <ThemeProvider>
    <QueryClientProvider client={queryClient}>
      <RegionProvider>
        <SessionProvider>
          <TooltipProvider>
            <SEO includeSiteSchema />
            <AutoUpdate />
            <InstallPrompt />
            <Toaster />
            <Notices />
            <AppContent />
          </TooltipProvider>
        </SessionProvider>
      </RegionProvider>
    </QueryClientProvider>
  </ThemeProvider>
);

export default App;
