import { lazy, Suspense, useEffect, useRef } from 'react';
import { useLocation, useNavigate, useParams } from 'react-router-dom';
import Header from '@/components/Header';
import Footer from '@/components/Footer';
import { Loader2 } from 'lucide-react';
import { useDonation } from '@/contexts/DonationContext';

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
        <Suspense fallback={<TabFallback />}>
          {renderContent()}
        </Suspense>
      </main>

      <Footer />
    </div>
  );
};

export default Index;
