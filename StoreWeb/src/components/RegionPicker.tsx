import { useEffect, useRef, useState } from 'react';
import { Globe } from 'lucide-react';
import { useRegion } from '@/contexts/RegionContext';
import { LANGUAGES, MARKETS, languageName, marketName } from '@/lib/region';
import { FieldSelect } from './FieldSelect';

/** Inside an open dropdown list, which Radix renders outside the panel. */
const inOpenList = (target: EventTarget | null) =>
  target instanceof Element && !!target.closest('[data-radix-popper-content-wrapper]');

/**
 * Header control for the Store market and language, with the same dropdowns
 * as the rest of the site. Their lists open in a portal, so clicks and
 * Escape inside an open list are not taken as leaving the panel.
 */
export const RegionPicker = () => {
  const { region, setRegion } = useRegion();
  const [open, setOpen] = useState(false);
  const ref = useRef<HTMLDivElement>(null);

  useEffect(() => {
    if (!open) return;
    const onPointer = (e: MouseEvent) => {
      if (ref.current && !ref.current.contains(e.target as Node) && !inOpenList(e.target)) setOpen(false);
    };
    // Escape in an open list closes just the list.
    const onKey = (e: KeyboardEvent) => e.key === 'Escape' && !document.querySelector('[data-radix-popper-content-wrapper]') && setOpen(false);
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
        className="flex h-9 items-center justify-center gap-1.5 rounded-sm px-2 text-muted-foreground transition-colors hover:bg-foreground/[0.06] hover:text-foreground no-tap-zoom focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring"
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
          className="animate-pop absolute right-0 top-full z-50 mt-1.5 w-72 space-y-3 rounded-lg border border-border bg-popover p-3.5 shadow-flyout"
        >
          <FieldSelect
            id="region-market"
            label="Store region"
            value={region.market}
            options={MARKETS.map((m) => ({ id: m.id, label: m.name }))}
            onChange={(market) => setRegion({ ...region, market })}
          />
          <FieldSelect
            id="region-lang"
            label="Language"
            value={region.lang}
            options={LANGUAGES.map((l) => ({ id: l.id, label: l.name }))}
            onChange={(lang) => setRegion({ ...region, lang })}
          />
          <p className="text-xs leading-snug text-muted-foreground">
            Search results, prices, availability and charts follow the Microsoft Store in this region.
          </p>
        </div>
      )}
    </div>
  );
};
