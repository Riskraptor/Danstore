import { useEffect, useState } from 'react';
import { Command } from 'cmdk';
import { useNavigate } from 'react-router-dom';
import {
  ArrowLeftRight,
  BookOpen,
  FileQuestion,
  Heart,
  Keyboard,
  Monitor,
  MonitorDown,
  Moon,
  Package,
  Search,
  Sun,
  ArrowRight,
} from 'lucide-react';
import { SHORTCUT_DESCRIPTIONS } from '@/hooks/useKeyboardShortcuts';
import { useTheme } from '@/contexts/ThemeContext';
import { useDonation } from '@/contexts/DonationContext';
import { findProductId } from '@/lib/storeIds';
import { appPath } from '@/lib/appSeo';

interface CommandPaletteProps {
  open: boolean;
  onOpenChange: (open: boolean) => void;
}

const itemClass =
  'flex cursor-pointer items-center gap-3 rounded-md px-3 py-2 text-sm text-foreground aria-selected:bg-accent data-[disabled=true]:opacity-50';
const groupClass =
  'mb-1 [&_[cmdk-group-heading]]:px-2 [&_[cmdk-group-heading]]:py-1.5 [&_[cmdk-group-heading]]:text-xs [&_[cmdk-group-heading]]:font-medium [&_[cmdk-group-heading]]:text-muted-foreground';

const Kbd = ({ children }: { children: React.ReactNode }) => (
  <kbd className="rounded border border-border bg-muted px-1.5 py-px font-mono text-[0.6875rem] text-muted-foreground">{children}</kbd>
);

/**
 * Ctrl+K palette. Built on cmdk's dialog (Radix underneath), so focus is
 * trapped while open, Escape closes it and screen readers announce it.
 * Typing or pasting a Store link offers to open that app directly.
 */
const CommandPalette = ({ open, onOpenChange }: CommandPaletteProps) => {
  const navigate = useNavigate();
  const { setTheme } = useTheme();
  const { openDonation } = useDonation();
  const [search, setSearch] = useState('');
  const [showShortcuts, setShowShortcuts] = useState(false);

  useEffect(() => {
    if (!open) {
      setSearch('');
      setShowShortcuts(false);
    }
  }, [open]);

  const run = (action: () => void) => {
    onOpenChange(false);
    action();
  };

  const productId = findProductId(search);
  const text = search.trim();

  return (
    <Command.Dialog
      open={open}
      onOpenChange={onOpenChange}
      label="Command palette"
      overlayClassName="fixed inset-0 z-50 bg-black/40"
      contentClassName="animate-fade-in fixed left-1/2 top-[15%] z-50 w-[calc(100%-2rem)] max-w-lg -translate-x-1/2 overflow-hidden rounded-xl border border-border bg-popover shadow-flyout"
    >
      {showShortcuts ? (
        <div className="p-5">
          <h2 className="mb-4 flex items-center gap-2 text-base font-semibold">
            <Keyboard className="h-5 w-5 text-muted-foreground" aria-hidden="true" />
            Keyboard shortcuts
          </h2>
          <dl className="space-y-3">
            {SHORTCUT_DESCRIPTIONS.map((shortcut) => (
              <div key={shortcut.description} className="flex items-center justify-between">
                <dt className="text-sm text-muted-foreground">{shortcut.description}</dt>
                <dd className="flex gap-1">
                  {shortcut.keys.map((key) => (
                    <Kbd key={key}>{key}</Kbd>
                  ))}
                </dd>
              </div>
            ))}
          </dl>
          <button
            type="button"
            onClick={() => setShowShortcuts(false)}
            className="mt-5 w-full rounded-md bg-primary py-2 text-sm font-medium text-primary-foreground hover:bg-primary/90"
          >
            Back
          </button>
        </div>
      ) : (
        <>
          <div className="flex items-center border-b border-border px-3">
            <Search className="mr-2 h-4 w-4 shrink-0 text-muted-foreground" aria-hidden="true" />
            <Command.Input
              placeholder="Search for an app, paste a Store link, or type a command…"
              value={search}
              onValueChange={setSearch}
              className="flex h-12 w-full bg-transparent text-sm outline-none placeholder:text-muted-foreground"
            />
          </div>

          <Command.List className="max-h-[min(60vh,22rem)] overflow-y-auto p-2">
            {/* Longer text always offers a Store search (below), so "no
                matches" would be wrong there. */}
            {!productId && text.length <= 1 && (
              <Command.Empty className="py-6 text-center text-sm text-muted-foreground">No matching commands.</Command.Empty>
            )}

            {productId && (
              <Command.Group heading={`App ${productId}`} className={groupClass} forceMount>
                <Command.Item
                  forceMount
                  value={`packages ${productId}`}
                  onSelect={() => run(() => navigate(`/packages/${productId}?type=ProductId`))}
                  className={itemClass}
                >
                  <ArrowRight className="h-4 w-4 text-primary" aria-hidden="true" />
                  Get packages for {productId}
                </Command.Item>
                <Command.Item
                  forceMount
                  value={`details ${productId}`}
                  onSelect={() => run(() => navigate(appPath(productId)))}
                  className={itemClass}
                >
                  <FileQuestion className="h-4 w-4 text-muted-foreground" aria-hidden="true" />
                  Details for {productId}
                </Command.Item>
              </Command.Group>
            )}

            <Command.Group heading="Go to" className={groupClass}>
              <Command.Item value="search home" onSelect={() => run(() => navigate('/'))} className={itemClass}>
                <Search className="h-4 w-4 text-muted-foreground" aria-hidden="true" />
                <span className="flex-1">Search</span>
                <Kbd>/</Kbd>
              </Command.Item>
              <Command.Item value="packages download" onSelect={() => run(() => navigate('/packages'))} className={itemClass}>
                <Package className="h-4 w-4 text-muted-foreground" aria-hidden="true" />
                Packages
              </Command.Item>
              <Command.Item value="app details query" onSelect={() => run(() => navigate('/query'))} className={itemClass}>
                <FileQuestion className="h-4 w-4 text-muted-foreground" aria-hidden="true" />
                App details
              </Command.Item>
              <Command.Item value="convert identifiers" onSelect={() => run(() => navigate('/convert'))} className={itemClass}>
                <ArrowLeftRight className="h-4 w-4 text-muted-foreground" aria-hidden="true" />
                Convert IDs
              </Command.Item>
              <Command.Item value="guides help" onSelect={() => run(() => navigate('/guides'))} className={itemClass}>
                <BookOpen className="h-4 w-4 text-muted-foreground" aria-hidden="true" />
                Guides
              </Command.Item>
              <Command.Item value="windows app desktop download" onSelect={() => run(() => navigate('/windows'))} className={itemClass}>
                <MonitorDown className="h-4 w-4 text-muted-foreground" aria-hidden="true" />
                DanStore for Windows
              </Command.Item>
            </Command.Group>

            <Command.Group heading="Theme" className={groupClass}>
              <Command.Item value="theme light" onSelect={() => run(() => setTheme('light'))} className={itemClass}>
                <Sun className="h-4 w-4 text-muted-foreground" aria-hidden="true" />
                Light theme
              </Command.Item>
              <Command.Item value="theme dark" onSelect={() => run(() => setTheme('dark'))} className={itemClass}>
                <Moon className="h-4 w-4 text-muted-foreground" aria-hidden="true" />
                Dark theme
              </Command.Item>
              <Command.Item value="theme system" onSelect={() => run(() => setTheme('system'))} className={itemClass}>
                <Monitor className="h-4 w-4 text-muted-foreground" aria-hidden="true" />
                Match system theme
              </Command.Item>
            </Command.Group>

            <Command.Group heading="More" className={groupClass}>
              <Command.Item value="keyboard shortcuts help" onSelect={() => setShowShortcuts(true)} className={itemClass}>
                <Keyboard className="h-4 w-4 text-muted-foreground" aria-hidden="true" />
                Keyboard shortcuts
              </Command.Item>
              <Command.Item value="support donate" onSelect={() => run(() => openDonation())} className={itemClass}>
                <Heart className="h-4 w-4 text-muted-foreground" aria-hidden="true" />
                Support DanStore
              </Command.Item>
            </Command.Group>
            {/* Last, so a command matching the text wins Enter; when nothing
                else matches, this is the only option left. */}
            {!productId && text.length > 1 && (
              <Command.Group heading="Search" className={groupClass} forceMount>
                <Command.Item
                  forceMount
                  value={`search store ${text}`}
                  onSelect={() => run(() => navigate(`/?q=${encodeURIComponent(text)}`))}
                  className={itemClass}
                >
                  <Search className="h-4 w-4 text-primary" aria-hidden="true" />
                  Search the Store for “{text}”
                </Command.Item>
              </Command.Group>
            )}

          </Command.List>

          <div className="flex items-center justify-between border-t border-border px-3 py-2 text-xs text-muted-foreground">
            <span>
              <Kbd>Esc</Kbd> to close
            </span>
            <span className="flex items-center gap-1">
              <Kbd>↑↓</Kbd> to move <Kbd>↵</Kbd> to select
            </span>
          </div>
        </>
      )}
    </Command.Dialog>
  );
};

export default CommandPalette;
