import { useEffect, useRef } from 'react';
import { useLocation, useNavigationType } from 'react-router-dom';

/**
 * Starts each newly opened page at the top. Without this the router keeps
 * the old scroll position, so an app picked from a list at the bottom of one
 * page opened scrolled to the bottom of the next. Back and forward are left
 * to the browser, which returns visitors to where they were; links to a
 * #section scroll to that section. Replaced URLs (the search box keeping
 * the address in step as you type) never move the page.
 */
export const ScrollToTop = () => {
  const { pathname, search, hash } = useLocation();
  const navigationType = useNavigationType();
  const firstPath = useRef(pathname);

  // From the first move to another page on, each new page fades in
  // (index.css). The page the visitor arrived on never does: it was already
  // on screen before the script ran.
  useEffect(() => {
    if (pathname !== firstPath.current) document.documentElement.dataset.navigated = '';
  }, [pathname]);

  useEffect(() => {
    if (navigationType !== 'PUSH') return;
    const target = hash ? document.getElementById(decodeURIComponent(hash.slice(1))) : null;
    if (target) target.scrollIntoView();
    else window.scrollTo({ top: 0, left: 0, behavior: 'instant' as ScrollBehavior });
  }, [pathname, search, hash, navigationType]);

  return null;
};

export default ScrollToTop;
