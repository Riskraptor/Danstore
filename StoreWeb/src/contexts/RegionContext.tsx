import { createContext, useCallback, useContext, useMemo, useState, type ReactNode } from 'react';
import { DEFAULT_REGION, readSavedRegion, regionFromLocales, saveRegion, type Region } from '@/lib/region';

interface RegionContextValue {
  region: Region;
  setRegion: (region: Region) => void;
}

const RegionContext = createContext<RegionContextValue | null>(null);

const initialRegion = (): Region => {
  const saved = readSavedRegion();
  if (saved) return saved;
  if (typeof navigator === 'undefined') return DEFAULT_REGION;
  return regionFromLocales(navigator.languages?.length ? navigator.languages : [navigator.language ?? '']);
};

/**
 * The Store market and language every request is made in. It starts from the
 * browser's locale and remembers what the visitor picks. Requests key their
 * cache entries on it, so changing it refetches in the new region.
 */
export const RegionProvider = ({ children }: { children: ReactNode }) => {
  const [region, setRegionState] = useState<Region>(initialRegion);
  const setRegion = useCallback((next: Region) => {
    saveRegion(next);
    setRegionState(next);
  }, []);
  const value = useMemo(() => ({ region, setRegion }), [region, setRegion]);
  return <RegionContext.Provider value={value}>{children}</RegionContext.Provider>;
};

const fallback: RegionContextValue = { region: DEFAULT_REGION, setRegion: () => {} };

export const useRegion = (): RegionContextValue => useContext(RegionContext) ?? fallback;
