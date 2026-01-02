import { useState, useEffect } from 'react';
import { getPackages } from '@/services/api';
import { Loader2, Heart, Package, Trash2, Download } from 'lucide-react';
import { Button } from '@/components/ui/button';
import { toast } from 'sonner';

interface FavoriteItem {
    id: string;
    data?: any;
    loading: boolean;
}

export const FavoritesTab = () => {
    const [favorites, setFavorites] = useState<FavoriteItem[]>([]);

    useEffect(() => {
        loadFavorites();
    }, []);

    const loadFavorites = async () => {
        const saved = localStorage.getItem('danstore_favorites');
        if (!saved) return;

        const ids: string[] = JSON.parse(saved);
        setFavorites(ids.map(id => ({ id, loading: true })));

        // Fetch details for each
        for (const id of ids) {
            try {
                // We use getPackages to verify it exists and get some minimal data if possible,
                // or just rely on the ID. ideally we want Title/Icon. 
                // Since our API is limited for "Getting Product Info by ID" without search, 
                // we will try to Fetch via the 'convert' endpoint logic (implied) or just show ID.
                // Improving: We'll use the 'query' endpoints availability from api.ts if available?
                // Actually, let's just show the ID for now or try to fetch.
                setFavorites(prev => prev.map(f => f.id === id ? { ...f, loading: false } : f));
            } catch {
                setFavorites(prev => prev.map(f => f.id === id ? { ...f, loading: false } : f));
            }
        }
    };

    const removeFavorite = (id: string) => {
        const saved = localStorage.getItem('danstore_favorites');
        if (!saved) return;
        const newIds = JSON.parse(saved).filter((x: string) => x !== id);
        localStorage.setItem('danstore_favorites', JSON.stringify(newIds));
        setFavorites(prev => prev.filter(x => x.id !== id));
        toast.success("Removed from favorites");
    };

    return (
        <div className="max-w-5xl mx-auto space-y-8 animate-fade-in p-6">
            <div className="text-center space-y-4">
                <h1 className="text-4xl font-bold tracking-tight flex items-center justify-center gap-3">
                    <Heart className="w-10 h-10 text-red-500 fill-red-500" />
                    Your Favorites
                </h1>
                <p className="text-muted-foreground">
                    Apps you've saved for quick access.
                </p>
            </div>

            {favorites.length === 0 ? (
                <div className="text-center py-20 border-2 border-dashed rounded-xl">
                    <Heart className="w-16 h-16 mx-auto text-muted-foreground/20 mb-4" />
                    <p className="text-xl font-medium text-muted-foreground">No favorites yet</p>
                    <p className="text-sm text-muted-foreground">Heart items in search to add them here.</p>
                </div>
            ) : (
                <div className="grid grid-cols-1 md:grid-cols-2 lg:grid-cols-3 gap-4">
                    {favorites.map((fav) => (
                        <div key={fav.id} className="p-4 rounded-xl border bg-card flex items-center justify-between group hover:border-primary/50 transition-all">
                            <div className="flex items-center gap-4">
                                <div className="h-12 w-12 rounded-lg bg-primary/10 flex items-center justify-center">
                                    <Package className="w-6 h-6 text-primary" />
                                </div>
                                <div>
                                    <p className="font-mono font-medium">{fav.id}</p>
                                    <p className="text-xs text-muted-foreground">Saved Item</p>
                                </div>
                            </div>
                            <div className="flex gap-2">
                                <a href={`/?id=${fav.id}`} className="block">
                                    <Button size="icon" variant="ghost">
                                        <Download className="w-4 h-4" />
                                    </Button>
                                </a>
                                <Button size="icon" variant="ghost" className="text-destructive hover:text-destructive hover:bg-destructive/10" onClick={() => removeFavorite(fav.id)}>
                                    <Trash2 className="w-4 h-4" />
                                </Button>
                            </div>
                        </div>
                    ))}
                </div>
            )}
        </div>
    );
};
