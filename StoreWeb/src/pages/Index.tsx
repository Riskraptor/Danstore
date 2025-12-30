import { useState } from 'react';
import Header from '@/components/Header';
import Footer from '@/components/Footer';
import PackagesTab from '@/components/PackagesTab';
import SearchTab from '@/components/SearchTab';
import QueryTab from '@/components/QueryTab';
import ConvertTab from '@/components/ConvertTab';

type TabType = 'packages' | 'search' | 'query' | 'convert';

const Index = () => {
  const [activeTab, setActiveTab] = useState<TabType>('search');
  const [selectedProductId, setSelectedProductId] = useState<string | undefined>(undefined);

  const handleViewPackages = (productId: string) => {
    setSelectedProductId(productId);
    setActiveTab('packages');
  };

  const handleViewProduct = (productId: string) => {
    setSelectedProductId(productId);
    setActiveTab('query');
  };

  const renderContent = () => {
    switch (activeTab) {
      case 'packages':
        return <PackagesTab initialProductId={selectedProductId} />;
      case 'search':
        return <SearchTab onViewProduct={handleViewProduct} onViewPackages={handleViewPackages} />;
      case 'query':
        return <QueryTab onViewPackages={handleViewPackages} initialProductId={selectedProductId} />;
      case 'convert':
        return <ConvertTab />;
      default:
        return <PackagesTab initialProductId={selectedProductId} />;
    }
  };

  return (
    <div className="min-h-screen flex flex-col bg-background">
      {/* Subtle background glow */}
      <div className="fixed inset-0 overflow-hidden pointer-events-none">
        <div className="absolute -top-40 -left-40 w-80 h-80 bg-primary/5 rounded-full blur-3xl" />
        <div className="absolute top-1/2 -right-40 w-80 h-80 bg-accent/5 rounded-full blur-3xl" />
      </div>

      <Header activeTab={activeTab} onTabChange={setActiveTab} />

      <main className="flex-1 container py-8 relative">
        {renderContent()}
      </main>

      <Footer />
    </div>
  );
};

export default Index;
