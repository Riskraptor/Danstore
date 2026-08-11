import { createContext, useCallback, useContext, useEffect, useMemo, useState } from 'react';
import { DonationModal } from '@/components/DonationModal';

type DonationEntryPoint = 'header' | 'footer' | 'route' | 'limit' | 'unknown';

interface DonationContextValue {
  openDonation: (entryPoint?: DonationEntryPoint) => void;
  closeDonation: () => void;
  isDonationOpen: boolean;
  entryPoint: DonationEntryPoint;
}

const DonationContext = createContext<DonationContextValue | null>(null);

export const DonationProvider = ({ children }: { children: React.ReactNode }) => {
  const [isDonationOpen, setIsDonationOpen] = useState(false);
  const [entryPoint, setEntryPoint] = useState<DonationEntryPoint>('unknown');

  const openDonation = useCallback((source: DonationEntryPoint = 'unknown') => {
    setEntryPoint(source);
    setIsDonationOpen(true);
  }, []);

  const closeDonation = useCallback(() => {
    setIsDonationOpen(false);
  }, []);

  // Allow any code outside the React tree (toasts, error banners) to open
  // the donation modal via a window event.
  useEffect(() => {
    const handler = (e: Event) => {
      const detail = (e as CustomEvent<{ entryPoint?: DonationEntryPoint }>).detail;
      openDonation(detail?.entryPoint ?? 'unknown');
    };
    window.addEventListener('danstore:open-donation', handler);
    return () => window.removeEventListener('danstore:open-donation', handler);
  }, [openDonation]);

  const value = useMemo(() => ({
    openDonation,
    closeDonation,
    isDonationOpen,
    entryPoint,
  }), [openDonation, closeDonation, isDonationOpen, entryPoint]);

  return (
    <DonationContext.Provider value={value}>
      {children}
      <DonationModal />
    </DonationContext.Provider>
  );
};

export const useDonation = () => {
  const ctx = useContext(DonationContext);
  if (!ctx) {
    throw new Error('useDonation must be used within DonationProvider');
  }
  return ctx;
};
