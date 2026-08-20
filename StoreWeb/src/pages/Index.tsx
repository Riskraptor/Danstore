import { lazy, Suspense } from 'react';
import { useLocation, useNavigate, useParams } from 'react-router-dom';
import Header from '@/components/Header';
import Footer from '@/components/Footer';
import { SEO } from '@/components/SEO';
import { Loader } from '@/components/ui/Loader';

// Per-tool page metadata: gives each tool route a distinct, crawlable H1 and
// unique SEO title/description/canonical (instead of every route sharing one).
const TOOL_META: Record<string, { h1: string; intro: string; title: string; description: string; path: string }> = {
  search: {
    h1: 'DanStore — Windows app & package explorer',
    intro: 'Search the Microsoft Store catalogue, then inspect package details and identifiers.',
    title: 'DanStore — Independent Windows App Explorer & Package Tools',
    description: 'Search Windows apps, look up package details, resolve Product IDs, and find official sources. An independent Windows app discovery and package-information platform.',
    path: '/',
  },
  packages: {
    h1: 'Package lookup',
    intro: 'List the packages Microsoft publishes for an app, with type, architecture, version and size.',
    title: 'Windows Package Lookup',
    description: 'Look up Windows app package details: package family name, type, architecture (x64/ARM64/x86) and version, with links to official sources.',
    path: '/packages',
  },
  query: {
    h1: 'Product query',
    intro: 'Look up an app’s publisher, description and identifiers from its Product ID.',
    title: 'Windows App Product Query',
    description: 'Query a Microsoft Store Product ID to view an app’s publisher, description and identifiers.',
    path: '/query',
  },
  convert: {
    h1: 'ID converter',
    intro: 'Translate between Microsoft Store identifier formats.',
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
    <Loader />
  </div>
);

const Index = () => {
  const location = useLocation();
  const navigate = useNavigate();
  const { id } = useParams();

  // Determine active tab based on path
  const path = location.pathname;
  let activeTab = 'search';
  if (path.startsWith('/packages')) activeTab = 'packages';
  else if (path.startsWith('/query') || path.startsWith('/product')) activeTab = 'query';
  else if (path.startsWith('/convert')) activeTab = 'convert';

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
      <div className="app-backdrop" aria-hidden="true" />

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
