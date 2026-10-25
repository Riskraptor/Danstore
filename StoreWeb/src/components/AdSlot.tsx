/**
 * AdSlot: reserved, clearly-labelled advertising placeholder.
 *
 * This intentionally renders NO advertising network code. It exists so ad
 * placements are designed into the layout up front (reserving space avoids
 * layout shift / CLS) and so a real network snippet: e.g. Google AdSense -
 * can be dropped in later behind a single, reviewable component.
 *
 * Guardrails baked in:
 *  - Always labelled "Advertisement" so it can never be mistaken for content
 *    or for a download/navigation control (AdSense placement policy).
 *  - Reserves a fixed min-height per placement to prevent layout shift.
 *  - Never rendered adjacent to primary action buttons by convention: place
 *    these between content sections only.
 *
 * To go live later: set VITE_ADSENSE_CLIENT, gate on an explicit consent
 * choice, and render the network <ins> element inside `enabled` below.
 */
interface AdSlotProps {
  placement: 'content-top' | 'content-bottom' | 'in-article' | 'sidebar';
  className?: string;
}

const MIN_HEIGHTS: Record<AdSlotProps['placement'], string> = {
  'content-top': 'min-h-[90px]',
  'content-bottom': 'min-h-[90px]',
  'in-article': 'min-h-[250px]',
  sidebar: 'min-h-[250px]',
};

// Ads stay off until a real, approved publisher id is configured. Kept as a
// build-time flag so no network requests or fake ads ever ship by default.
const ADSENSE_CLIENT = import.meta.env.VITE_ADSENSE_CLIENT || '';

export const AdSlot = ({ placement, className = '' }: AdSlotProps) => {
  // No approved publisher configured → render nothing in production so there
  // are never empty ad boxes or placeholders on the live site.
  if (!ADSENSE_CLIENT && import.meta.env.PROD) return null;

  return (
    <aside
      aria-label="Advertisement"
      className={`w-full ${MIN_HEIGHTS[placement]} my-6 flex flex-col items-center justify-center rounded-lg border border-dashed border-border bg-muted/30 text-muted-foreground ${className}`}
    >
      <span className="text-[0.625rem] uppercase tracking-widest opacity-70">Advertisement</span>
      {!ADSENSE_CLIENT && (
        <span className="mt-1 text-[0.625rem] opacity-50">reserved ad slot ({placement})</span>
      )}
    </aside>
  );
};

export default AdSlot;
