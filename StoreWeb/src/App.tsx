import { Toaster } from "@/components/ui/toaster";
import { Toaster as Sonner, toast } from "sonner";
import { lazy, Suspense, useEffect } from "react";
import { TooltipProvider } from "@/components/ui/tooltip";
import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { BrowserRouter, Routes, Route } from "react-router-dom";
import { Loader2 } from "lucide-react";
import { SessionProvider } from "@/contexts/SessionContext";
import { ThemeProvider } from "@/contexts/ThemeContext";
import { SEO } from "@/components/SEO";
import { AppShell } from "@/components/AppShell";
import { DonationProvider } from "@/contexts/DonationContext";
import Index from "./pages/Index";
import NotFound from "./pages/NotFound";
import { AutoUpdate } from "@/components/AutoUpdate";
import { InstallPrompt } from "@/components/InstallPrompt";
import { RateLimitTimer } from "@/components/RateLimitTimer";

// Static content routes — lazy-loaded so they never weigh down the main
// tool bundle. These are the crawlable, indexable pages (trust + guides).
const About = lazy(() => import("./pages/legal/About"));
const Privacy = lazy(() => import("./pages/legal/Privacy"));
const Terms = lazy(() => import("./pages/legal/Terms"));
const Disclaimer = lazy(() => import("./pages/legal/Disclaimer"));
const Copyright = lazy(() => import("./pages/legal/Copyright"));
const Contact = lazy(() => import("./pages/legal/Contact"));
const AffiliateDisclosure = lazy(() => import("./pages/legal/AffiliateDisclosure"));
const GuidesIndex = lazy(() => import("./pages/guides/GuidesIndex"));
const GuidePage = lazy(() => import("./pages/guides/GuidePage"));
const Donate = lazy(() => import("./pages/Donate"));

const RouteFallback = () => (
  <div className="min-h-screen flex items-center justify-center bg-background">
    <Loader2 className="h-8 w-8 animate-spin text-primary" />
  </div>
);

const queryClient = new QueryClient({
  defaultOptions: {
    queries: {
      retry: (failureCount, error: any) => {
        // Don't retry on 429s
        if (error?.response?.status === 429) return false;
        // Default: retry up to 3 times
        return failureCount < 3;
      },
      refetchOnWindowFocus: false, // Prevent refetching when user switches tabs (good for rate limits)
    },
    mutations: {
      retry: false, // Don't retry mutations by default
    }
  },
});

const AppContent = () => {
  useEffect(() => {
    const handleRateLimit = (e: Event) => {
      const customEvent = e as CustomEvent;
      const retryAfter = customEvent.detail?.retryAfter || 60;
      toast.error("Rate Limit Reached", {
        description: (
          <div className="space-y-1 mt-1">
            <p>You've made too many requests.</p>
            <RateLimitTimer
              initialSeconds={retryAfter}
              className="text-destructive font-bold block"
              label="Try again in:"
            />
            <p className="text-xs opacity-80">
              Limits keep the free server alive — donations fund the upgrade to an unlimited one 💜
            </p>
          </div>
        ),
        duration: Math.max(retryAfter * 1000 > 10000 ? 10000 : retryAfter * 1000, 8000),
        icon: "🛑",
        action: {
          label: "Support ⚡",
          onClick: () =>
            window.dispatchEvent(new CustomEvent('danstore:open-donation', { detail: { entryPoint: 'limit' } })),
        },
      });
    };

    window.addEventListener('rate-limit-reached', handleRateLimit);
    return () => window.removeEventListener('rate-limit-reached', handleRateLimit);
  }, []);

  return (
    <BrowserRouter>
      <DonationProvider>
        <AppShell>
          <Suspense fallback={<RouteFallback />}>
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
          </Suspense>
        </AppShell>
      </DonationProvider>
    </BrowserRouter>
  );
};

const App = () => (
  <ThemeProvider>
    <QueryClientProvider client={queryClient}>
      <SessionProvider>
        <TooltipProvider>
          <SEO includeSiteSchema />
          <AutoUpdate />
          <InstallPrompt />
          <Toaster />
          <Sonner />
          <AppContent />
        </TooltipProvider>
      </SessionProvider>
    </QueryClientProvider>
  </ThemeProvider>
);

export default App;
