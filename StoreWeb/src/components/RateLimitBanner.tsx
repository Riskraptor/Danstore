import { useEffect } from 'react';
import { Timer } from 'lucide-react';
import { Link } from 'react-router-dom';
import {
  clearRateLimit,
  rateLimitRemainingSeconds,
  subscribeRateLimit,
} from '@/lib/rateLimit';
import { useBrowserState } from '@/lib/hydration';

const format = (seconds: number) => {
  if (seconds <= 0) return '0s';
  if (seconds < 60) return `${seconds}s`;
  const m = Math.floor(seconds / 60);
  const s = seconds % 60;
  return `${m}m ${s.toString().padStart(2, '0')}s`;
};

/**
 * One persistent countdown while the request limit is in effect, instead of a
 * new toast for every rejected request. It cannot be dismissed, because it
 * reflects a server-side window that dismissing would not change; it clears
 * itself the moment the window elapses.
 */
export const RateLimitBanner = () => {
  // The window is saved in this browser; pages rendered at build time show
  // the banner once React has started.
  const [secondsLeft, setSecondsLeft] = useBrowserState(rateLimitRemainingSeconds, 0);

  useEffect(() => subscribeRateLimit(() => setSecondsLeft(rateLimitRemainingSeconds())), [setSecondsLeft]);

  useEffect(() => {
    if (secondsLeft <= 0) return;
    const id = window.setInterval(() => {
      const next = rateLimitRemainingSeconds();
      setSecondsLeft(next);
      if (next <= 0) clearRateLimit();
    }, 1000);
    return () => window.clearInterval(id);
  }, [secondsLeft, setSecondsLeft]);

  if (secondsLeft <= 0) return null;

  const total = Math.max(secondsLeft, 1);

  return (
    // Anchored to the bottom of the viewport so it never competes with the
    // sticky header, and stays visible wherever the visitor has scrolled.
    <div
      role="status"
      aria-live="polite"
      className="animate-fade-in fixed bottom-4 left-1/2 z-50 w-[min(28rem,calc(100vw-2rem))] -translate-x-1/2 overflow-hidden rounded-lg border border-border bg-popover shadow-flyout"
    >
      <div className="flex items-center gap-3 px-4 py-2.5">
        <Timer className="h-4 w-4 shrink-0 text-warning" aria-hidden="true" />
        <p className="min-w-0 flex-1 text-[0.8125rem] text-foreground">
          <span className="font-medium">Request limit reached.</span>{' '}
          <span className="text-muted-foreground">
            Lookups resume in{' '}
            <span className="font-mono font-medium tabular-nums text-foreground">
              {format(secondsLeft)}
            </span>
          </span>
        </p>
        <Link
          to="/donate"
          className="shrink-0 rounded text-[0.8125rem] font-medium text-primary-text hover:underline focus:outline-none focus-visible:ring-2 focus-visible:ring-ring"
        >
          Why?
        </Link>
      </div>
      <div className="h-0.5 w-full bg-warning/20">
        <div
          className="h-full bg-warning transition-[width] duration-1000 ease-linear"
          style={{ width: `${Math.min(100, (secondsLeft / total) * 100)}%` }}
        />
      </div>
    </div>
  );
};

export default RateLimitBanner;
