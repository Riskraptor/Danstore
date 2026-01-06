import { Toaster } from "@/components/ui/toaster";
import { Toaster as Sonner } from "@/components/ui/sonner";
import { TooltipProvider } from "@/components/ui/tooltip";
import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { BrowserRouter, Routes, Route } from "react-router-dom";
import { SessionProvider } from "@/contexts/SessionContext";
import { ThemeProvider } from "@/contexts/ThemeContext";
import { SEO } from "@/components/SEO";
import { AppShell } from "@/components/AppShell";
import Index from "./pages/Index";
import { BulkTab } from "./pages/BulkTab";
import NotFound from "./pages/NotFound";

import { AutoUpdate } from "@/components/AutoUpdate";
import { InstallPrompt } from "@/components/InstallPrompt";

const queryClient = new QueryClient();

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
          <BrowserRouter>
            <AppShell>
              <Routes>
                <Route path="/" element={<Index />} />
                <Route path="/bulk" element={<BulkTab />} />
                <Route path="/packages" element={<Index />} />
                <Route path="/packages/:id" element={<Index />} />
                <Route path="/query" element={<Index />} />
                <Route path="/product/:id" element={<Index />} />
                <Route path="/convert" element={<Index />} />
                {/* ADD ALL CUSTOM ROUTES ABOVE THE CATCH-ALL "*" ROUTE */}
                <Route path="*" element={<NotFound />} />
              </Routes>
            </AppShell>
          </BrowserRouter>
        </TooltipProvider>
      </SessionProvider>
    </QueryClientProvider>
  </ThemeProvider>
);

export default App;

