import { Toaster } from "@/components/ui/toaster";
import { Toaster as Sonner, toast } from "sonner";
import { useEffect } from "react";
import { TooltipProvider } from "@/components/ui/tooltip";
import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { BrowserRouter, Routes, Route } from "react-router-dom";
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
          <Routes>
            <Route path="/" element={<Index />} />
            <Route path="/packages" element={<Index />} />
            <Route path="/packages/:id" element={<Index />} />
            <Route path="/query" element={<Index />} />
            <Route path="/product/:id" element={<Index />} />
            <Route path="/convert" element={<Index />} />
            <Route path="/donation" element={<Index />} />
            <Route path="/donate" element={<Index />} />
            <Route path="/user/:id" element={<Index />} />
            <Route path="/users/:id" element={<Index />} />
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
      <SessionProvider>
        <TooltipProvider>
          <SEO />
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
