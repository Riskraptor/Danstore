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

const PROBE_KEY = `${POPUP_STORAGE_KEY}:probe`;

/**
 * The saved state, or null when this browser can't keep one: then the card
 * never shows, because it couldn't remember "Not now". Storage that can be
 * read but not written (some private modes, a full quota) counts as that too.
 */
const load = (): PopupState | null => {
  try {
    const state = readPopupState(localStorage.getItem(POPUP_STORAGE_KEY));
    localStorage.setItem(PROBE_KEY, '1');
    localStorage.removeItem(PROBE_KEY);
    return state;
  } catch {
    return null;
  }
};

const save = (state: PopupState) => {
  try {
    localStorage.setItem(POPUP_STORAGE_KEY, JSON.stringify(state));
  } catch {
    // Rare: load() found storage writable. The card still closes for now,
    // but may come back on the next visit.
  }
};

/**
 * Moves the focus from the closing card to the page's main content, rather
 * than letting it drop to <body>: the next Tab then reaches the page's first
 * control (the search box on the home page). The temporary tabindex goes
 * again as soon as the focus moves on.
 */
const focusPage = () => {
  const main = document.querySelector('main');
  if (!(main instanceof HTMLElement)) return;
  if (!main.hasAttribute('tabindex')) {
    main.setAttribute('tabindex', '-1');
    main.style.outline = 'none';
    main.addEventListener(
      'blur',
      () => {
        main.removeAttribute('tabindex');
        main.style.removeProperty('outline');
      },
      { once: true },
    );
  }
  main.focus({ preventScroll: true });
};

/**
 * A small card offering the DanStore Windows app, in the bottom-right corner
 * (a bottom sheet on narrow screens). It appears as soon as the page has
 * started, doesn't block the page or take the focus, and comes first in the
 * tab order. On an app page it opens that app in DanStore instead.
 * src/lib/appPopup.ts decides when it shows.
 *
 * Nothing renders until React runs in the browser: the build-time HTML never
 * holds it, so hydration matches.
 */
export const AppPopup = () => {
  const { pathname } = useLocation();
  const [visit, setVisit] = useState<{ state: PopupState; platform: Platform; startedAt: Date } | null>(null);
  // The app page where "Open in DanStore" was chosen: the card stays there,
  // offering the download in case the app didn't open, until the visitor
  // closes it or leaves the page.
  const [openedOn, setOpenedOn] = useState<string | null>(null);
  // What is saved now, including this visit once it has been counted.
  const latest = useRef<PopupState | null>(null);
  const counted = useRef(false);
  const card = useRef<HTMLDivElement>(null);
  const getAppLink = useRef<HTMLAnchorElement>(null);
  const focusGetApp = useRef(false);
  const titleId = useId();
  const textId = useId();

  // After hydration, at once: read what this browser saved.
  useEffect(() => {
    const platform = currentPlatform();
    if (platform === 'other') return;
    const saved = load();
    if (!saved) return;
    const startedAt = new Date();
    const state = restIfIgnored(saved, startedAt);
    if (state !== saved) save(state);
    latest.current = state;
    setVisit({ state, platform, startedAt });
  }, []);

  const opened = openedOn !== null && openedOn === pathname;
  // Leaving the page ends that offer: coming back to it (Back) doesn't bring it back.
  useEffect(() => {
    setOpenedOn((page) => (page === pathname ? page : null));
  }, [pathname]);
  const showing = visit !== null && (opened || shouldShow(visit.state, visit.startedAt, pathname, visit.platform));

  // Count the visit the first time the card is seen. Only what is saved
  // changes: the card stays up for the rest of this visit, even when that
  // was the last visit counted.
  useEffect(() => {
    if (!showing || counted.current || !latest.current) return;
    counted.current = true;
    latest.current = recordShown(latest.current, new Date());
    save(latest.current);
  }, [showing]);

  /** Saves the choice; the card goes unless it is showing the download offer. */
  const remember = useCallback((how: DismissedBy) => {
    const next = dismiss(latest.current ?? { shownVisits: 0 }, new Date(), how);
    latest.current = next;
    save(next);
    setVisit((v) => (v ? { ...v, state: next } : v));
  }, []);

  /** Not now, the close button and Escape. */
  const putAway = useCallback(() => {
    // After Open in DanStore it is already put away, for 90 days.
    if (!opened) remember('not-now');
    if (card.current?.contains(document.activeElement)) focusPage();
    setOpenedOn(null);
  }, [opened, remember]);

  const openInApp = () => {
    remember('download');
    focusGetApp.current = !!card.current?.contains(document.activeElement);
    setOpenedOn(pathname);
  };

  useEffect(() => {
    if (!opened || !focusGetApp.current) return;
    focusGetApp.current = false;
    getAppLink.current?.focus();
  }, [opened]);

  // Escape is Not now, when the focus is in the card or nowhere in particular
  // (it is left to menus and dialogs that have the focus). Heard first, in the
  // capture phase, and marked as handled: the site's own Escape shortcut
  // (useKeyboardShortcuts) blurs whatever has the focus, which would undo
  // the move to the page.
  useEffect(() => {
    if (!showing) return;
    const onKeyDown = (event: KeyboardEvent) => {
      if (event.key !== 'Escape' || event.defaultPrevented) return;
      const active = document.activeElement;
      if (active && active !== document.body && !card.current?.contains(active)) return;
      event.preventDefault();
      putAway();
    };
    document.addEventListener('keydown', onKeyDown, true);
    return () => document.removeEventListener('keydown', onKeyDown, true);
  }, [showing, putAway]);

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
        {opened ? (
          <div className="min-w-0 flex-1">
            <h2 id={titleId} className="pt-0.5 text-sm font-semibold text-foreground">
              Didn’t open?
            </h2>
            <p id={textId} className="mt-0.5 text-[0.8125rem] leading-snug">
              <Link ref={getAppLink} to="/windows" className="text-primary-text hover:underline">
                Get DanStore for Windows
              </Link>
            </p>
          </div>
        ) : (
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
                  <a href={openInAppLink(productId)} onClick={openInApp}>
                    Open in DanStore
                  </a>
                ) : (
                  <Link to="/windows" onClick={() => remember('download')}>
                    Download
                  </Link>
                )}
              </Button>
              <Button type="button" variant="ghost" size="sm" onClick={putAway}>
                Not now
              </Button>
            </div>
            {productId && (
              <p className="mt-2.5 text-[0.8125rem]">
                <Link to="/windows" onClick={() => remember('download')} className="text-primary-text hover:underline">
                  Don’t have DanStore? Get it free
                </Link>
              </p>
            )}
          </div>
        )}
        <button
          type="button"
          onClick={putAway}
          aria-label="Close"
          className="-mr-1.5 -mt-1.5 flex h-8 w-8 shrink-0 items-center justify-center rounded-md text-muted-foreground transition-colors hover:bg-accent hover:text-foreground focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring"
        >
          <X className="h-4 w-4" aria-hidden="true" />
        </button>
      </div>
    </div>
  );
};
