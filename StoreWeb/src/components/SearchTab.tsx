import { useState, useEffect, useRef } from 'react';
import { RateLimitTimer } from './RateLimitTimer';
import { Search, Loader2, Star, Package, Monitor, Gamepad2, Smartphone, Glasses, Users, Cpu, ChevronDown } from 'lucide-react';
import { Button } from './ui/button';
import { Input } from './ui/input';
import { useSearchParams } from 'react-router-dom';
import { useSearch } from '@/hooks/useStoreApi';
import { useDebounce } from '@/hooks/useDebounce';
import { DEVICE_FAMILIES, ENVIRONMENTS, PACKAGE_FAMILIES, getApiError, type DeviceFamily, type SearchResult, type Environment, type PackageFamily } from '@/services/api';
import { useSession } from '@/contexts/SessionContext';
import { SkeletonSearchResults } from './ui/SkeletonSearchResults';
import { EmptyState, InlineLoading } from './ui/EmptyStates';

interface SearchTabProps {
  onViewProduct: (productId: string) => void;
  onViewPackages: (productId: string, type?: string) => void;
}

const iconMap: Record<string, React.ElementType> = {
  Monitor, Gamepad2, Smartphone, Glasses, Users, Cpu
};

// Curated list of high-quality apps for the "Home Dashboard"


const SearchTab = ({ onViewProduct, onViewPackages }: SearchTabProps) => {
  const { session, updateTab } = useSession();
  const [searchParams, setSearchParams] = useSearchParams();
  const urlQuery = searchParams.get('q') ?? '';
  const urlEnv = searchParams.get('environment');
  const urlPackageFamily = searchParams.get('packageFamily');
  const defaultEnv = (urlEnv && ENVIRONMENTS.some((env) => env.id === urlEnv))
    ? urlEnv as Environment
    : (session.search.selectedEnv as Environment || 'Production');
  const defaultPackageFamily = (urlPackageFamily && PACKAGE_FAMILIES.some((family) => family.id === urlPackageFamily))
    ? urlPackageFamily as PackageFamily
    : (session.search.selectedPackageFamily as PackageFamily || 'Desktop');

  const [query, setQuery] = useState(urlQuery || session.search.query);
  const [selectedEnv, setSelectedEnv] = useState<Environment>(defaultEnv);
  const [selectedPackageFamily, setSelectedPackageFamily] = useState<PackageFamily>(defaultPackageFamily);
  const [showEnvDropdown, setShowEnvDropdown] = useState(false);
  const [showPkgFamilyDropdown, setShowPkgFamilyDropdown] = useState(false);

  const envRef = useRef<HTMLDivElement>(null);
  const pkgFamilyRef = useRef<HTMLDivElement>(null);

  // Close dropdowns on outside click
  useEffect(() => {
    const handleClickOutside = (e: MouseEvent) => {
      if (envRef.current && !envRef.current.contains(e.target as Node)) setShowEnvDropdown(false);
      if (pkgFamilyRef.current && !pkgFamilyRef.current.contains(e.target as Node)) setShowPkgFamilyDropdown(false);
    };
    document.addEventListener('mousedown', handleClickOutside);
    return () => document.removeEventListener('mousedown', handleClickOutside);
  }, []);

  // ⚡ Live Search Logic
  const debouncedQuery = useDebounce(query, 400); // 400ms delay

  // Use packageFamily as the device filter (no separate family param)
  const { data, isLoading, error, refetch } = useSearch(debouncedQuery, selectedEnv, selectedPackageFamily);

  // Save to session when filters change.
  // `updateTab` is memoized with useCallback in SessionContext, so it's safe
  // in the dependency array.
  useEffect(() => {
    updateTab('search', { query, selectedEnv, selectedPackageFamily });
  }, [query, selectedEnv, selectedPackageFamily, updateTab]);

  useEffect(() => {
    const next = new URLSearchParams();
    if (query.trim()) next.set('q', query.trim());
    if (selectedEnv !== 'Production') next.set('environment', selectedEnv);
    if (selectedPackageFamily !== 'Desktop') next.set('packageFamily', selectedPackageFamily);
    setSearchParams(next, { replace: true });
  }, [query, selectedEnv, selectedPackageFamily, setSearchParams]);




  return (
    <div className="space-y-6 animate-fade-in-up">
      {/* Search Header */}
      <div className="text-center space-y-3 pt-4">
        <h2 className="text-3xl md:text-5xl font-bold tracking-tight">
          Dan<span className="text-primary">Store</span>
        </h2>
        <p className="text-muted-foreground max-w-lg mx-auto text-lg">
          The premium unofficial store for Microsoft apps.
        </p>
      </div>

      {/* 🔍 Search Bar */}
      <div className="max-w-2xl mx-auto relative group">
        <div className="absolute inset-0 bg-primary/20 rounded-xl blur-xl group-hover:bg-primary/30 transition-all" />
        <div className="relative flex items-center bg-card border border-primary/20 rounded-xl shadow-2xl p-1">
          <Search className="ml-4 h-5 w-5 text-muted-foreground" />
          <Input
            type="text"
            placeholder="Search for apps, games, packages..."
            value={query}
            onChange={(e) => setQuery(e.target.value)}
            className="border-0 shadow-none focus-visible:ring-0 text-lg h-12 bg-transparent"
            autoFocus
          />
          {isLoading && <Loader2 className="mr-4 h-5 w-5 animate-spin text-primary" />}
        </div>
      </div>

      {/* Environment and PackageFamily Dropdowns */}
      <div className="max-w-2xl mx-auto flex gap-3">
        {/* Environment Dropdown */}
        <div className="flex-1 relative" ref={envRef}>
          <label className="block text-xs font-medium text-muted-foreground mb-1.5">Environment:</label>
          <button
            onClick={() => setShowEnvDropdown(!showEnvDropdown)}
            className="w-full flex items-center justify-between h-9 px-3 rounded-lg border border-border bg-card hover:border-primary/50 transition-colors text-sm"
          >
            <span>{selectedEnv}</span>
            <ChevronDown className={`h-3.5 w-3.5 transition-transform ${showEnvDropdown ? 'rotate-180' : ''}`} />
          </button>
          {showEnvDropdown && (
            <div className="absolute top-full left-0 right-0 mt-1 bg-popover border border-border rounded-lg shadow-xl z-50 animate-scale-in max-h-60 overflow-y-auto">
              {ENVIRONMENTS.map((env) => (
                <button
                  key={env.id}
                  onClick={() => { setSelectedEnv(env.id); setShowEnvDropdown(false); }}
                  className={`w-full text-left px-3 py-2 text-sm hover:bg-muted/50 transition-colors ${selectedEnv === env.id ? 'bg-primary/10 text-primary' : ''}`}
                >
                  {env.label}
                </button>
              ))}
            </div>
          )}
        </div>

        {/* PackageFamily Dropdown */}
        <div className="flex-1 relative" ref={pkgFamilyRef}>
          <label className="block text-xs font-medium text-muted-foreground mb-1.5">PackageFamily:</label>
          <button
            onClick={() => setShowPkgFamilyDropdown(!showPkgFamilyDropdown)}
            className="w-full flex items-center justify-between h-9 px-3 rounded-lg border border-border bg-card hover:border-primary/50 transition-colors text-sm"
          >
            <span>{selectedPackageFamily}</span>
            <ChevronDown className={`h-3.5 w-3.5 transition-transform ${showPkgFamilyDropdown ? 'rotate-180' : ''}`} />
          </button>
          {showPkgFamilyDropdown && (
            <div className="absolute top-full left-0 right-0 mt-1 bg-popover border border-border rounded-lg shadow-xl z-50 animate-scale-in max-h-60 overflow-y-auto">
              {PACKAGE_FAMILIES.map((pkgFamily) => (
                <button
                  key={pkgFamily.id}
                  onClick={() => { setSelectedPackageFamily(pkgFamily.id); setShowPkgFamilyDropdown(false); }}
                  className={`w-full text-left px-3 py-2 text-sm hover:bg-muted/50 transition-colors ${selectedPackageFamily === pkgFamily.id ? 'bg-primary/10 text-primary' : ''}`}
                >
                  {pkgFamily.label}
                </button>
              ))}
            </div>
          )}
        </div>
      </div>



      {/* Results */}
      {debouncedQuery && (
        <div className="mt-8 mobile-tab-content">
          {isLoading && <SkeletonSearchResults count={8} />}

          {error && (() => {
            const apiErr = getApiError(error);
            return (
              <EmptyState
                type={apiErr.status === 429 ? 'rateLimit' : 'error'}
                description={apiErr.status === 429 ? (
                  <div className="mt-1 opacity-80">
                    <RateLimitTimer
                      initialSeconds={apiErr.retryAfter ?? 60}
                      label="Please wait"
                    />
                  </div>
                ) : apiErr.message || apiErr.error || 'An unknown error occurred. Please check your connection.'}
                onRetry={() => refetch()}
                retryText="Try Again"
              />
            );
          })()}
          {data?.results && data.results.length > 0 ? (
            <div className="grid grid-cols-2 sm:grid-cols-3 md:grid-cols-4 lg:grid-cols-5 xl:grid-cols-6 gap-3">
              {data.results.map((product: SearchResult) => (
                <div key={product.productId} className="group rounded-xl border border-border bg-card p-2 hover:border-primary/50 transition-all hover:shadow-lg hover:-translate-y-1 flex flex-col touchable no-tap-zoom">
                  <div className="aspect-square rounded-lg bg-muted/50 overflow-hidden mb-3 relative p-2">
                    {product.thumbnail ? (
                      <img
                        src={product.thumbnail}
                        alt={product.title}
                        className="h-full w-full object-contain drop-shadow-sm transition-transform group-hover:scale-110 duration-500"
                        loading="lazy"
                      />
                    ) : (
                      <div className="flex h-full w-full items-center justify-center">
                        <Package className="h-8 w-8 text-muted-foreground/20" />
                      </div>
                    )}
                    {product.averageRating && (
                      <div className="absolute bottom-1 left-1 bg-black/60 backdrop-blur-sm px-1.5 py-0.5 rounded text-[10px] text-white flex items-center gap-0.5">
                        <Star className="h-2.5 w-2.5 fill-yellow-400 text-yellow-400" />
                        {product.averageRating.toFixed(1)}
                      </div>
                    )}
                  </div>

                  <div className="flex-1 min-w-0 space-y-1">
                    <h3 className="font-semibold text-sm leading-tight line-clamp-2" title={product.title}>
                      {product.title}
                    </h3>
                    {product.developer && (
                      <p className="text-[11px] text-muted-foreground truncate" title={product.developer}>
                        {product.developer}
                      </p>
                    )}
                  </div>

                  <div className="mt-3 grid grid-cols-2 gap-2">
                    <Button
                      onClick={() => onViewProduct(product.productId)}
                      className="h-9 text-xs bg-background hover:bg-accent border border-input touch-target"
                      variant="ghost"
                    >
                      Details
                    </Button>
                    <Button
                      onClick={() => onViewPackages(product.productId)}
                      className="h-9 text-xs bg-primary/10 text-primary hover:bg-primary/20 hover:text-primary touch-target"
                      variant="ghost"
                    >
                      Get
                    </Button>
                  </div>
                </div>
              ))}
            </div>
          ) : debouncedQuery ? (
            <EmptyState 
              type="search" 
              description={`No results found for "${debouncedQuery}"`}
              actionText="Try Different Search"
              onAction={() => setQuery('')}
            />
          ) : null}
        </div>
      )}
    </div>
  );
};

export default SearchTab;
