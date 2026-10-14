import { useEffect, useState } from 'react';
import { detectClientArch, type ClientArch } from '@/lib/packages';

// Detection is async (User-Agent Client Hints) but its answer never changes
// within a page view, so every caller shares one lookup.
let cached: Promise<ClientArch | null> | null = null;

/** The visitor's Windows CPU architecture, or null when unknown or not on Windows. */
export const useClientArch = (): { arch: ClientArch | null; ready: boolean } => {
  const [state, setState] = useState<{ arch: ClientArch | null; ready: boolean }>({ arch: null, ready: false });
  useEffect(() => {
    let alive = true;
    cached ??= detectClientArch();
    cached.then((arch) => alive && setState({ arch, ready: true }));
    return () => {
      alive = false;
    };
  }, []);
  return state;
};

/** Current time, refreshed every `intervalMs` while `active`. */
export const useNow = (intervalMs: number, active = true): number => {
  const [now, setNow] = useState(() => Date.now());
  useEffect(() => {
    if (!active) return;
    setNow(Date.now());
    const id = window.setInterval(() => setNow(Date.now()), intervalMs);
    return () => window.clearInterval(id);
  }, [intervalMs, active]);
  return now;
};
