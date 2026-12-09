/**
 * Short notices ("Link copied") without loading the toast library with the
 * page. Calls wait in a queue here; App mounts the toaster (sonner, in its
 * own chunk) on the first notice and it shows everything waiting.
 */
export interface Notice {
  kind: 'success' | 'error' | 'info';
  title: string;
  description?: string;
}

const queue: Notice[] = [];
const listeners = new Set<() => void>();

const push = (notice: Notice) => {
  queue.push(notice);
  listeners.forEach((listener) => listener());
};

export const notify = {
  success: (title: string) => push({ kind: 'success', title }),
  error: (title: string) => push({ kind: 'error', title }),
  info: (title: string, description?: string) => push({ kind: 'info', title, description }),
};

/** Calls `listener` now if notices are waiting, then on every new one. Returns an unsubscribe. */
export const onNotice = (listener: () => void) => {
  listeners.add(listener);
  if (queue.length) listener();
  return () => {
    listeners.delete(listener);
  };
};

/** Removes and returns the waiting notices. */
export const takeNotices = (): Notice[] => queue.splice(0);
