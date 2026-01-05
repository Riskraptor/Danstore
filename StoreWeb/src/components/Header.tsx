import { useState, useRef, useEffect } from 'react';
import { Package, Search, ArrowLeftRight, FileQuestion, Zap, Sun, Moon, Monitor, ChevronDown } from 'lucide-react';
import { Link, useLocation } from 'react-router-dom';
import { useTheme } from '@/contexts/ThemeContext';

const Header = () => {
  const location = useLocation();
  const currentPath = location.pathname;
  const { theme, setTheme, resolvedTheme } = useTheme();
  const [showThemeDropdown, setShowThemeDropdown] = useState(false);
  const themeRef = useRef<HTMLDivElement>(null);

  // Close dropdown on outside click
  useEffect(() => {
    const handleClickOutside = (e: MouseEvent) => {
      if (themeRef.current && !themeRef.current.contains(e.target as Node)) {
        setShowThemeDropdown(false);
      }
    };
    document.addEventListener('mousedown', handleClickOutside);
    return () => document.removeEventListener('mousedown', handleClickOutside);
  }, []);

  const tabs = [
    { id: 'packages', label: 'Packages', icon: Package, path: '/packages' },
    { id: 'search', label: 'Search', icon: Search, path: '/' }, // Search is home
    { id: 'query', label: 'Query', icon: FileQuestion, path: '/query' },
    { id: 'convert', label: 'Convert', icon: ArrowLeftRight, path: '/convert' },
  ];

  const themeOptions = [
    { id: 'light' as const, label: 'Light', icon: Sun },
    { id: 'dark' as const, label: 'Dark', icon: Moon },
    { id: 'system' as const, label: 'System', icon: Monitor },
  ];

  const currentThemeIcon = theme === 'light' ? Sun : theme === 'dark' ? Moon : Monitor;

  return (
    <header className="sticky top-0 z-50 w-full border-b border-border bg-card/95 backdrop-blur-sm">
      <div className="container flex h-14 items-center justify-between">
        <Link to="/" className="flex items-center gap-2.5 cursor-pointer group">
          <img src="/pwa-192x192.png" alt="DanStore Logo" className="h-8 w-8 rounded-lg shadow-md group-hover:shadow-glow transition-shadow" />
          <div>
            <h1 className="text-sm font-bold flex items-center gap-1.5">
              DanStore
              <Zap className="h-3 w-3 text-accent" />
            </h1>
            <p className="text-[10px] text-muted-foreground">Store Explorer</p>
          </div>
        </Link>

        <div className="flex items-center gap-3">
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

          {/* Theme Toggle */}
          <div className="relative" ref={themeRef}>
            <button
              onClick={() => setShowThemeDropdown(!showThemeDropdown)}
              className="flex items-center gap-1.5 h-9 px-2.5 rounded-lg border border-border bg-card hover:bg-muted/50 transition-colors text-sm"
              title="Change theme"
            >
              {resolvedTheme === 'dark' ? (
                <Moon className="h-4 w-4 text-primary" />
              ) : (
                <Sun className="h-4 w-4 text-warning" />
              )}
              <ChevronDown className={`h-3 w-3 opacity-50 transition-transform ${showThemeDropdown ? 'rotate-180' : ''}`} />
            </button>

            {showThemeDropdown && (
              <div className="absolute top-full right-0 mt-1 bg-popover border border-border rounded-lg shadow-xl z-50 animate-scale-in min-w-[120px] overflow-hidden">
                {themeOptions.map((option) => {
                  const Icon = option.icon;
                  return (
                    <button
                      key={option.id}
                      onClick={() => { setTheme(option.id); setShowThemeDropdown(false); }}
                      className={`w-full flex items-center gap-2 px-3 py-2 text-sm hover:bg-muted/50 transition-colors ${theme === option.id ? 'bg-primary/10 text-primary' : ''}`}
                    >
                      <Icon className="h-3.5 w-3.5" />
                      {option.label}
                    </button>
                  );
                })}
              </div>
            )}
          </div>
        </div>
      </div>
    </header>
  );
};

export default Header;
