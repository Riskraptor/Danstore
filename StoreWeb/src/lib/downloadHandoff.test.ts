import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { CAPTURE_WINDOW_MS, HANDOFF_DELAY_MS, handOffDownload, type HandoffPhase } from './downloadHandoff';

const URL_A = 'http://tlu.dl.delivery.mp.microsoft.com/filestreamingservice/files/a?P1=1&P2=sig%3D';
const URL_B = 'http://tlu.dl.delivery.mp.microsoft.com/filestreamingservice/files/b?P1=1&P2=sig';

const track = () => {
  const phases: HandoffPhase[] = [];
  return { phases, onPhase: (p: HandoffPhase) => phases.push(p), last: () => phases[phases.length - 1] };
};

describe('handOffDownload', () => {
  beforeEach(() => {
    vi.useFakeTimers();
  });
  afterEach(async () => {
    // Drain the shared queue so one test's hand-off never delays the next.
    await vi.runAllTimersAsync();
    vi.useRealTimers();
  });

  it('spins before navigating this tab to the exact URL, then gives the downloader time', async () => {
    const navigate = vi.fn();
    const a = track();
    const done = handOffDownload(URL_A, { onPhase: a.onPhase, navigate });

    expect(a.last()).toBe('starting');
    await vi.advanceTimersByTimeAsync(HANDOFF_DELAY_MS - 1);
    expect(navigate).not.toHaveBeenCalled();

    await vi.advanceTimersByTimeAsync(1);
    expect(navigate).toHaveBeenCalledTimes(1);
    expect(navigate).toHaveBeenCalledWith(URL_A);
    expect(a.last()).toBe('starting');

    await vi.advanceTimersByTimeAsync(CAPTURE_WINDOW_MS);
    await done;
    expect(a.last()).toBe('started');
  });

  it('queues a second download until the first has had its capture window', async () => {
    const navigate = vi.fn();
    const a = track();
    const b = track();
    handOffDownload(URL_A, { onPhase: a.onPhase, navigate });
    handOffDownload(URL_B, { onPhase: b.onPhase, navigate });

    expect(b.last()).toBe('queued');
    await vi.advanceTimersByTimeAsync(HANDOFF_DELAY_MS + CAPTURE_WINDOW_MS - 1);
    expect(navigate.mock.calls).toEqual([[URL_A]]);
    expect(b.last()).toBe('queued');

    await vi.advanceTimersByTimeAsync(1);
    expect(b.last()).toBe('starting');
    await vi.advanceTimersByTimeAsync(HANDOFF_DELAY_MS);
    expect(navigate.mock.calls).toEqual([[URL_A], [URL_B]]);
  });

  it('a hand-off cancelled before it navigates never navigates and frees the queue', async () => {
    const navigate = vi.fn();
    const a = track();
    const b = track();
    const controller = new AbortController();
    handOffDownload(URL_A, { onPhase: a.onPhase, navigate, signal: controller.signal });

    await vi.advanceTimersByTimeAsync(HANDOFF_DELAY_MS / 2);
    controller.abort();
    handOffDownload(URL_B, { onPhase: b.onPhase, navigate });
    await vi.advanceTimersByTimeAsync(HANDOFF_DELAY_MS / 2);
    expect(a.last()).toBe('idle');

    // B only waits out its own spinner, not A's capture window.
    await vi.advanceTimersByTimeAsync(HANDOFF_DELAY_MS);
    expect(navigate.mock.calls).toEqual([[URL_B]]);
  });

  it('a hand-off cancelled after navigating still holds the next one back', async () => {
    const navigate = vi.fn();
    const b = track();
    const controller = new AbortController();
    handOffDownload(URL_A, { onPhase: () => {}, navigate, signal: controller.signal });
    await vi.advanceTimersByTimeAsync(HANDOFF_DELAY_MS);
    controller.abort();

    handOffDownload(URL_B, { onPhase: b.onPhase, navigate });
    await vi.advanceTimersByTimeAsync(CAPTURE_WINDOW_MS + HANDOFF_DELAY_MS - 1);
    expect(navigate.mock.calls).toEqual([[URL_A]]);
    await vi.advanceTimersByTimeAsync(1);
    expect(navigate.mock.calls).toEqual([[URL_A], [URL_B]]);
  });

  it('a navigation that throws does not jam the queue', async () => {
    const failing = vi.fn(() => {
      throw new Error('blocked');
    });
    const navigate = vi.fn();
    const first = handOffDownload(URL_A, { onPhase: () => {}, navigate: failing });
    const firstFailed = expect(first).rejects.toThrow('blocked');
    await vi.advanceTimersByTimeAsync(HANDOFF_DELAY_MS);
    await firstFailed;

    handOffDownload(URL_B, { onPhase: () => {}, navigate });
    await vi.advanceTimersByTimeAsync(HANDOFF_DELAY_MS);
    expect(navigate).toHaveBeenCalledWith(URL_B);
  });
});
