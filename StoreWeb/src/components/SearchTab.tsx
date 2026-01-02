import { useState, useEffect } from 'react';
import { Search, Loader2, Star, User, Package, Monitor, Gamepad2, Smartphone, Glasses, Users, Cpu, Heart, Sparkles } from 'lucide-react';
import { Button } from './ui/button';
import { Input } from './ui/input';
import { useSearch } from '@/hooks/useStoreApi';
import { useDebounce } from '@/hooks/useDebounce';
import { DEVICE_FAMILIES, type DeviceFamily, type SearchResult } from '@/services/api';
import { getPackages } from '@/services/api'; // Direct fetch for featured
import { useQuery } from '@tanstack/react-query';
import { toast } from 'sonner';

interface SearchTabProps {
  onViewProduct: (productId: string) => void;
  onViewPackages: (productId: string) => void;
}

const iconMap: Record<string, React.ElementType> = {
  Monitor, Gamepad2, Smartphone, Glasses, Users, Cpu
};

// Curated list of high-quality apps for the "Home Dashboard"
const FEATURED_APPS = [
  { id: '9NBLGGH2JHXJ', title: 'Minecraft' },
  { id: '9NKSQGP7F2NH', title: 'WhatsApp' },
  { id: '9NCBCSZSJRSB', title: 'Spotify' },
  { id: '9WZDNCBFHLV1', title: 'Netflix' },
  { id: '9NBLGGH5L9XT', title: 'Instagram' },
  { id: '9NH2G10GCJDR', title: 'TikTok' },
  { id: '9NGHP3DX8HDX', title: 'Files App' },
  { id: '9WZDNCRFJ3P6', title: 'Windows Terminal' }
];

const SearchTab = ({ onViewProduct, onViewPackages }: SearchTabProps) => {
  const [query, setQuery] = useState('');
  const [family, setFamily] = useState<DeviceFamily>('Desktop');
  const [favorites, setFavorites] = useState<string[]>([]);

  // ⚡ Live Search Logic
  const debouncedQuery = useDebounce(query, 400); // 400ms delay

  const { data, isLoading, error, refetch } = useSearch(debouncedQuery, family);

  // Load favorites on mount
  useEffect(() => {
    const saved = localStorage.getItem('danstore_favorites');
    if (saved) setFavorites(JSON.parse(saved));
  }, []);

  const toggleFavorite = (productId: string) => {
    const newFavs = favorites.includes(productId)
      ? favorites.filter(id => id !== productId)
      : [...favorites, productId];

    setFavorites(newFavs);
    localStorage.setItem('danstore_favorites', JSON.stringify(newFavs));
    toast.success(favorites.includes(productId) ? "Removed from favorites" : "Added to favorites");
  };

  // 🏠 Home Dashboard Logic (Fetch featured apps details)
  const { data: featuredData, isLoading: isFeaturedLoading } = useQuery({
    queryKey: ['featured_apps'],
    queryFn: async () => {
      // Parallel fetch for speed
      const promises = FEATURED_APPS.map(app => getPackages(app.id, 'ProductId', 'Production')
        .then(res => ({
          productId: res.productId,
          title: app.title, // Fallback title
          thumbnail: null, // We'd need full query for this, keeping it simple for now or fetch query
          // Actually, let's use the 'data' we get. But getPackages returns limited info. 
          // Ideally we should use the Query API for this to get images.
          // For now, let's just make it a simple list or "Quick Access"
        }))
        .catch(() => null)
      );
      // WAIT! The current getPackages doesn't return existing thumbnail.
      // Let's rely on the real Query API search for "Suggested"
      return [];
    },
    enabled: !debouncedQuery // Only fetch if no search
  });

  // Alternative: Just fire a search for "Microsoft" or "Essentials" on load to populate?
  // Or better: Use the "Query" API for the IDs.
  // Implementing a custom "Featured" fetcher inline for simplicity:
  const fetchFeatured = async () => {
    // We can't easily fetch 10 different IDs efficiently without batching which we don't have.
    // So we'll fake it by searching for a popular term like "Windows" or "Best"
    // Actually, let's just use the `query` API for one item to verify it works, or display static cards.
    return [];
  };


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

      {/* Device Filters */}
      <div className="flex flex-wrap gap-2 justify-center">
        {DEVICE_FAMILIES.map((device) => {
          const Icon = iconMap[device.icon] || Package;
          const isActive = family === device.id;
          return (
            <button
              key={device.id}
              onClick={() => setFamily(device.id)}
              className={`flex items-center gap-2 rounded-full px-4 py-2 text-sm font-medium transition-all ${isActive
                ? 'bg-primary text-primary-foreground shadow-lg shadow-primary/25 scale-105'
                : 'bg-muted/50 hover:bg-muted text-muted-foreground hover:text-foreground'
                }`}
            >
              <Icon className="h-4 w-4" />
              {device.label}
            </button>
          );
        })}
      </div>

      {/* 🏠 Home Dashboard (Featured) - Only when no search */}
      {!debouncedQuery && !data && (
        <div className="max-w-4xl mx-auto mt-12 animate-in fade-in slide-in-from-bottom-8 duration-700">
          <div className="flex items-center gap-2 mb-6">
            <Sparkles className="w-5 h-5 text-yellow-500" />
            <h3 className="text-xl font-semibold">Featured Collections</h3>
          </div>

          <div className="grid grid-cols-1 md:grid-cols-2 gap-4">
            <div className="p-6 rounded-2xl bg-gradient-to-br from-blue-500/10 to-purple-500/10 border border-blue-500/20 hover:border-blue-500/50 transition-all cursor-pointer group" onClick={() => setQuery("Minecraft")}>
              <div className="h-10 w-10 rounded-full bg-blue-500/20 flex items-center justify-center mb-4 group-hover:scale-110 transition-transform">
                <Gamepad2 className="w-5 h-5 text-blue-500" />
              </div>
              <h4 className="font-bold text-lg mb-1">Top Gaming</h4>
              <p className="text-sm text-muted-foreground">Minecraft, Roblox, and more.</p>
            </div>

            <div className="p-6 rounded-2xl bg-gradient-to-br from-green-500/10 to-teal-500/10 border border-green-500/20 hover:border-green-500/50 transition-all cursor-pointer group" onClick={() => setQuery("Productivity")}>
              <div className="h-10 w-10 rounded-full bg-green-500/20 flex items-center justify-center mb-4 group-hover:scale-110 transition-transform">
                <Monitor className="w-5 h-5 text-green-500" />
              </div>
              <h4 className="font-bold text-lg mb-1">Essential Tools</h4>
              <p className="text-sm text-muted-foreground">Terminals, Utilities, and Office.</p>
            </div>

            <div className="p-6 rounded-2xl bg-gradient-to-br from-rose-500/10 to-orange-500/10 border border-rose-500/20 hover:border-rose-500/50 transition-all cursor-pointer group" onClick={() => setQuery("Social")}>
              <div className="h-10 w-10 rounded-full bg-rose-500/20 flex items-center justify-center mb-4 group-hover:scale-110 transition-transform">
                <Users className="w-5 h-5 text-rose-500" />
              </div>
              <h4 className="font-bold text-lg mb-1">Social & Media</h4>
              <p className="text-sm text-muted-foreground">WhatsApp, TikTok, Instagram.</p>
            </div>

            <div className="p-6 rounded-2xl bg-gradient-to-br from-amber-500/10 to-yellow-500/10 border border-amber-500/20 hover:border-amber-500/50 transition-all cursor-pointer group" onClick={() => setQuery("Microsoft")}>
              <div className="h-10 w-10 rounded-full bg-amber-500/20 flex items-center justify-center mb-4 group-hover:scale-110 transition-transform">
                <Package className="w-5 h-5 text-amber-500" />
              </div>
              <h4 className="font-bold text-lg mb-1">Microsoft Gems</h4>
              <p className="text-sm text-muted-foreground">Official apps from Redmond.</p>
            </div>
          </div>
        </div>
      )}

      {/* 📉 Search Results */}
      {data && (
        <div className="space-y-4 animate-fade-in-up">
          <div className="flex items-center justify-between px-2">
            <p className="text-sm text-muted-foreground">
              Found <span className="font-medium text-foreground">{data.totalResults}</span> results
            </p>
          </div>

          {data.results.length > 0 ? (
            <div className="grid gap-3 grid-cols-2 sm:grid-cols-3 md:grid-cols-4 lg:grid-cols-5 xl:grid-cols-6">
              {data.results.map((product: SearchResult, idx: number) => (
                <div
                  key={product.productId}
                  className="group rounded-xl border border-border bg-card p-2 transition-all hover:border-primary/50 hover:shadow-lg hover:-translate-y-1 relative flex flex-col"
                  style={{ animationDelay: `${idx * 30}ms` }}
                >
                  {/* ❤️ Favorite Button */}
                  <button
                    onClick={(e) => { e.stopPropagation(); toggleFavorite(product.productId); }}
                    className="absolute top-2 right-2 z-10 p-1.5 rounded-full bg-black/40 backdrop-blur-md text-white hover:bg-black/60 transition-colors opacity-0 group-hover:opacity-100"
                  >
                    <Heart className={`w-4 h-4 ${favorites.includes(product.productId) ? 'fill-red-500 text-red-500' : ''}`} />
                  </button>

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
                      className="h-8 text-xs bg-background hover:bg-accent border border-input"
                      variant="ghost"
                    >
                      Details
                    </Button>
                    <Button
                      onClick={() => onViewPackages(product.productId)}
                      className="h-8 text-xs bg-primary/10 text-primary hover:bg-primary/20 hover:text-primary"
                      variant="ghost"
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
              <p className="text-sm text-muted-foreground">No results found for "{query}"</p>
            </div>
          )}
        </div>
      )}
    </div>
  );
};

export default SearchTab;
