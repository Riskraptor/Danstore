import { useState } from 'react';
import { Search, Loader2, Star, User, Package, Monitor, Gamepad2, Smartphone, Glasses, Users, Cpu } from 'lucide-react';
import { Button } from './ui/button';
import { Input } from './ui/input';
import { useSearch } from '@/hooks/useStoreApi';
import { DEVICE_FAMILIES, type DeviceFamily, type SearchResult } from '@/services/api';

interface SearchTabProps {
  onViewProduct: (productId: string) => void;
  onViewPackages: (productId: string) => void;
}

const iconMap: Record<string, React.ElementType> = {
  Monitor, Gamepad2, Smartphone, Glasses, Users, Cpu
};

const SearchTab = ({ onViewProduct, onViewPackages }: SearchTabProps) => {
  const [query, setQuery] = useState('');
  const [searchQuery, setSearchQuery] = useState('');
  const [family, setFamily] = useState<DeviceFamily>('Desktop');

  const { data, isLoading, error, refetch } = useSearch(searchQuery, family);

  const handleSubmit = (e: React.FormEvent) => {
    e.preventDefault();
    if (query.trim()) setSearchQuery(query.trim());
  };

  return (
    <div className="space-y-6 animate-fade-in-up">
      {/* Hero */}
      <div className="text-center space-y-3">
        <div className="inline-flex items-center gap-1.5 px-3 py-1 rounded-full bg-accent/20 text-accent text-xs font-medium">
          <Search className="h-3 w-3" />
          Product Search
        </div>
        <h2 className="text-2xl md:text-3xl font-bold">
          Search <span className="text-gradient">Microsoft Store</span>
        </h2>
        <p className="text-sm text-muted-foreground max-w-lg mx-auto">
          Find apps, games, movies, and more across all device families
        </p>
      </div>

      {/* Form */}
      <form onSubmit={handleSubmit} className="max-w-xl mx-auto space-y-4">
        <div className="flex gap-2">
          <div className="relative flex-1">
            <Search className="absolute left-3 top-1/2 h-4 w-4 -translate-y-1/2 text-muted-foreground" />
            <Input
              type="text"
              placeholder="Search apps, games..."
              value={query}
              onChange={(e) => setQuery(e.target.value)}
              className="h-10 pl-9"
            />
          </div>
          <Button type="submit" variant="gradient" size="lg" disabled={isLoading || !query.trim()}>
            {isLoading ? <Loader2 className="h-4 w-4 animate-spin" /> : <Search className="h-4 w-4" />}
          </Button>
        </div>

        {/* Device Filters */}
        <div className="flex flex-wrap gap-1.5 justify-center">
          {DEVICE_FAMILIES.map((device) => {
            const Icon = iconMap[device.icon] || Package;
            const isActive = family === device.id;
            return (
              <button
                key={device.id}
                type="button"
                onClick={() => setFamily(device.id)}
                className={`flex items-center gap-1.5 rounded-full px-3 py-1.5 text-xs font-medium transition-all ${isActive
                  ? 'bg-gradient-primary text-primary-foreground shadow-md'
                  : 'bg-card border border-border text-muted-foreground hover:text-foreground hover:border-primary/30'
                  }`}
              >
                <Icon className="h-3 w-3" />
                {device.label}
              </button>
            );
          })}
        </div>
      </form>

      {/* Error */}
      {error && (
        <div className="max-w-xl mx-auto rounded-lg border border-destructive/30 bg-destructive/10 p-4 text-center text-sm">
          <p className="text-destructive">Failed to search. Please try again.</p>
          <Button variant="ghost" size="sm" onClick={() => refetch()} className="mt-2">Retry</Button>
        </div>
      )}

      {/* Empty State */}
      {!searchQuery && !isLoading && (
        <div className="text-center py-12 animate-fade-in">
          <div className="h-20 w-20 mx-auto rounded-full bg-primary/10 flex items-center justify-center mb-4">
            <Search className="h-8 w-8 text-primary" />
          </div>
          <p className="text-muted-foreground">Enter a search term to find products</p>
        </div>
      )}

      {/* Loading */}
      {isLoading && (
        <div className="text-center py-12">
          <Loader2 className="h-8 w-8 animate-spin text-primary mx-auto" />
          <p className="text-sm text-muted-foreground mt-3">Searching...</p>
        </div>
      )}

      {/* Results */}
      {data && !isLoading && (
        <div className="space-y-4 animate-fade-in-up">
          <p className="text-center text-sm text-muted-foreground">
            Found <span className="font-medium text-foreground">{data.totalResults}</span> results
          </p>

          {data.results.length > 0 ? (
            <div className="grid gap-3 grid-cols-2 sm:grid-cols-3 md:grid-cols-4 lg:grid-cols-5 xl:grid-cols-6">
              {data.results.map((product: SearchResult, idx: number) => (
                <div
                  key={product.productId}
                  className="group rounded-lg border border-border bg-card p-2 transition-all hover:border-primary/50 hover:shadow-md animate-fade-in flex flex-col"
                  style={{ animationDelay: `${idx * 30}ms` }}
                >
                  <div className="aspect-[16/10] rounded-md bg-muted/50 overflow-hidden mb-2 relative">
                    {product.thumbnail ? (
                      <img
                        src={product.thumbnail}
                        alt={product.title}
                        className="h-full w-full object-contain p-1 transition-transform group-hover:scale-105"
                        loading="lazy"
                      />
                    ) : (
                      <div className="flex h-full w-full items-center justify-center">
                        <Package className="h-8 w-8 text-muted-foreground/20" />
                      </div>
                    )}
                    {product.averageRating && (
                      <div className="absolute top-1 right-1 bg-black/60 backdrop-blur-sm px-1.5 py-0.5 rounded text-[10px] text-white flex items-center gap-0.5">
                        <Star className="h-2.5 w-2.5 fill-current text-yellow-400" />
                        {product.averageRating.toFixed(1)}
                      </div>
                    )}
                  </div>

                  <div className="flex-1 min-w-0">
                    <h3 className="font-semibold text-xs leading-tight line-clamp-2 group-hover:text-primary transition-colors mb-1" title={product.title}>
                      {product.title}
                    </h3>
                    {product.developer && (
                      <p className="text-[10px] text-muted-foreground truncate mb-1.5" title={product.developer}>
                        {product.developer}
                      </p>
                    )}
                  </div>

                  <div className="mt-auto pt-2 grid grid-cols-2 gap-1.5">
                    <Button
                      onClick={() => onViewProduct(product.productId)}
                      className="h-7 text-[10px] px-0"
                      variant="outline"
                    >
                      Details
                    </Button>
                    <Button
                      onClick={() => onViewPackages(product.productId)}
                      className="h-7 text-[10px] px-0"
                      variant="secondary"
                    >
                      Get
                    </Button>
                  </div>
                </div>
              ))}
            </div>
          ) : (
            <div className="text-center py-12">
              <Package className="h-10 w-10 mx-auto mb-3 text-muted-foreground/30" />
              <p className="text-sm text-muted-foreground">No results found</p>
            </div>
          )}
        </div>
      )}
    </div>
  );
};

export default SearchTab;
