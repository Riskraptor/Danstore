import { lazy, Suspense, useEffect, useRef } from 'react';
import { useLocation, useNavigate, useParams } from 'react-router-dom';
import Header from '@/components/Header';
import Footer from '@/components/Footer';
import { Loader2 } from 'lucide-react';
import { useDonation } from '@/contexts/DonationContext';
import { SEO } from '@/components/SEO';

// Per-tool page metadata: gives each tool route a distinct, crawlable H1 and
// unique SEO title/description/canonical (instead of every route sharing one).
const TOOL_META: Record<string, { h1: string; intro: string; title: string; description: string; path: string }> = {
  search: {
    h1: 'DanStore — Independent Windows App Explorer & Package Tools',
    intro: 'Search Windows applications, inspect package details, and find links to official sources. DanStore is an independent tool and does not host application files.',
    title: 'DanStore — Independent Windows App Explorer & Package Tools',
    description: 'Search Windows apps, look up package details, resolve Product IDs, and find official sources. An independent Windows app discovery and package-information platform.',
    path: '/',
  },
  packages: {
    h1: 'Windows Package Lookup',
    intro: 'Look up downloadable package information for a Windows app — package family name, type, architecture (x64, ARM64, x86), and version — sourced from Microsoft.',
    title: 'Windows Package Lookup',
    description: 'Look up Windows app package details: package family name, type, architecture (x64/ARM64/x86) and version, with links to official sources.',
    path: '/packages',
  },
  query: {
    h1: 'Windows App Product Query',
    intro: 'Retrieve details for a specific Microsoft Store Product ID — publisher, description, and identifiers.',
    title: 'Windows App Product Query',
    description: 'Query a Microsoft Store Product ID to view an app’s publisher, description and identifiers.',
    path: '/query',
  },
  convert: {
    h1: 'Microsoft Store ID Converter',
    intro: 'Convert between Microsoft Store identifier formats such as Product ID and Package Family Name.',
    title: 'Microsoft Store ID Converter',
    description: 'Convert between Microsoft Store identifier formats — Product ID, Package Family Name and more.',
    path: '/convert',
  },
};

// Code-split the tab components so the initial bundle is smaller.
const SearchTab = lazy(() => import('@/components/SearchTab'));
const PackagesTab = lazy(() => import('@/components/PackagesTab'));
const QueryTab = lazy(() => import('@/components/QueryTab'));
const ConvertTab = lazy(() => import('@/components/ConvertTab'));

const TabFallback = () => (
  <div className="flex items-center justify-center py-16">
    <Loader2 className="h-8 w-8 animate-spin text-primary" />
  </div>
);

const Index = () => {
  const location = useLocation();
  const navigate = useNavigate();
  const { id } = useParams();
  const { openDonation, isDonationOpen } = useDonation();
  const donationWasOpenRef = useRef(false);

  // Determine active tab based on path
  const path = location.pathname;
  let activeTab = 'search';
  if (path.startsWith('/packages')) activeTab = 'packages';
  else if (path.startsWith('/query') || path.startsWith('/product')) activeTab = 'query';
  else if (path.startsWith('/convert')) activeTab = 'convert';

  useEffect(() => {
    if (path === '/donation' || path === '/donate') {
      openDonation('route');
    }
  }, [path, openDonation]);

  // When the modal opened from a /donate deep link is closed, leave the
  // donate URL too — otherwise a refresh unexpectedly reopens the modal.
  useEffect(() => {
    if (donationWasOpenRef.current && !isDonationOpen && (path === '/donation' || path === '/donate')) {
      navigate('/', { replace: true });
    }
    donationWasOpenRef.current = isDonationOpen;
  }, [isDonationOpen, path, navigate]);

  const handleViewPackages = (productId: string, type: string = 'ProductId') => {
    navigate(`/packages/${productId}?type=${type}`);
  };

  const handleViewProduct = (productId: string) => {
    navigate(`/product/${productId}`);
  };

  const renderContent = () => {
    switch (activeTab) {
      case 'packages':
        return <PackagesTab initialProductId={id} />;
      case 'search':
        return <SearchTab onViewProduct={handleViewProduct} onViewPackages={handleViewPackages} />;
      case 'query':
        return <QueryTab onViewPackages={handleViewPackages} initialProductId={id} />;
      case 'convert':
        return <ConvertTab />;
      default:
        return <SearchTab onViewProduct={handleViewProduct} onViewPackages={handleViewPackages} />;
    }
  };

  return (
    <div className="min-h-screen flex flex-col bg-background mobile-scroll">
      {/* Subtle background glow */}
      <div className="fixed inset-0 overflow-hidden pointer-events-none">
        <div className="absolute -top-40 -left-40 w-80 h-80 bg-primary/5 rounded-full blur-3xl" />
        <div className="absolute top-1/2 -right-40 w-80 h-80 bg-accent/5 rounded-full blur-3xl" />
      </div>

      <Header />

      <main className="flex-1 container py-4 sm:py-8 relative">
        {(() => {
          const meta = TOOL_META[activeTab] ?? TOOL_META.search;
          return (
            <>
              <SEO title={meta.title} description={meta.description} path={meta.path} />
              <div className="mb-5 sm:mb-6">
                <h1 className="text-xl sm:text-2xl font-bold tracking-tight text-foreground">{meta.h1}</h1>
                <p className="mt-1 text-sm text-muted-foreground max-w-2xl">{meta.intro}</p>
              </div>
            </>
          );
        })()}
        <Suspense fallback={<TabFallback />}>
          {renderContent()}
        </Suspense>
      </main>

      <Footer />
    </div>
  );
};

export default Index;
