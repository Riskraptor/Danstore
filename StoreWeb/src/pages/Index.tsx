import { useState, useEffect } from 'react';
import { useLocation, useNavigate, useParams, useSearchParams } from 'react-router-dom';
import Header from '@/components/Header';
import Footer from '@/components/Footer';
import PackagesTab from '@/components/PackagesTab';
import SearchTab from '@/components/SearchTab';
import QueryTab from '@/components/QueryTab';
import ConvertTab from '@/components/ConvertTab';

const Index = () => {
  const location = useLocation();
  const navigate = useNavigate();
  const { id } = useParams();
  const [searchParams] = useSearchParams();

  // Determine active tab based on path
  const path = location.pathname;
  let activeTab = 'search';
  if (path.startsWith('/packages')) activeTab = 'packages';
  else if (path.startsWith('/query') || path.startsWith('/product')) activeTab = 'query';
  else if (path.startsWith('/convert')) activeTab = 'convert';

  // Handle internal navigation ("View Packages" button click etc)
  // Handle internal navigation ("View Packages" button click etc)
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
        // SearchTab typically handles its own internal state or URL search params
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
    <div className="min-h-screen flex flex-col bg-background">
      {/* Subtle background glow */}
      <div className="fixed inset-0 overflow-hidden pointer-events-none">
        <div className="absolute -top-40 -left-40 w-80 h-80 bg-primary/5 rounded-full blur-3xl" />
        <div className="absolute top-1/2 -right-40 w-80 h-80 bg-accent/5 rounded-full blur-3xl" />
      </div>

      <Header />

      <main className="flex-1 container py-8 relative">
        {renderContent()}
      </main>

      <Footer />
    </div>
  );
};

export default Index;
