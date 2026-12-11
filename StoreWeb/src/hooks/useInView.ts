import { useEffect, useRef, useState } from 'react';

/**
 * Whether an element has come near the visible part of the page (within
 * `margin` above or below it), for content that should load only when the
 * visitor scrolls to it. Stays true once it has. With `watch` false nothing
 * is observed and it stays false. Browsers without IntersectionObserver get
 * true at once.
 */
export const useInView = <T extends Element>(watch = true, margin = '200px') => {
  const ref = useRef<T>(null);
  const [inView, setInView] = useState(false);

  useEffect(() => {
    const element = ref.current;
    if (!watch || inView || !element) return;
    if (typeof IntersectionObserver === 'undefined') {
      setInView(true);
      return;
    }
    const observer = new IntersectionObserver(
      (entries) => {
        if (!entries.some((entry) => entry.isIntersecting)) return;
        setInView(true);
        observer.disconnect();
      },
      { rootMargin: `${margin} 0px` },
    );
    observer.observe(element);
    return () => observer.disconnect();
  }, [watch, inView, margin]);

  return [ref, inView] as const;
};
