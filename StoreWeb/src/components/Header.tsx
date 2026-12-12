import { useEffect, useRef, useState, type FormEvent, type MouseEvent as ReactMouseEvent } from 'react';
import { Check, Monitor, Moon, Search, Sun } from 'lucide-react';
import { Link, useLocation, useNavigate } from 'react-router-dom';
import { useTheme } from '@/contexts/ThemeContext';
import { useDonation } from '@/contexts/DonationContext';
import { RegionPicker } from './RegionPicker';
import { Logo } from './Logo';

// A few plain links, as in the Microsoft Store's header. The other tools are
// on the home page and in the footer.
const NAV: { label: string; path: string }[] = [
  { label: 'Packages', path: '/packages' },
  { label: 'Guides', path: '/guides' },
  { label: 'Windows app', path: '/windows' },
];

const isCurrent = (path: string, current: string) => current === path || current.startsWith(`${path}/`);

const THEMES = [
  { id: 'light' as const, label: 'Light', icon: Sun },
  { id: 'dark' as const, label: 'Dark', icon: Moon },
  { id: 'system' as const, label: 'System', icon: Monitor },
];

const iconButton =
  'flex h-9 w-9 items-center justify-center rounded-sm text-muted-foreground transition-colors hover:bg-accent hover:text-foreground active:bg-accent/70 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring no-tap-zoom';

/** A plain text link in the bar: no fill or border of its own, a subtle one on hover. */
const barLink =
  'relative flex items-center whitespace-nowrap rounded-sm px-2.5 text-sm transition-colors hover:bg-accent focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring no-tap-zoom';

/** The Windows 11 selection mark: a short accent bar under the current page's link. */
const CurrentMark = () => (
  <span className="absolute bottom-0.5 left-1/2 h-[3px] w-4 -translate-x-1/2 rounded-full bg-primary" aria-hidden="true" />
);

/**
 * The Store's search box, centred in the bar. It searches on the home page,
 * so it isn't shown there: the home page has its own large box. A plain GET
 * form, so it works before the page's script has started too.
 */
const HeaderSearch = () => {
  const navigate = useNavigate();
  const [value, setValue] = useState('');

  const submit = (e: FormEvent<HTMLFormElement>) => {
    e.preventDefault();
    const q = value.trim();
    navigate(q ? `/?q=${encodeURIComponent(q)}` : '/');
  };

  return (
    <form role="search" action="/" method="get" onSubmit={submit} className="hidden w-72 lg:block xl:w-96">
      <div className="relative">
        <Search className="pointer-events-none absolute left-3 top-1/2 h-4 w-4 -translate-y-1/2 text-muted-foreground" aria-hidden="true" />
        <input
          type="search"
          name="q"
          value={value}
          onChange={(e) => setValue(e.target.value)}
          placeholder="Search apps and games"
          aria-label="Search apps"
          enterKeyHint="search"
          autoComplete="off"
          className="h-9 w-full rounded-md border border-input bg-control pl-9 pr-3 text-sm text-foreground placeholder:text-muted-foreground transition-colors hover:border-foreground/25 focus-visible:border-ring focus-visible:outline-none focus-visible:ring-1 focus-visible:ring-ring [&::-webkit-search-cancel-button]:appearance-none"
        />
      </div>
    </form>
  );
};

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

  // A real link to /donate (for a new tab, or before the script starts); a
  // plain click opens the same panel over the page instead.
  const openSupport = (e: ReactMouseEvent<HTMLAnchorElement>) => {
    if (e.button !== 0 || e.metaKey || e.ctrlKey || e.shiftKey || e.altKey) return;
    e.preventDefault();
    openDonation();
  };

  // Taller on phones, where they are a row of their own under the bar.
  const links = (height: string) => (
    <ul className="flex items-center gap-0.5">
      {NAV.map((item) => {
        const current = isCurrent(item.path, pathname);
        return (
          <li key={item.path} className="shrink-0">
            <Link
              to={item.path}
              aria-current={current ? 'page' : undefined}
              className={`${barLink} ${height} ${current ? 'text-foreground' : 'text-muted-foreground hover:text-foreground'}`}
            >
              {item.label}
              {current && <CurrentMark />}
            </Link>
          </li>
        );
      })}
    </ul>
  );

  return (
    <header className="sticky top-0 z-40 w-full border-b border-divider bg-layer">
      <div className="container grid h-14 grid-cols-[1fr_auto] items-center gap-4 lg:grid-cols-[1fr_auto_1fr]">
        {/* No min-w-0: this column must never be narrower than the logo and
            links, or the search box (centred while there is room) runs over them. */}
        <div className="flex items-center gap-4">
          <Link
            to="/"
            className="-ml-1 flex shrink-0 items-center rounded-sm px-1 py-1 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring"
            aria-label="DanStore home"
          >
            <Logo />
          </Link>
          <nav aria-label="Main" className="hidden md:block">
            {links('h-9')}
          </nav>
        </div>

        {pathname !== '/' && <HeaderSearch />}

        <div className="col-start-2 flex items-center justify-end gap-1 lg:col-start-3">
          <RegionPicker />
          <ThemeMenu />
          <a href="/donate" onClick={openSupport} aria-label="Support DanStore" className={`${barLink} h-9 text-muted-foreground hover:text-foreground`}>
            Support
          </a>
        </div>
      </div>

      {/* Phones and small tablets: the same links in a row of their own. */}
      <nav aria-label="Main" className="border-t border-divider md:hidden">
        <div className="container scrollbar-none overflow-x-auto">{links('h-11')}</div>
      </nav>
    </header>
  );
};

export default Header;
