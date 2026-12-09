import { createContext, useCallback, useContext, useMemo, type ReactNode } from 'react';
import { useBrowserState } from '@/lib/hydration';
import { DEFAULT_REGION, readSavedRegion, regionFromLocales, saveRegion, type Region } from '@/lib/region';

interface RegionContextValue {
  region: Region;
  setRegion: (region: Region) => void;
  /**
   * False while a page rendered at build time still shows the default
   * region, before the visitor's own applies. Requests wait for it, so they
   * aren't made twice.
   */
  ready: boolean;
}

const RegionContext = createContext<RegionContextValue | null>(null);

const browserRegion = (): Region => {
  const saved = readSavedRegion();
  if (saved) return saved;
  return regionFromLocales(navigator.languages?.length ? navigator.languages : [navigator.language ?? '']);
};

/**
 * The Store market and language every request is made in. It starts from the
 * browser's locale and remembers what the visitor picks. Requests key their
 * cache entries on it, so changing it refetches in the new region.
 */
export const RegionProvider = ({ children }: { children: ReactNode }) => {
  // Pages rendered at build time show the default region (not the build
  // machine's locale); the visitor's own applies once React has started.
  const [region, setRegionState, ready] = useBrowserState<Region>(browserRegion, DEFAULT_REGION);
  const setRegion = useCallback((next: Region) => {
    saveRegion(next);
    setRegionState(next);
  }, [setRegionState]);
  const value = useMemo(() => ({ region, setRegion, ready }), [region, setRegion, ready]);
  return <RegionContext.Provider value={value}>{children}</RegionContext.Provider>;
};

const fallback: RegionContextValue = { region: DEFAULT_REGION, setRegion: () => {}, ready: true };

export const useRegion = (): RegionContextValue => useContext(RegionContext) ?? fallback;
