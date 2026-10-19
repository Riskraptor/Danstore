import { useEffect, useState } from 'react';
import { useIsFetching } from '@tanstack/react-query';

/** Wait this long before showing the bar, so instant (cached) loads never flash it. */
const SHOW_AFTER_MS = 250;

/**
 * A thin bar along the top of the window while a search or lookup is loading.
 * Package lookups can take a while the first time, and the bar shows the page
 * is still working wherever the visitor has scrolled. Donation polling runs
 * quietly in the background and is left out. Decorative: each tool has its
 * own loading state for assistive technology.
 */
export const TopProgress = () => {
  const fetching = useIsFetching({ predicate: (query) => !String(query.queryKey[0]).startsWith('donation') }) > 0;
  const [visible, setVisible] = useState(false);

  useEffect(() => {
    if (!fetching) {
      setVisible(false);
      return;
    }
    const id = window.setTimeout(() => setVisible(true), SHOW_AFTER_MS);
    return () => window.clearTimeout(id);
  }, [fetching]);

  if (!visible) return null;
  return (
    <div className="pointer-events-none fixed inset-x-0 top-0 z-[60] h-0.5 overflow-hidden bg-primary/15" aria-hidden="true">
      <div className="animate-progress h-full w-1/3 rounded-full bg-primary" />
    </div>
  );
};

export default TopProgress;
