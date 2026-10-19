import { useCallback, useEffect, useRef, useState } from 'react';
import { handOffDownload, type HandoffPhase } from '@/lib/downloadHandoff';

/** How long "Started" and its hint stay up before the button resets. */
const STARTED_MS = 10_000;

/**
 * The hand-off state of one download link. A new or withdrawn link (fresh
 * links, expiry, the row going away) cancels a hand-off that has not
 * navigated yet and resets the state.
 */
export const useDownloadHandoff = (url: string | undefined) => {
  const [phase, setPhase] = useState<HandoffPhase>('idle');
  const controller = useRef<AbortController | null>(null);

  useEffect(() => {
    setPhase('idle');
    return () => controller.current?.abort();
  }, [url]);

  useEffect(() => {
    if (phase !== 'started') return;
    const id = window.setTimeout(() => setPhase('idle'), STARTED_MS);
    return () => window.clearTimeout(id);
  }, [phase]);

  const start = useCallback(() => {
    if (!url) return;
    controller.current?.abort();
    const next = new AbortController();
    controller.current = next;
    handOffDownload(url, { onPhase: setPhase, signal: next.signal }).catch(() => setPhase('idle'));
  }, [url]);

  return { phase, busy: phase === 'queued' || phase === 'starting', start };
};
