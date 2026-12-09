import { describe, expect, it, vi } from 'vitest';
import { notify, onNotice, takeNotices } from './notify';

describe('notify', () => {
  it('keeps notices until the toaster takes them, in order', () => {
    notify.success('Link copied');
    notify.info('Updating DanStore', 'Reloading…');
    expect(takeNotices()).toEqual([
      { kind: 'success', title: 'Link copied' },
      { kind: 'info', title: 'Updating DanStore', description: 'Reloading…' },
    ]);
    expect(takeNotices()).toEqual([]);
  });

  it('tells a late listener about notices that are already waiting, and about new ones', () => {
    notify.error('Could not copy');
    const listener = vi.fn();
    const stop = onNotice(listener);
    expect(listener).toHaveBeenCalledTimes(1);
    notify.success('Copied');
    expect(listener).toHaveBeenCalledTimes(2);
    stop();
    notify.success('Copied again');
    expect(listener).toHaveBeenCalledTimes(2);
    expect(takeNotices().map((n) => n.title)).toEqual(['Could not copy', 'Copied', 'Copied again']);
  });
});
