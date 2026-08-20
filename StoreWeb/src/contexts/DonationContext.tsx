import { createContext, useCallback, useContext, useEffect, useMemo } from 'react';
import { useNavigate } from 'react-router-dom';
import type { DonationEntryPoint } from '@/components/DonationFlow';

interface DonationContextValue {
  /** Navigates to the donation page, recording where the visitor came from. */
  openDonation: (entryPoint?: DonationEntryPoint) => void;
}

const DonationContext = createContext<DonationContextValue | null>(null);

export const DonationProvider = ({ children }: { children: React.ReactNode }) => {
  const navigate = useNavigate();

  // Donation is a real page rather than a floating dialog, so "opening" it is
  // simply navigation: the URL is shareable, the back button works, and the
  // content is crawlable.
  const openDonation = useCallback(
    (source: DonationEntryPoint = 'unknown') => {
      navigate(`/donate?from=${encodeURIComponent(source)}`);
    },
    [navigate]
  );

  // Allow code outside the React tree (toasts, error banners) to send the
  // visitor to the donation page via a window event.
  useEffect(() => {
    const handler = (e: Event) => {
      const detail = (e as CustomEvent<{ entryPoint?: DonationEntryPoint }>).detail;
      openDonation(detail?.entryPoint ?? 'unknown');
    };
    window.addEventListener('danstore:open-donation', handler);
    return () => window.removeEventListener('danstore:open-donation', handler);
  }, [openDonation]);

  const value = useMemo(() => ({ openDonation }), [openDonation]);

  return <DonationContext.Provider value={value}>{children}</DonationContext.Provider>;
};

export const useDonation = () => {
  const ctx = useContext(DonationContext);
  if (!ctx) {
    throw new Error('useDonation must be used within DonationProvider');
  }
  return ctx;
};
