import { useEffect, useRef, useState } from 'react';
import { Check, Heart, Monitor, Moon, Search, Sun } from 'lucide-react';
import { Link, useLocation } from 'react-router-dom';
import { useTheme } from '@/contexts/ThemeContext';
import { useDonation } from '@/contexts/DonationContext';
import { openCommandPalette } from '@/hooks/useKeyboardShortcuts';
import { RegionPicker } from './RegionPicker';
import { Logo } from './Logo';

// `wide`: only in the full-width bar, from 1280px. Narrower bars have no room
// for it; the footer and the home page link to it there.
const NAV: { label: string; short: string; path: string; wide?: boolean }[] = [
  { label: 'Search', short: 'Search', path: '/' },
  { label: 'Packages', short: 'Packages', path: '/packages' },
  { label: 'App details', short: 'Details', path: '/query' },
  { label: 'ID converter', short: 'Convert', path: '/convert' },
  { label: 'Guides', short: 'Guides', path: '/guides' },
  { label: 'Windows app', short: 'Windows', path: '/windows', wide: true },
];

const isCurrent = (path: string, current: string) => {
  if (path === '/') return current === '/';
  // An app's own page is part of "App details".
  if (path === '/query') return current.startsWith('/query') || current.startsWith('/product');
  return current.startsWith(path);
};

const THEMES = [
  { id: 'light' as const, label: 'Light', icon: Sun },
  { id: 'dark' as const, label: 'Dark', icon: Moon },
  { id: 'system' as const, label: 'System', icon: Monitor },
];

const iconButton =
  'flex h-9 w-9 items-center justify-center rounded-sm text-muted-foreground transition-colors hover:bg-foreground/[0.06] hover:text-foreground active:bg-foreground/[0.04] focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring no-tap-zoom';

/** The Windows 11 selection mark: a short accent pill under the current page's link. */
const CurrentMark = () => (
  <span className="absolute bottom-1 left-1/2 h-[3px] w-4 -translate-x-1/2 rounded-full bg-primary" aria-hidden="true" />
);

const ThemeMenu = () => {
  const { theme, setTheme, resolvedTheme } = useTheme();
  const [open, setOpen] = useState(false);
  const ref = useRef<HTMLDivElement>(null);

  useEffect(() => {
    if (!open) return;
    const onPointer = (e: MouseEvent) => {
      if (ref.current && !ref.current.contains(e.target as Node)) setOpen(false);
    };
    const onKey = (e: KeyboardEvent) => e.key === 'Escape' && setOpen(false);
    document.addEventListener('mousedown', onPointer);
    document.addEventListener('keydown', onKey);
    return () => {
      document.removeEventListener('mousedown', onPointer);
      document.removeEventListener('keydown', onKey);
    };
  }, [open]);

  const Current = resolvedTheme === 'dark' ? Moon : Sun;

  return (
    <div className="relative" ref={ref}>
      <button
        type="button"
        onClick={() => setOpen((v) => !v)}
        className={iconButton}
        title="Change theme"
        aria-label="Change theme"
        aria-expanded={open}
      >
        <Current className="h-[18px] w-[18px]" aria-hidden="true" />
      </button>
      {open && (
        <div className="animate-pop absolute right-0 top-full z-50 mt-1.5 min-w-[150px] rounded-lg border border-border bg-popover p-1 shadow-flyout">
          {THEMES.map((option) => {
            const Icon = option.icon;
            const active = theme === option.id;
            return (
              <button
                key={option.id}
                type="button"
                onClick={() => {
                  setTheme(option.id);
                  setOpen(false);
                }}
                className="flex w-full items-center gap-2.5 rounded-sm px-2.5 py-1.5 text-sm text-foreground transition-colors hover:bg-accent"
              >
                <Icon className="h-4 w-4 text-muted-foreground" aria-hidden="true" />
                <span className="flex-1 text-left">{option.label}</span>
                {active && <Check className="h-4 w-4 text-primary" aria-hidden="true" />}
              </button>
            );
          })}
        </div>
      )}
    </div>
  );
};

const Header = () => {
  const { pathname } = useLocation();
  const { openDonation } = useDonation();

  return (
    <header className="acrylic sticky top-0 z-40 w-full border-b border-border">
      <div className="container flex h-14 items-center gap-5">
        <Link
          to="/"
          className="-ml-1 flex shrink-0 items-center rounded-sm px-1 py-1 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring"
          aria-label="DanStore home"
        >
          <Logo />
        </Link>

        <nav aria-label="Main" className="hidden md:flex">
          <ul className="flex items-center gap-0.5">
            {NAV.map((item) => {
              const current = isCurrent(item.path, pathname);
              return (
                <li key={item.path} className={item.wide ? 'hidden xl:block' : undefined}>
                  <Link
                    to={item.path}
                    aria-label={item.label}
                    aria-current={current ? 'page' : undefined}
                    className={`relative flex h-9 items-center whitespace-nowrap rounded-sm px-3 text-sm transition-colors focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring ${
                      current
                        ? 'bg-foreground/[0.06] font-medium text-foreground'
                        : 'text-muted-foreground hover:bg-foreground/[0.05] hover:text-foreground'
                    }`}
                  >
                    {/* Tablets get the short names, so no link wraps onto two lines. */}
                    <span className="lg:hidden">{item.short}</span>
                    <span className="hidden lg:inline">{item.label}</span>
                    {current && <CurrentMark />}
                  </Link>
                </li>
              );
            })}
          </ul>
        </nav>

        <div className="ml-auto flex items-center gap-1">
          {pathname !== '/' && (
            <button
              type="button"
              onClick={openCommandPalette}
              className="mr-1 hidden h-9 w-56 items-center gap-2 rounded-md border border-input bg-control px-2.5 text-sm text-muted-foreground shadow-card transition-colors hover:border-foreground/25 hover:text-foreground focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring lg:flex"
            >
              <Search className="h-4 w-4" aria-hidden="true" />
              <span className="flex-1 text-left">Find an app…</span>
              <kbd className="rounded border border-border bg-muted px-1.5 py-px font-mono text-[0.6875rem]">Ctrl K</kbd>
            </button>
          )}
          <RegionPicker />
          <ThemeMenu />
          <button
            type="button"
            onClick={() => openDonation()}
            className="flex h-9 items-center gap-1.5 rounded-sm border border-transparent px-2.5 text-sm font-medium text-foreground transition-colors hover:bg-accent focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring no-tap-zoom sm:ml-1 sm:border-input sm:bg-control sm:px-3 sm:shadow-card"
            title="Support DanStore"
            aria-label="Support DanStore"
          >
            <Heart className="h-4 w-4 text-destructive" aria-hidden="true" />
            <span className="hidden sm:inline">Support</span>
          </button>
        </div>
      </div>

      {/* Phones and small tablets: the same links as a scrollable row. */}
      <nav aria-label="Main" className="border-t border-border/70 md:hidden">
        <ul className="container scrollbar-none flex justify-between overflow-x-auto sm:justify-start sm:gap-1">
          {NAV.filter((item) => !item.wide).map((item) => {
            const current = isCurrent(item.path, pathname);
            return (
              <li key={item.path} className="shrink-0">
                <Link
                  to={item.path}
                  aria-current={current ? 'page' : undefined}
                  className={`relative flex h-11 items-center px-2.5 text-sm transition-colors ${
                    current ? 'font-medium text-foreground' : 'text-muted-foreground hover:text-foreground'
                  }`}
                >
                  {item.short}
                  {current && <CurrentMark />}
                </Link>
              </li>
            );
          })}
        </ul>
      </nav>
    </header>
  );
};

export default Header;
