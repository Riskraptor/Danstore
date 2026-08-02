import { useState, useRef, useEffect } from 'react';
import { Package, Search, ArrowLeftRight, FileQuestion, Zap, Sun, Moon, Monitor, ChevronDown, Heart } from 'lucide-react';
import { Link, useLocation } from 'react-router-dom';
import { useTheme } from '@/contexts/ThemeContext';
import { DonationModal } from './DonationModal';

const Header = () => {
  const location = useLocation();
  const currentPath = location.pathname;
  const { theme, setTheme, resolvedTheme } = useTheme();
  const [showThemeDropdown, setShowThemeDropdown] = useState(false);
  const [showDonationModal, setShowDonationModal] = useState(false);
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
      <div className="container flex h-14 items-center justify-between mobile-header">
        <Link to="/" className="flex items-center gap-2 cursor-pointer group touchable no-tap-zoom">
          <img src="/pwa-192x192.png" alt="DanStore Logo" className="h-8 w-8 rounded-lg shadow-md group-hover:shadow-glow transition-shadow" />
          <div className="hidden sm:block">
            <h1 className="text-sm font-bold flex items-center gap-1.5">
              DanStore
              <Zap className="h-3 w-3 text-accent" />
            </h1>
            <p className="text-[10px] text-muted-foreground">Store Explorer</p>
          </div>
        </Link>

        <div className="flex items-center gap-2">
          <nav className="flex items-center gap-0.5 rounded-lg bg-muted/50 p-1 border border-border/50 mobile-nav">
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
                  className={`relative flex items-center justify-center gap-1.5 rounded-md px-2 py-1.5 text-xs font-medium transition-all touch-target ${isActive
                    ? 'bg-gradient-primary text-primary-foreground shadow-sm'
                    : 'text-muted-foreground hover:text-foreground hover:bg-muted'
                    }`}
                >
                  <Icon className="h-4 w-4" />
                  <span className="hidden md:inline">{tab.label}</span>
                </Link>
              );
            })}
          </nav>

          {/* Donate Button */}
          <button
            onClick={() => setShowDonationModal(true)}
            className="flex items-center justify-center gap-1.5 h-9 px-3 rounded-lg border border-border bg-gradient-primary/10 hover:bg-gradient-primary/20 transition-all touch-target no-tap-zoom group"
            title="Support DanStore"
            aria-label="Support DanStore"
          >
            <Heart className="h-4 w-4 text-destructive group-hover:scale-110 transition-transform" />
            <span className="hidden md:inline text-sm font-medium text-destructive">Donate</span>
          </button>

          {/* Theme Toggle */}
          <div className="relative" ref={themeRef}>
            <button
              onClick={() => setShowThemeDropdown(!showThemeDropdown)}
              className="flex items-center justify-center gap-1 h-9 px-2 rounded-lg border border-border bg-card hover:bg-muted/50 transition-colors touch-target no-tap-zoom"
              title="Change theme"
              aria-label="Change theme"
            >
              {resolvedTheme === 'dark' ? (
                <Moon className="h-4 w-4 text-primary" />
              ) : (
                <Sun className="h-4 w-4 text-warning" />
              )}
              <span className="hidden md:inline text-sm">Theme</span>
            </button>

            {showThemeDropdown && (
              <div className="absolute top-full right-0 mt-1 bg-popover border border-border rounded-lg shadow-xl z-50 animate-scale-in min-w-[120px] overflow-hidden">
                {themeOptions.map((option) => {
                  const Icon = option.icon;
                  return (
                    <button
                      key={option.id}
                      onClick={() => { setTheme(option.id); setShowThemeDropdown(false); }}
                      className={`w-full flex items-center gap-2 px-3 py-2 text-sm hover:bg-muted/50 transition-colors touch-target ${theme === option.id ? 'bg-primary/10 text-primary' : ''}`}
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

      {/* Donation Modal */}
      <DonationModal 
        isOpen={showDonationModal} 
        onClose={() => setShowDonationModal(false)} 
      />
    </header>
  );
};

export default Header;
