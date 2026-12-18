import { ExternalLink, Heart } from 'lucide-react';
import { useState } from 'react';
import { Button } from './ui/button';
import { SITE } from '@/lib/site';

interface DonationPanelProps {
  /** Called from the "Done" button when hosted in the popup. */
  onDone?: () => void;
  /** The heading and pitch; the /donate page has its own. */
  showIntro?: boolean;
}

/**
 * The support panel used inside the site-wide popup and on /donate.
 *
 * Donations go through GitHub Sponsors: the payment happens on GitHub's own
 * page (a new tab), never inside this site, and the site keeps no donation
 * details. This panel is the friendly front door.
 */
export const DonationPanel = ({ onDone, showIntro = true }: DonationPanelProps) => {
  const [checkoutOpened, setCheckoutOpened] = useState(false);
  const openCheckout = () => setCheckoutOpened(true);

  return (
    <div className="flex flex-col" data-testid="donation-panel">
      {showIntro && (
        <div className="px-5 pt-5 sm:px-6 sm:pt-6">
          <h2 id="donation-panel-title" className="text-lg font-semibold text-foreground">
            Support DanStore
          </h2>
          <p className="mt-2 text-sm leading-relaxed text-muted-foreground">
            DanStore is free to use. If it saved you time, a contribution helps pay for hosting and keeps it running.
          </p>
        </div>
      )}

      <div className="px-5 py-5 sm:px-6">
        {!checkoutOpened ? (
          <>
            <Button asChild size="lg" className="w-full">
              <a
                href={SITE.sponsorsUrl}
                target="_blank"
                rel="noopener noreferrer"
                onClick={openCheckout}
                data-testid="sponsors-checkout-link"
              >
                Continue to GitHub Sponsors
                <ExternalLink className="opacity-70" aria-hidden="true" />
              </a>
            </Button>
            <p className="mt-3 text-center text-xs leading-relaxed text-muted-foreground">
              GitHub handles the payment: any amount, once or monthly. You'll need a free GitHub account. DanStore
              never sees your payment details.
            </p>
          </>
        ) : (
          <div
            className="rounded-md border border-border px-4 py-5 text-center"
            role="status"
            aria-live="polite"
            data-testid="donation-thanks"
          >
            <Heart className="mx-auto h-5 w-5 text-primary" aria-hidden="true" />
            <p className="mt-2.5 text-sm font-medium text-foreground">Thank you for supporting DanStore.</p>
            <p className="mt-1 text-xs text-muted-foreground">Finish your sponsorship in the GitHub tab.</p>
            <a
              href={SITE.sponsorsUrl}
              target="_blank"
              rel="noopener noreferrer"
              className="mt-3 inline-flex items-center gap-1 text-xs text-primary-text underline"
            >
              Open GitHub Sponsors again
              <ExternalLink className="h-3 w-3" aria-hidden="true" />
            </a>
            {onDone && (
              <div>
                <Button onClick={onDone} className="mt-5 px-6">
                  Done
                </Button>
              </div>
            )}
          </div>
        )}
      </div>
    </div>
  );
};
