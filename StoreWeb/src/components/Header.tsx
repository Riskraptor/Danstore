import { useState, useRef, useEffect } from 'react';
import { Package, Search, ArrowLeftRight, FileQuestion, Zap, Sun, Moon, Monitor, Heart } from 'lucide-react';
import { Link, useLocation } from 'react-router-dom';
import { useTheme } from '@/contexts/ThemeContext';
import { useDonation } from '@/contexts/DonationContext';

const Header = () => {
  const location = useLocation();
  const currentPath = location.pathname;
  const { theme, setTheme, resolvedTheme } = useTheme();
  const [showThemeDropdown, setShowThemeDropdown] = useState(false);
  const { openDonation } = useDonation();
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

  return (
    <header className="sticky top-0 z-50 w-full border-b border-border bg-card/95 backdrop-blur-sm">
      <div className="container py-2 mobile-header">
        <div className="flex flex-wrap items-center gap-2 sm:flex-nowrap sm:h-14">
          <Link to="/" className="flex items-center gap-2 cursor-pointer group touchable no-tap-zoom min-w-0">
          <img src="/pwa-192x192.png" alt="DanStore Logo" className="h-8 w-8 rounded-lg shadow-md group-hover:shadow-glow transition-shadow" />
          <div className="hidden sm:block">
            {/* Brand wordmark — not a heading, so each page keeps a single,
                content-specific <h1> for correct heading hierarchy/SEO. */}
            <span className="text-sm font-bold flex items-center gap-1.5">
              DanStore
              <Zap className="h-3 w-3 text-accent" />
            </span>
            <p className="text-[10px] text-muted-foreground">App Explorer</p>
          </div>
          </Link>

          <div className="order-2 ml-auto flex items-center gap-2 sm:order-3 sm:ml-0">
            <button
              onClick={() => openDonation('header')}
              className="flex items-center justify-center gap-1.5 h-10 px-3 sm:px-4 rounded-full border border-destructive/30 bg-destructive/10 hover:bg-destructive/15 hover:border-destructive/60 transition-all duration-200 shadow-sm hover:shadow-md touch-target no-tap-zoom group focus:outline-none focus:ring-2 focus:ring-ring focus:ring-offset-2 focus:ring-offset-background"
              title="Support DanStore"
              aria-label="Support DanStore"
            >
              <Heart className="h-4 w-4 text-destructive group-hover:scale-110 transition-transform" />
              <span className="hidden lg:inline text-sm font-medium text-destructive">Donate</span>
            </button>

            <div className="relative" ref={themeRef}>
              <button
                onClick={() => setShowThemeDropdown(!showThemeDropdown)}
                className="flex items-center justify-center gap-1.5 h-10 px-3 rounded-full border border-border bg-card hover:bg-muted/50 transition-colors touch-target no-tap-zoom focus:outline-none focus:ring-2 focus:ring-ring focus:ring-offset-2 focus:ring-offset-background"
                title="Change theme"
                aria-label="Change theme"
              >
                {resolvedTheme === 'dark' ? (
                  <Moon className="h-4 w-4 text-primary" />
                ) : (
                  <Sun className="h-4 w-4 text-warning" />
                )}
                <span className="hidden xl:inline text-sm">Theme</span>
              </button>

              {showThemeDropdown && (
                <div className="absolute top-full right-0 mt-1 bg-popover border border-border rounded-xl shadow-xl z-50 animate-scale-in min-w-[140px] overflow-hidden">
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

          <nav className="order-3 w-full sm:order-2 sm:w-auto sm:flex-1 sm:min-w-0">
            <div className="flex items-center gap-1 rounded-xl bg-muted/50 p-1 border border-border/50 mobile-nav overflow-x-auto">
              {tabs.map((tab) => {
                const Icon = tab.icon;
                // /donate is its own page, not a tool tab, so no tab is active there.
                const isActive = tab.path === '/'
                  ? currentPath === '/'
                  : currentPath.startsWith(tab.path);

                return (
                  <Link
                    key={tab.id}
                    to={tab.path}
                    aria-current={isActive ? 'page' : undefined}
                    className={`relative flex items-center justify-center gap-1.5 rounded-lg px-2.5 py-1.5 text-xs font-medium transition-all duration-200 touch-target whitespace-nowrap focus:outline-none focus-visible:ring-2 focus-visible:ring-ring focus-visible:ring-offset-1 focus-visible:ring-offset-background ${isActive
                      ? 'bg-gradient-primary text-primary-foreground shadow-sm'
                      : 'text-muted-foreground hover:text-foreground hover:bg-muted'
                      }`}
                  >
                    <Icon className="h-4 w-4" />
                    <span className="hidden md:inline">{tab.label}</span>
                  </Link>
                );
              })}
            </div>
          </nav>
        </div>
      </div>
    </header>
  );
};

export default Header;
