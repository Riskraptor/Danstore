import { Check, ExternalLink, Loader2 } from 'lucide-react';
import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { useDonationConfig, useDonationSupporters } from '@/hooks/useStoreApi';
import type { DonationSupporter, KofiLinks } from '@/services/api';
import { formatMoney } from '@/lib/money';
import { Button } from './ui/button';
import { SITE } from '@/lib/site';

/**
 * The Ko-fi handle to use until the backend answers, so the button shows at
 * once instead of after the backend wakes up (several seconds on a cold
 * start). The backend's DANSTORE_KOFI_USERNAME is the source of truth.
 */
const FALLBACK_KOFI_USERNAME = (import.meta.env.VITE_KOFI_USERNAME || SITE.kofiUsername).trim();

const POLL_INTERVAL_MS = 8_000;
const WATCH_WINDOW_MS = 30 * 60 * 1000;

const isValidKofiUsername = (value: string) => /^[A-Za-z0-9_.-]{1,64}$/.test(value);

const fallbackLinks = (): KofiLinks | null => {
  if (!FALLBACK_KOFI_USERNAME || !isValidKofiUsername(FALLBACK_KOFI_USERNAME)) return null;
  return {
    username: FALLBACK_KOFI_USERNAME,
    url: `https://ko-fi.com/${FALLBACK_KOFI_USERNAME}`,
    embedUrl: `https://ko-fi.com/${FALLBACK_KOFI_USERNAME}/?hidefeed=true&widget=true&embed=true&preview=true`,
  };
};

interface DonationPanelProps {
  /** Called from the thank-you screen's button when hosted in the popup. */
  onDone?: () => void;
  /** The heading and pitch; the /donate page has its own. */
  showIntro?: boolean;
}

/**
 * The support panel used inside the site-wide popup and on /donate.
 *
 * The payment itself always happens on Ko-fi's own page (a new tab): card,
 * PayPal, Apple Pay and Google Pay only work reliably there, never inside
 * a frame on another domain. This panel is the friendly front door and the
 * place the thank-you appears the moment the payment is confirmed.
 */
export const DonationPanel = ({ onDone, showIntro = true }: DonationPanelProps) => {
  const [checkoutOpened, setCheckoutOpened] = useState(false);
  const [since, setSince] = useState<string | null>(null);
  const [watching, setWatching] = useState(false);
  const [confirmed, setConfirmed] = useState<DonationSupporter | null>(null);
  const watchTimerRef = useRef<number>();
  const clockSkewMsRef = useRef(0);

  const config = useDonationConfig();
  const live = config.data?.liveConfirmation ?? false;
  const shouldPoll = live && watching && since !== null && !confirmed;
  const supporters = useDonationSupporters(since ?? undefined, {
    refetchInterval: shouldPoll ? POLL_INTERVAL_MS : false,
  });

  useEffect(() => {
    const serverTime = supporters.data?.serverTimeUtc;
    if (!serverTime) return;
    const parsed = Date.parse(serverTime);
    if (Number.isFinite(parsed)) clockSkewMsRef.current = parsed - Date.now();
  }, [supporters.data?.serverTimeUtc]);

  useEffect(() => () => window.clearTimeout(watchTimerRef.current), []);

  const kofi = useMemo<KofiLinks | null>(() => {
    if (config.data?.kofi?.username && isValidKofiUsername(config.data.kofi.username)) {
      return config.data.kofi;
    }
    if (config.data) return null;
    return fallbackLinks();
  }, [config.data]);

  const currency = supporters.data?.currency ?? config.data?.currency ?? 'USD';
  const goal = supporters.data?.goal ?? null;
  const recent = supporters.data?.recent ?? [];
  const supporterCount = supporters.data?.totals.supporterCount ?? 0;

  // Once the visitor heads to checkout, quietly listen for the payment to
  // be confirmed. The cursor is in the server's clock and is set once.
  const startCheckout = useCallback(() => {
    setCheckoutOpened(true);
    setSince((current) => current ?? new Date(Date.now() + clockSkewMsRef.current).toISOString());
    setWatching(true);
    window.clearTimeout(watchTimerRef.current);
    watchTimerRef.current = window.setTimeout(() => setWatching(false), WATCH_WINDOW_MS);
  }, []);

  useEffect(() => {
    const fresh = supporters.data?.newSince;
    if (!fresh || fresh.count === 0 || confirmed) return;
    setConfirmed(
      fresh.entries[0] ?? {
        name: 'A supporter',
        amount: 0,
        currency,
        type: 'Donation',
        isSubscription: false,
        isFirstSubscriptionPayment: false,
        atUtc: new Date().toISOString(),
        timeAgo: 'just now',
      }
    );
  }, [supporters.data?.newSince, confirmed, currency]);

  const unavailable = !config.isLoading && !kofi;
  const firstName = confirmed?.name && confirmed.name !== 'A supporter' ? confirmed.name : null;

  return (
    <div className="flex flex-col" data-testid="donation-panel">
      {/* Intro */}
      {(showIntro || config.data?.customMessage) && (
        <div className="px-5 pt-5 sm:px-6 sm:pt-6">
          {showIntro && (
            <>
              <h2 id="donation-panel-title" className="text-lg font-semibold tracking-[-0.015em] text-foreground">
                Support DanStore
              </h2>
              <p className="mt-2 text-sm leading-relaxed text-muted-foreground">
                DanStore is free to use. If it saved you time, a contribution helps pay for hosting and keeps it running.
              </p>
            </>
          )}
          {config.data?.customMessage && (
            <p className="mt-1.5 text-sm italic text-muted-foreground">“{config.data.customMessage}”</p>
          )}
        </div>
      )}

      {/* Goal */}
      {goal && !confirmed && (
        <div className="mx-5 mt-5 rounded-md border border-border px-3.5 py-3 sm:mx-6">
          <div className="flex items-center justify-between gap-2 text-xs">
            <span className="font-medium text-foreground">{goal.title}</span>
            <span className="text-muted-foreground">
              {formatMoney(goal.raised, currency)} of {formatMoney(goal.amount, currency)}
            </span>
          </div>
          <div
            className="mt-2 h-1.5 overflow-hidden rounded-full bg-muted"
            role="progressbar"
            aria-valuemin={0}
            aria-valuemax={100}
            aria-valuenow={Math.round(goal.percent)}
            aria-label={`${goal.title}: ${Math.round(goal.percent)}% funded`}
          >
            <div
              className="h-full rounded-full bg-primary transition-all duration-700"
              style={{ width: `${Math.min(100, Math.max(0, goal.percent))}%` }}
            />
          </div>
        </div>
      )}

      {/* Thank you */}
      {confirmed && (
        <div
          className="mx-5 my-5 rounded-md border border-success/30 bg-success/[0.06] px-5 py-7 text-center sm:mx-6"
          role="status"
          aria-live="polite"
          data-testid="donation-confirmed"
        >
          <div className="mx-auto flex h-10 w-10 items-center justify-center rounded-full bg-success text-success-foreground">
            <Check className="h-5 w-5" strokeWidth={2.5} aria-hidden="true" />
          </div>
          <h3 className="mt-3 text-lg font-semibold">Thank you{firstName ? `, ${firstName}` : ''}</h3>
          <p className="mt-1.5 text-sm text-muted-foreground">
            Your support{confirmed.amount > 0 ? ` of ${formatMoney(confirmed.amount, confirmed.currency)}` : ''} just
            came through. It means a lot and keeps DanStore running.
          </p>
          {onDone && (
            <Button onClick={onDone} className="mt-5 px-6">
              Done
            </Button>
          )}
        </div>
      )}

      {/* Checkout */}
      {!confirmed && (
        <div className="px-5 py-5 sm:px-6">
          {config.isLoading && !kofi && (
            <div className="flex h-24 items-center justify-center gap-2 rounded-md border border-border text-sm text-muted-foreground">
              <Loader2 className="h-4 w-4 animate-spin" aria-hidden="true" />
              One moment…
            </div>
          )}

          {unavailable && (
            <div className="rounded-md border border-border px-4 py-7 text-center" role="status">
              <p className="text-sm font-medium text-foreground">Donations are taking a short break.</p>
              <p className="mt-1 text-xs text-muted-foreground">Please try again in a few minutes.</p>
              {config.isError && (
                <button
                  type="button"
                  onClick={() => config.refetch()}
                  className="mt-3 text-xs text-primary underline"
                >
                  Try again
                </button>
              )}
            </div>
          )}

          {kofi && !checkoutOpened && (
            <>
              <Button asChild size="lg" className="w-full">
                <a
                  href={kofi.url}
                  target="_blank"
                  rel="noopener noreferrer"
                  onClick={startCheckout}
                  data-testid="kofi-checkout-link"
                >
                  Continue to Ko-fi
                  <ExternalLink className="opacity-70" aria-hidden="true" />
                </a>
              </Button>
              <p className="mt-3 text-center text-xs leading-relaxed text-muted-foreground">
                Ko-fi handles the payment: card, PayPal, Apple Pay or Google Pay, any amount, once or monthly. DanStore
                never sees your payment details.
              </p>
            </>
          )}

          {kofi && checkoutOpened && (
            <div
              className="rounded-md border border-border px-4 py-5 text-center"
              role="status"
              aria-live="polite"
              data-testid="donation-waiting"
            >
              <Loader2 className="mx-auto h-5 w-5 animate-spin text-primary" aria-hidden="true" />
              <p className="mt-2.5 text-sm font-medium text-foreground">Finish your payment in the checkout tab.</p>
              <p className="mt-1 text-xs text-muted-foreground">
                Your thank-you will appear here as soon as it goes through.
              </p>
              <a
                href={kofi.url}
                target="_blank"
                rel="noopener noreferrer"
                onClick={startCheckout}
                className="mt-3 inline-flex items-center gap-1 text-xs text-primary underline"
              >
                Reopen checkout
                <ExternalLink className="h-3 w-3" aria-hidden="true" />
              </a>
            </div>
          )}
        </div>
      )}

      {/* Supporters */}
      {(recent.length > 0 || supporterCount > 0) && (
        <div className="border-t border-border bg-muted/40 px-5 py-4 sm:px-6" data-testid="supporter-wall">
          <p className="text-xs font-medium text-muted-foreground">
            {supporterCount > 0
              ? `Joined by ${supporterCount} supporter${supporterCount === 1 ? '' : 's'}`
              : 'Recent supporters'}
          </p>
          {recent.length > 0 && (
            <ul className="mt-2 flex flex-wrap gap-1.5">
              {recent.slice(0, 6).map((s) => (
                <li
                  key={`${s.atUtc}-${s.name}-${s.amount}`}
                  className="inline-flex items-center gap-1.5 rounded-md border border-border bg-background px-2 py-1 text-xs"
                  title={s.message ? `“${s.message}”` : undefined}
                >
                  <span className="font-medium text-foreground">{s.name}</span>
                  <span className="text-muted-foreground">{formatMoney(s.amount, s.currency)}</span>
                </li>
              ))}
            </ul>
          )}
        </div>
      )}
    </div>
  );
};
