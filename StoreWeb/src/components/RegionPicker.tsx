import { useEffect, useRef, useState } from 'react';
import { Globe } from 'lucide-react';
import { useRegion } from '@/contexts/RegionContext';
import { LANGUAGES, MARKETS, languageName, marketName } from '@/lib/region';

const selectClass =
  'mt-1.5 h-9 w-full rounded-md border border-input bg-background px-2 text-sm focus:outline-none focus-visible:border-ring focus-visible:ring-[3px] focus-visible:ring-ring/20';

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
        className="flex h-9 items-center justify-center gap-1.5 rounded-md px-2 text-muted-foreground transition-colors hover:bg-accent hover:text-foreground no-tap-zoom focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring"
        title={label}
        aria-label={label}
        aria-expanded={open}
        aria-controls="region-panel"
      >
        <Globe className="h-[18px] w-[18px]" aria-hidden="true" />
        <span className="font-mono text-xs font-medium">{region.market}</span>
      </button>

      {open && (
        <div
          id="region-panel"
          role="group"
          aria-label="Store region and language"
          className="animate-pop absolute right-0 top-full z-50 mt-1.5 w-72 space-y-3 rounded-lg border border-border bg-popover p-3.5 shadow-lg"
        >
          <div>
            <label htmlFor="region-market" className="block text-[13px] font-medium text-foreground">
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
            <label htmlFor="region-lang" className="block text-[13px] font-medium text-foreground">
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
          <p className="text-xs leading-snug text-muted-foreground">
            Search results, prices, availability and charts follow the Microsoft Store in this region.
          </p>
        </div>
      )}
    </div>
  );
};
