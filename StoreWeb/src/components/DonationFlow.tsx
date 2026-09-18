import {
  AlertCircle,
  CheckCircle2,
  Coffee,
  ExternalLink,
  Heart,
  Loader2,
  PartyPopper,
  RefreshCw,
  Sparkles,
  Star,
  Users,
} from 'lucide-react';
import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { Link } from 'react-router-dom';
import { useDonationConfig, useDonationSupporters } from '@/hooks/useStoreApi';
import type { DonationSupporter, KofiLinks } from '@/services/api';
import { formatMoney } from '@/lib/money';
import { Button } from './ui/button';

export type DonationEntryPoint = 'header' | 'footer' | 'route' | 'limit' | 'unknown';

type PayMode = 'embed' | 'link';

/**
 * Backup handle so the page can still link to Ko-fi while the backend is
 * cold-starting or down. The backend's DANSTORE_KOFI_USERNAME wins.
 */
const FALLBACK_KOFI_USERNAME = (import.meta.env.VITE_KOFI_USERNAME || '').trim();

/** How often to ask the backend whether Ko-fi has confirmed a payment. */
const POLL_INTERVAL_MS = 10_000;
/** Stop polling this long after the page opened; "Check now" still works. */
const WATCH_WINDOW_MS = 20 * 60 * 1000;
/** Ko-fi's panel is tall; matches their recommended embed height. */
const EMBED_HEIGHT = 712;

const ENTRY_POINT_LABELS: Record<string, string> = {
  header: 'via header',
  footer: 'via footer',
  route: 'via direct link',
  limit: 'server upgrade fund',
};

const KIND_LABELS: Record<DonationSupporter['type'], string> = {
  Donation: 'tip',
  Subscription: 'membership',
  ShopOrder: 'shop order',
  Commission: 'commission',
};

const isValidKofiUsername = (value: string) => /^[A-Za-z0-9_.-]{1,64}$/.test(value);

const fallbackLinks = (): KofiLinks | null => {
  if (!FALLBACK_KOFI_USERNAME || !isValidKofiUsername(FALLBACK_KOFI_USERNAME)) return null;
  return {
    username: FALLBACK_KOFI_USERNAME,
    url: `https://ko-fi.com/${FALLBACK_KOFI_USERNAME}`,
    embedUrl: `https://ko-fi.com/${FALLBACK_KOFI_USERNAME}/?hidefeed=true&widget=true&embed=true&preview=true`,
  };
};

/**
 * The Ko-fi donation panel, rendered inline on the /donate page.
 *
 * Money never touches DanStore: the visitor pays on ko-fi.com (embedded or
 * in a new tab). Ko-fi then calls the backend webhook, and this component
 * polls the verified supporters feed so it can thank the visitor the moment
 * their payment is confirmed — no "I have donated" honour button.
 */
export const DonationFlow = ({ entryPoint = 'unknown' }: { entryPoint?: DonationEntryPoint }) => {
  const [mode, setMode] = useState<PayMode>('link');
  const [embedLoaded, setEmbedLoaded] = useState(false);
  // The backend's `since` cursor: set (in the *server's* clock) the moment
  // the visitor heads to Ko-fi. Anything Ko-fi confirms after it is "the
  // payment you just made". Null until then, so a stranger's tip that
  // lands while someone is merely reading the page is not mistaken for
  // theirs, and the visitor's own clock never matters.
  const [since, setSince] = useState<string | null>(null);
  const [watching, setWatching] = useState(false);
  const [confirmed, setConfirmed] = useState<DonationSupporter | null>(null);
  const [confirmedCount, setConfirmedCount] = useState(0);
  const watchTimerRef = useRef<number>();
  // Server clock minus browser clock, learned from every feed response.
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

  const serverNowIso = useCallback(
    () => new Date(Date.now() + clockSkewMsRef.current).toISOString(),
    []
  );

  const kofi = useMemo<KofiLinks | null>(() => {
    if (config.data?.kofi?.username && isValidKofiUsername(config.data.kofi.username)) {
      return config.data.kofi;
    }
    // Only fall back when the backend could not answer. If it answered
    // "not configured", respect that.
    if (config.data) return null;
    return fallbackLinks();
  }, [config.data]);

  const currency = supporters.data?.currency ?? config.data?.currency ?? 'USD';
  const totals = supporters.data?.totals;
  const goal = supporters.data?.goal ?? null;
  const milestones = config.data?.milestones ?? [];
  const raised = totals?.raised ?? 0;
  const recent = supporters.data?.recent ?? [];
  const entryPointLabel = ENTRY_POINT_LABELS[entryPoint] ?? '';

  useEffect(() => () => window.clearTimeout(watchTimerRef.current), []);

  // A payment landed after the page opened: celebrate, once.
  useEffect(() => {
    const fresh = supporters.data?.newSince;
    if (!fresh || fresh.count === 0 || confirmed) return;
    setConfirmed(fresh.entries[0] ?? {
      name: 'A supporter',
      amount: 0,
      currency,
      type: 'Donation',
      isSubscription: false,
      isFirstSubscriptionPayment: false,
      atUtc: new Date().toISOString(),
      timeAgo: 'just now',
    });
    setConfirmedCount(fresh.count);
  }, [supporters.data?.newSince, confirmed, currency]);

  /**
   * Start (or restart) listening for a confirmation. The cursor is only set
   * the first time, so a visitor who pays, comes back and presses "Check
   * now" is still matched against the moment they left for Ko-fi. Polling
   * gives up after the watch window; "Check now" re-arms it.
   */
  const armWatch = useCallback(() => {
    setSince((current) => current ?? serverNowIso());
    setWatching(true);
    window.clearTimeout(watchTimerRef.current);
    watchTimerRef.current = window.setTimeout(() => setWatching(false), WATCH_WINDOW_MS);
  }, [serverNowIso]);

  const checkNow = useCallback(() => {
    armWatch();
    if (since !== null) supporters.refetch();
  }, [armWatch, since, supporters]);

  // Anchor / iframe handle the navigation; this only arms the listener.
  const openKofi = useCallback(() => armWatch(), [armWatch]);

  const configFailed = config.isError && !config.isFetching;
  const configUnavailable = !config.isLoading && !kofi;

  return (
    <section
      aria-labelledby="donation-flow-title"
      className="relative overflow-hidden rounded-2xl border border-border bg-card p-4 sm:p-6 shadow-lg"
    >
      <div className="pointer-events-none absolute inset-0 overflow-hidden rounded-2xl" aria-hidden="true">
        <div className="absolute -top-16 -right-16 w-32 h-32 bg-primary/20 rounded-full blur-3xl" />
        <div className="absolute -bottom-20 -left-20 w-40 h-40 bg-accent/20 rounded-full blur-3xl" />
      </div>

      {/* Header */}
      <div className="relative mb-4">
        <div className="flex items-center justify-between gap-2 mb-3">
          <div className="inline-flex items-center gap-2 rounded-full border border-border bg-muted/40 px-3 py-1 text-xs text-muted-foreground">
            <Heart className="h-3.5 w-3.5 text-destructive" aria-hidden="true" />
            <span>Support DanStore</span>
            {entryPointLabel && (
              <span className="text-[10px] uppercase tracking-wide text-primary">{entryPointLabel}</span>
            )}
          </div>
          <span className="inline-flex items-center gap-1 rounded-full bg-[#ff5e5b]/10 px-2.5 py-1 text-[11px] font-semibold text-[#ff5e5b]">
            <Coffee className="h-3.5 w-3.5" aria-hidden="true" />
            Ko-fi
          </span>
        </div>

        <h2 id="donation-flow-title" className="text-lg sm:text-xl font-bold tracking-tight text-gradient">
          Buy me a coffee on Ko-fi
        </h2>
        <p className="mt-1 text-xs sm:text-sm text-muted-foreground">
          Payments are handled by Ko-fi with card, PayPal, Apple Pay or Google Pay.
          DanStore never sees your payment details, and Ko-fi emails your receipt.
        </p>
        {config.data?.customMessage && (
          <p className="mt-2 text-xs text-muted-foreground italic">“{config.data.customMessage}”</p>
        )}
      </div>

      {/* Verified stats */}
      {totals && totals.count > 0 && (
        <dl className="relative mb-4 grid grid-cols-3 gap-2 text-center" aria-label="Verified support so far">
          <div className="rounded-xl border border-border bg-muted/30 px-2 py-2.5">
            <dt className="text-[10px] uppercase tracking-wide text-muted-foreground">Raised</dt>
            <dd className="text-sm sm:text-base font-bold text-foreground">{formatMoney(raised, currency)}</dd>
          </div>
          <div className="rounded-xl border border-border bg-muted/30 px-2 py-2.5">
            <dt className="text-[10px] uppercase tracking-wide text-muted-foreground">Supporters</dt>
            <dd className="text-sm sm:text-base font-bold text-foreground">{totals.supporterCount || totals.count}</dd>
          </div>
          <div className="rounded-xl border border-border bg-muted/30 px-2 py-2.5">
            <dt className="text-[10px] uppercase tracking-wide text-muted-foreground">Latest</dt>
            <dd className="text-sm sm:text-base font-bold text-foreground">{recent[0]?.timeAgo ?? '—'}</dd>
          </div>
        </dl>
      )}

      {/* Goal / milestones */}
      {goal && (
        <div className="relative mb-4 rounded-xl border border-border bg-muted/30 p-3">
          <div className="flex items-center justify-between gap-2 text-xs">
            <span className="font-medium text-foreground">{goal.title}</span>
            <span className="text-muted-foreground">
              {formatMoney(goal.raised, currency)} of {formatMoney(goal.amount, currency)}
            </span>
          </div>
          <div
            className="mt-2 h-2 rounded-full bg-muted overflow-hidden"
            role="progressbar"
            aria-valuemin={0}
            aria-valuemax={100}
            aria-valuenow={Math.round(goal.percent)}
            aria-label={`${goal.title}: ${Math.round(goal.percent)}% funded`}
          >
            <div
              className="h-full bg-gradient-primary transition-all duration-700"
              style={{ width: `${Math.min(100, Math.max(0, goal.percent))}%` }}
            />
          </div>
          <p className="mt-1.5 text-[11px] text-muted-foreground">
            {goal.reached ? 'Goal reached — thank you!' : `${Math.round(goal.percent)}% funded by verified Ko-fi support.`}
          </p>
        </div>
      )}
      {!goal && milestones.length > 0 && (
        <ul className="relative mb-4 space-y-1.5" aria-label="Milestones">
          {milestones.map((m) => {
            const reached = raised >= m.amount;
            return (
              <li key={`${m.amount}-${m.title}`} className="flex items-start gap-2 rounded-lg border border-border bg-muted/20 px-3 py-2 text-xs">
                {reached
                  ? <CheckCircle2 className="mt-0.5 h-3.5 w-3.5 shrink-0 text-success" aria-label="Reached" />
                  : <Star className="mt-0.5 h-3.5 w-3.5 shrink-0 text-muted-foreground" aria-hidden="true" />}
                <div className="min-w-0">
                  <p className="font-medium text-foreground">
                    {m.icon ? `${m.icon} ` : ''}{m.title}
                    <span className="ml-1 text-muted-foreground">· {formatMoney(m.amount, currency)}</span>
                  </p>
                  {m.description && <p className="text-muted-foreground">{m.description}</p>}
                </div>
              </li>
            );
          })}
        </ul>
      )}

      {/* Loading / errors */}
      {config.isLoading && (
        <div className="relative py-10 flex flex-col items-center justify-center text-center">
          <Loader2 className="h-7 w-7 animate-spin text-primary mb-3" aria-hidden="true" />
          <p className="text-sm text-muted-foreground">Preparing donation options…</p>
        </div>
      )}
      {config.isError && (
        <div className="relative mb-3 rounded-xl border border-warning/40 bg-warning/10 p-3 text-xs flex items-start gap-2" role="status">
          {config.isFetching
            ? <Loader2 className="h-4 w-4 mt-0.5 shrink-0 animate-spin" aria-hidden="true" />
            : <AlertCircle className="h-4 w-4 mt-0.5 shrink-0" aria-hidden="true" />}
          <div>
            {config.isFetching
              ? 'The server is waking up — retrying automatically…'
              : kofi
                ? 'Could not reach the server, so live confirmation is off. You can still support on Ko-fi.'
                : 'Could not load donation options from the server.'}
            {configFailed && (
              <button onClick={() => config.refetch()} className="ml-1 underline font-medium">Retry now</button>
            )}
          </div>
        </div>
      )}
      {configUnavailable && !config.isError && (
        <p className="relative text-sm text-muted-foreground" role="status">
          Donations are not configured right now — please check back later.
        </p>
      )}

      {/* Confirmed! */}
      {confirmed && (
        <div
          className="relative mb-4 rounded-2xl border border-success/40 bg-success/10 p-4 text-center animate-fade-in-up"
          role="status"
          aria-live="polite"
          data-testid="donation-confirmed"
        >
          <div className="mx-auto h-12 w-12 rounded-full bg-success/20 flex items-center justify-center">
            <PartyPopper className="h-6 w-6 text-success" aria-hidden="true" />
          </div>
          <h3 className="mt-2 text-lg font-semibold">
            Thank you{confirmed.name && confirmed.name !== 'A supporter' ? `, ${confirmed.name}` : ''}!
          </h3>
          <p className="mt-1 text-sm text-muted-foreground">
            Ko-fi just confirmed your {KIND_LABELS[confirmed.type] ?? 'support'}
            {confirmed.amount > 0 ? ` of ${formatMoney(confirmed.amount, confirmed.currency)}` : ''}
            {confirmedCount > 1 ? ` (and ${confirmedCount - 1} more)` : ''}. It keeps DanStore fast, free and online.
          </p>
          {confirmed.message && (
            <p className="mt-2 text-xs italic text-muted-foreground">“{confirmed.message}”</p>
          )}
          <Button asChild className="mt-3 h-10 rounded-xl bg-gradient-primary">
            <Link to="/">Back to DanStore</Link>
          </Button>
        </div>
      )}

      {/* Pay */}
      {kofi && !confirmed && (
        <div className="relative space-y-3 animate-fade-in-up">
          <div className="grid grid-cols-2 gap-1 rounded-xl border border-border bg-muted/40 p-1" role="tablist" aria-label="How to pay">
            <button
              type="button"
              role="tab"
              aria-selected={mode === 'link'}
              onClick={() => setMode('link')}
              className={`h-9 rounded-lg text-xs font-medium transition-colors focus:outline-none focus:ring-2 focus:ring-ring ${mode === 'link' ? 'bg-background shadow-sm text-foreground' : 'text-muted-foreground hover:text-foreground'}`}
            >
              Open Ko-fi
            </button>
            <button
              type="button"
              role="tab"
              aria-selected={mode === 'embed'}
              onClick={() => setMode('embed')}
              className={`h-9 rounded-lg text-xs font-medium transition-colors focus:outline-none focus:ring-2 focus:ring-ring ${mode === 'embed' ? 'bg-background shadow-sm text-foreground' : 'text-muted-foreground hover:text-foreground'}`}
            >
              Pay on this page
            </button>
          </div>

          {mode === 'link' && (
            <div role="tabpanel" className="space-y-3">
              <Button asChild className="w-full h-12 rounded-xl bg-[#ff5e5b] hover:bg-[#ff4a47] text-white text-base font-semibold shadow-md">
                <a
                  href={kofi.url}
                  target="_blank"
                  rel="noopener noreferrer"
                  onClick={openKofi}
                  data-testid="kofi-open-link"
                >
                  <Coffee className="h-5 w-5 mr-2" aria-hidden="true" />
                  Support on Ko-fi
                  <ExternalLink className="h-4 w-4 ml-2 opacity-80" aria-hidden="true" />
                </a>
              </Button>
              <p className="text-center text-xs text-muted-foreground">
                Opens <span className="font-medium text-foreground">ko-fi.com/{kofi.username}</span> in a new tab.
                Pick any amount, one-off or monthly.
              </p>
            </div>
          )}

          {mode === 'embed' && (
            <div role="tabpanel" className="space-y-2">
              <div className="relative overflow-hidden rounded-xl border border-border bg-[#f9f9f9]">
                {!embedLoaded && (
                  <div className="absolute inset-0 flex flex-col items-center justify-center gap-2 text-xs text-muted-foreground" aria-hidden="true">
                    <Loader2 className="h-5 w-5 animate-spin text-primary" />
                    Loading Ko-fi…
                  </div>
                )}
                <iframe
                  title={`Support DanStore on Ko-fi (${kofi.username})`}
                  src={kofi.embedUrl}
                  height={EMBED_HEIGHT}
                  onLoad={() => { setEmbedLoaded(true); armWatch(); }}
                  loading="lazy"
                  referrerPolicy="strict-origin-when-cross-origin"
                  sandbox="allow-scripts allow-forms allow-popups allow-popups-to-escape-sandbox allow-same-origin allow-top-navigation-by-user-activation"
                  allow="payment"
                  className="block w-full border-0 bg-transparent"
                  style={{ minHeight: EMBED_HEIGHT }}
                  data-testid="kofi-embed"
                />
              </div>
              <p className="text-center text-xs text-muted-foreground">
                Panel not loading?{' '}
                <a href={kofi.url} target="_blank" rel="noopener noreferrer" onClick={openKofi} className="text-primary underline">
                  Open Ko-fi in a new tab
                </a>
                .
              </p>
            </div>
          )}

          {/* Live confirmation state */}
          <div className="rounded-xl border border-border bg-muted/30 p-3 text-xs" aria-live="polite" data-testid="donation-live-status">
            {live ? (
              <div className="flex items-start gap-2">
                {shouldPoll
                  ? <Loader2 className="h-4 w-4 mt-0.5 shrink-0 animate-spin text-primary" aria-hidden="true" />
                  : <Sparkles className="h-4 w-4 mt-0.5 shrink-0 text-primary" aria-hidden="true" />}
                <div className="flex-1">
                  <p className="font-medium text-foreground">
                    {shouldPoll
                      ? 'Listening for your payment…'
                      : since === null
                        ? 'Confirmed automatically'
                        : 'Paid on Ko-fi?'}
                  </p>
                  <p className="text-muted-foreground">
                    {shouldPoll
                      ? 'Ko-fi tells DanStore the moment a payment goes through. Keep this tab open and your thank-you will appear here — no need to tell us.'
                      : since === null
                        ? 'Ko-fi tells DanStore the moment a payment goes through, so once you pay your thank-you appears right here.'
                        : 'Live updates paused. Check for your confirmation whenever you are ready.'}
                  </p>
                  {since !== null && (
                    <button
                      type="button"
                      onClick={checkNow}
                      disabled={supporters.isFetching}
                      className="mt-1.5 inline-flex items-center gap-1 text-primary underline disabled:opacity-60"
                    >
                      <RefreshCw className={`h-3 w-3 ${supporters.isFetching ? 'animate-spin' : ''}`} aria-hidden="true" />
                      Check now
                    </button>
                  )}
                </div>
              </div>
            ) : (
              <p className="text-muted-foreground">
                After paying, Ko-fi sends your receipt by email. Thank you for keeping DanStore running!
              </p>
            )}
          </div>
        </div>
      )}

      {/* Supporter wall */}
      <div className="relative mt-5">
        <h3 className="flex items-center gap-1.5 text-xs font-semibold uppercase tracking-wide text-foreground">
          <Users className="h-3.5 w-3.5 text-primary" aria-hidden="true" />
          Recent supporters
        </h3>
        {supporters.isLoading && (
          <p className="mt-2 text-xs text-muted-foreground">Loading supporters…</p>
        )}
        {!supporters.isLoading && recent.length === 0 && (
          <p className="mt-2 text-xs text-muted-foreground">
            {supporters.isError
              ? 'Supporters could not be loaded right now.'
              : 'Verified supporters who choose to be listed appear here. Be the first!'}
          </p>
        )}
        {recent.length > 0 && (
          <ul className="mt-2 space-y-1.5" data-testid="supporter-wall">
            {recent.map((s) => (
              <li key={`${s.atUtc}-${s.name}-${s.amount}`} className="rounded-lg border border-border bg-background/60 px-3 py-2 text-xs">
                <div className="flex items-center justify-between gap-2">
                  <span className="font-medium text-foreground truncate">{s.name}</span>
                  <span className="shrink-0 text-muted-foreground">
                    {formatMoney(s.amount, s.currency)}
                    {s.isSubscription && (
                      <span className="ml-1 rounded-full bg-primary/10 px-1.5 py-px text-[10px] text-primary">
                        {s.tierName ? `${s.tierName} member` : 'monthly'}
                      </span>
                    )}
                    <span className="ml-1">· {s.timeAgo}</span>
                  </span>
                </div>
                {s.message && <p className="mt-0.5 text-muted-foreground break-words">“{s.message}”</p>}
              </li>
            ))}
          </ul>
        )}
      </div>
    </section>
  );
};
