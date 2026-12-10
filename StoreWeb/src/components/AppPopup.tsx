import { useCallback, useEffect, useId, useRef, useState } from 'react';
import { Link, useLocation } from 'react-router-dom';
import { X } from 'lucide-react';
import { Button } from './ui/button';
import { LogoMark } from './Logo';
import {
  POPUP_STORAGE_KEY,
  currentPlatform,
  dismiss,
  openInAppLink,
  productIdFromPath,
  readPopupState,
  recordShown,
  restIfIgnored,
  shouldShow,
  type DismissedBy,
  type Platform,
  type PopupState,
} from '@/lib/appPopup';

/** How long after the page has started the card appears. */
const SHOW_AFTER_MS = 1000;

/** The saved state, or null when this browser can't keep one (then the card never shows: it couldn't remember "Not now"). */
const load = (): PopupState | null => {
  try {
    return readPopupState(localStorage.getItem(POPUP_STORAGE_KEY));
  } catch {
    return null;
  }
};

const save = (state: PopupState) => {
  try {
    localStorage.setItem(POPUP_STORAGE_KEY, JSON.stringify(state));
  } catch {
    // Not kept; the card stays closed for the rest of this visit anyway.
  }
};

/**
 * A small card offering the DanStore Windows app, in the bottom-right corner
 * (a bottom sheet on narrow screens). It doesn't block the page or take the
 * focus, but it comes first in the tab order. On an app page it opens that
 * app in DanStore instead. src/lib/appPopup.ts decides when it shows.
 *
 * Nothing renders until React runs in the browser: the build-time HTML never
 * holds it, so hydration matches.
 */
export const AppPopup = () => {
  const { pathname } = useLocation();
  const [visit, setVisit] = useState<{ state: PopupState; platform: Platform; startedAt: Date } | null>(null);
  const [due, setDue] = useState(false);
  // What is saved now, including this visit once it has been counted.
  const latest = useRef<PopupState | null>(null);
  const counted = useRef(false);
  const card = useRef<HTMLDivElement>(null);
  const titleId = useId();
  const textId = useId();

  useEffect(() => {
    const saved = load();
    if (!saved) return;
    const startedAt = new Date();
    const state = restIfIgnored(saved, startedAt);
    if (state !== saved) save(state);
    latest.current = state;
    setVisit({ state, platform: currentPlatform(), startedAt });
    const timer = window.setTimeout(() => setDue(true), SHOW_AFTER_MS);
    return () => window.clearTimeout(timer);
  }, []);

  const showing = due && visit !== null && shouldShow(visit.state, visit.startedAt, pathname, visit.platform);

  // Count the visit the first time the card is seen. Only what is saved
  // changes: the card stays up for the rest of this visit, even when that
  // was the last visit counted.
  useEffect(() => {
    if (!showing || counted.current || !latest.current) return;
    counted.current = true;
    latest.current = recordShown(latest.current, new Date());
    save(latest.current);
  }, [showing]);

  const close = useCallback((how: DismissedBy) => {
    const next = dismiss(latest.current ?? { shownVisits: 0 }, new Date(), how);
    latest.current = next;
    save(next);
    setVisit((v) => (v ? { ...v, state: next } : v));
  }, []);

  // Escape is Not now, when the focus is in the card or nowhere in particular
  // (it is left to menus and dialogs that have the focus).
  useEffect(() => {
    if (!showing) return;
    const onKeyDown = (event: KeyboardEvent) => {
      if (event.key !== 'Escape' || event.defaultPrevented) return;
      const active = document.activeElement;
      if (!active || active === document.body || card.current?.contains(active)) close('not-now');
    };
    document.addEventListener('keydown', onKeyDown);
    return () => document.removeEventListener('keydown', onKeyDown);
  }, [showing, close]);

  if (!showing) return null;

  const productId = productIdFromPath(pathname);

  return (
    <div
      ref={card}
      role="dialog"
      aria-modal="false"
      aria-labelledby={titleId}
      aria-describedby={textId}
      className="animate-fade-in fixed inset-x-0 bottom-0 z-40 rounded-t-lg border-t border-border bg-popover p-4 pb-[max(1rem,env(safe-area-inset-bottom))] text-popover-foreground shadow-flyout sm:inset-x-auto sm:bottom-4 sm:right-4 sm:w-[22.5rem] sm:rounded-lg sm:border sm:pb-4"
    >
      <div className="flex items-start gap-3">
        <LogoMark size={40} />
        <div className="min-w-0 flex-1">
          <h2 id={titleId} className="pt-0.5 text-sm font-semibold text-foreground">
            {productId ? 'Open this app in DanStore' : 'Get DanStore for Windows'}
          </h2>
          <p id={textId} className="mt-0.5 text-[0.8125rem] leading-snug text-muted-foreground">
            {productId ? 'Install it in one click, no sign-in.' : 'Install Store apps in one click, no sign-in.'}
          </p>
          <div className="mt-3 flex flex-wrap items-center gap-2">
            <Button asChild size="sm">
              {productId ? (
                <a href={openInAppLink(productId)} onClick={() => close('download')}>
                  Open in DanStore
                </a>
              ) : (
                <Link to="/windows" onClick={() => close('download')}>
                  Download
                </Link>
              )}
            </Button>
            <Button type="button" variant="ghost" size="sm" onClick={() => close('not-now')}>
              Not now
            </Button>
          </div>
          {productId && (
            <p className="mt-2.5 text-[0.8125rem]">
              <Link to="/windows" onClick={() => close('download')} className="text-primary-text hover:underline">
                Don’t have it? Get DanStore
              </Link>
            </p>
          )}
        </div>
        <button
          type="button"
          onClick={() => close('not-now')}
          aria-label="Close"
          className="-mr-1.5 -mt-1.5 flex h-8 w-8 shrink-0 items-center justify-center rounded-md text-muted-foreground transition-colors hover:bg-accent hover:text-foreground focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring"
        >
          <X className="h-4 w-4" aria-hidden="true" />
        </button>
      </div>
    </div>
  );
};

export default AppPopup;
