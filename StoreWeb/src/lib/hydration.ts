import { useEffect, useState, useSyncExternalStore } from 'react';

/**
 * Pages rendered to HTML at build time (scripts/prerender.mjs) mark #root
 * with the address they were rendered for. The browser then hydrates that
 * HTML (keeps it and attaches React to it) instead of drawing the page again.
 */
export const PRERENDERED_ATTR = 'data-prerendered';

// Query parameters that only tell analytics where a visit came from. Nothing
// reads them, so the page looks the same with or without them.
const TRACKING_PARAM = /^(utm_[a-z]+|fbclid|gclid|msclkid)$/i;

/**
 * Whether #root's HTML is the page this address would render, so React can
 * hydrate it. It isn't when the server sent another page's HTML (404.html
 * for an unknown address, packages.html for /packages/<id>, index.html for
 * /user/<id>) or when the query string changes what the page shows
 * (/?q=..., /packages?id=...): React then draws the page from scratch.
 */
export const canHydrate = (prerenderedPath: string | null, pathname: string, search: string): boolean => {
  if (!prerenderedPath || prerenderedPath !== pathname) return false;
  for (const key of new URLSearchParams(search).keys()) {
    if (!TRACKING_PARAM.test(key)) return false;
  }
  return true;
};

const subscribeNothing = () => () => {};

/**
 * False while React hydrates build-time HTML (and while rendering it at build
 * time), true otherwise. Anything that depends on the visitor's browser
 * (saved settings, the clock) must render as it did at build time until this
 * is true, or the HTML and React disagree.
 */
export const useHydrated = (): boolean =>
  useSyncExternalStore(
    subscribeNothing,
    () => true,
    () => false,
  );

/**
 * useState for a value kept in the browser (localStorage, sessionStorage).
 * It starts from `read()` when React draws the page itself. While hydrating
 * it starts from `buildTimeValue`, as the HTML was rendered with, and
 * switches to `read()` straight after. `settled` is false until then.
 */
export const useBrowserState = <T,>(read: () => T, buildTimeValue: T) => {
  const startedHydrating = useStartedHydrating();
  const [value, setValue] = useState<T>(() => (startedHydrating ? buildTimeValue : read()));
  const [settled, setSettled] = useState(!startedHydrating);
  useEffect(() => {
    if (!startedHydrating) return;
    setValue(read());
    setSettled(true);
    // Once, after hydration: `read` gives the saved value at that moment.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [startedHydrating]);
  return [value, setValue, settled] as const;
};

/** Whether this component's first render was part of hydration (or of the build-time render). */
export const useStartedHydrating = (): boolean => {
  const hydrated = useHydrated();
  const [startedHydrating] = useState(!hydrated);
  return startedHydrating;
};
