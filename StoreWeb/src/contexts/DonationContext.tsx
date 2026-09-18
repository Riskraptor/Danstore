import { createContext, useCallback, useContext, useEffect, useMemo, useState } from 'react';
import { DonationDialog } from '@/components/DonationDialog';

/** Where the visitor asked to donate from. Kept for callers; not shown. */
export type DonationEntryPoint = 'header' | 'footer' | 'route' | 'limit' | 'unknown';

interface DonationContextValue {
  /** Opens the support popup. */
  openDonation: (entryPoint?: DonationEntryPoint) => void;
  closeDonation: () => void;
  isOpen: boolean;
}

const DonationContext = createContext<DonationContextValue | null>(null);

export const DonationProvider = ({ children }: { children: React.ReactNode }) => {
  const [isOpen, setIsOpen] = useState(false);

  const openDonation = useCallback(() => setIsOpen(true), []);
  const closeDonation = useCallback(() => setIsOpen(false), []);

  // Allow code outside the React tree (toasts, error banners) to open the
  // popup via a window event.
  useEffect(() => {
    const handler = () => openDonation();
    window.addEventListener('danstore:open-donation', handler);
    return () => window.removeEventListener('danstore:open-donation', handler);
  }, [openDonation]);

  const value = useMemo(
    () => ({ openDonation, closeDonation, isOpen }),
    [openDonation, closeDonation, isOpen]
  );

  return (
    <DonationContext.Provider value={value}>
      {children}
      <DonationDialog open={isOpen} onOpenChange={setIsOpen} />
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
