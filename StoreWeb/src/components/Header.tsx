import { Package, Search, ArrowLeftRight, FileQuestion, Store, Zap, Heart } from 'lucide-react';
import { Link, useLocation } from 'react-router-dom';

const Header = () => {
  const location = useLocation();
  const currentPath = location.pathname;

  const tabs = [
    { id: 'packages', label: 'Packages', icon: Package, path: '/packages' },
    { id: 'search', label: 'Search', icon: Search, path: '/' }, // Search is home
    { id: 'query', label: 'Query', icon: FileQuestion, path: '/query' },
    { id: 'convert', label: 'Convert', icon: ArrowLeftRight, path: '/convert' },
  ];

  return (
    <header className="sticky top-0 z-50 w-full border-b border-border bg-card/95 backdrop-blur-sm">
      <div className="container flex h-14 items-center justify-between">
        <Link to="/" className="flex items-center gap-2.5 cursor-pointer group">
          <div className="flex h-8 w-8 items-center justify-center rounded-lg bg-gradient-primary text-primary-foreground shadow-md group-hover:shadow-glow transition-shadow">
            <Store className="h-4 w-4" />
          </div>
          <div>
            <h1 className="text-sm font-bold flex items-center gap-1.5">
              DanStore
              <Zap className="h-3 w-3 text-accent" />
            </h1>
            <p className="text-[10px] text-muted-foreground">Store Explorer</p>
          </div>
        </Link>

        <nav className="flex items-center gap-0.5 rounded-lg bg-muted/50 p-1 border border-border/50">
          {tabs.map((tab) => {
            const Icon = tab.icon;
            // Active logic: exact match for root, startsWith for others
            const isActive = tab.path === '/'
              ? currentPath === '/'
              : currentPath.startsWith(tab.path);

            return (
              <Link
                key={tab.id}
                to={tab.path}
                className={`relative flex items-center gap-1.5 rounded-md px-3 py-1.5 text-xs font-medium transition-all ${isActive
                  ? 'bg-gradient-primary text-primary-foreground shadow-sm'
                  : 'text-muted-foreground hover:text-foreground hover:bg-muted'
                  }`}
              >
                <Icon className="h-3.5 w-3.5" />
                <span className="hidden sm:inline">{tab.label}</span>
              </Link>
            );
          })}
          <Link
            to="/favorites"
            className={`px-3 py-1.5 rounded-md text-xs font-medium transition-all flex items-center gap-1.5 ${location.pathname === '/favorites'
              ? 'bg-gradient-primary text-primary-foreground shadow-sm'
              : 'text-muted-foreground hover:text-foreground hover:bg-muted'
              }`}
          >
            <Heart className="w-3.5 h-3.5" />
            <span className="hidden sm:inline">Favorites</span>
          </Link>
          <div className="w-px h-6 bg-border mx-1" />
          <Link
            to="/bulk"
            className={`px-3 py-1.5 rounded-md text-xs font-medium transition-all ${location.pathname === '/bulk'
              ? 'bg-primary/20 text-primary'
              : 'text-muted-foreground hover:text-foreground hover:bg-muted'
              }`}
          >
            Bulk
          </Link>
        </nav>
      </div>
    </header>
  );
};

export default Header;
