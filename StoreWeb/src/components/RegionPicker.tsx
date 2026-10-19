import { useEffect, useRef, useState } from 'react';
import { Globe } from 'lucide-react';
import { useRegion } from '@/contexts/RegionContext';
import { LANGUAGES, MARKETS, languageName, marketName } from '@/lib/region';

const selectClass =
  'mt-1 h-9 w-full rounded-lg border border-input bg-card px-2 text-sm focus:outline-none focus-visible:ring-2 focus-visible:ring-ring';

/**
 * Header control for the Store market and language. Native selects keep a
 * 56-country list usable on phones (the system picker) and need no portal,
 * so a click inside never counts as a click outside the panel.
 */
export const RegionPicker = () => {
  const { region, setRegion } = useRegion();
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

  const label = `Store region: ${marketName(region.market)}, ${languageName(region.lang)}`;

  return (
    <div className="relative" ref={ref}>
      <button
        type="button"
        onClick={() => setOpen((v) => !v)}
        className="flex h-10 items-center justify-center gap-1.5 rounded-full border border-border bg-card px-3 transition-colors hover:bg-muted/50 touch-target no-tap-zoom focus:outline-none focus:ring-2 focus:ring-ring focus:ring-offset-2 focus:ring-offset-background"
        title={label}
        aria-label={label}
        aria-expanded={open}
        aria-controls="region-panel"
      >
        <Globe className="h-4 w-4 text-primary" aria-hidden="true" />
        <span className="text-xs font-semibold tabular-nums">{region.market}</span>
      </button>

      {open && (
        <div
          id="region-panel"
          role="group"
          aria-label="Store region and language"
          className="absolute right-0 top-full z-50 mt-1 w-64 space-y-3 rounded-xl border border-border bg-popover p-3 shadow-xl animate-scale-in"
        >
          <div>
            <label htmlFor="region-market" className="block text-xs font-medium text-muted-foreground">
              Store region
            </label>
            <select
              id="region-market"
              className={selectClass}
              value={region.market}
              onChange={(e) => setRegion({ ...region, market: e.target.value })}
            >
              {MARKETS.map((m) => (
                <option key={m.id} value={m.id}>
                  {m.name}
                </option>
              ))}
            </select>
          </div>
          <div>
            <label htmlFor="region-lang" className="block text-xs font-medium text-muted-foreground">
              Language
            </label>
            <select
              id="region-lang"
              className={selectClass}
              value={region.lang}
              onChange={(e) => setRegion({ ...region, lang: e.target.value })}
            >
              {LANGUAGES.map((l) => (
                <option key={l.id} value={l.id}>
                  {l.name}
                </option>
              ))}
            </select>
          </div>
          <p className="text-[11px] leading-snug text-muted-foreground">
            Search results, prices, availability and charts follow the Microsoft Store in this region.
          </p>
        </div>
      )}
    </div>
  );
};
