import { afterEach, describe, expect, it, vi } from 'vitest';

/* There is no DOM here to render into, so `useState` and `useEffect` are stood
   in for: the effect is kept, and run and cleaned up by hand, as useBusy.test.ts does. */
const setNow = vi.fn();
let effect: (() => void | (() => void)) | undefined;
vi.mock('react', () => ({
  useState: (init: () => unknown) => [init(), setNow],
  useEffect: (run: () => void | (() => void)) => {
    effect = run;
  },
}));

const { useNow } = await import('./useNow');

afterEach(() => {
  vi.useRealTimers();
  setNow.mockClear();
});

describe('useNow', () => {
  it('ticks the clock every 60 seconds, and stops on cleanup', () => {
    vi.useFakeTimers();

    useNow();
    const cleanup = effect!();

    vi.advanceTimersByTime(60_000);
    expect(setNow).toHaveBeenCalledTimes(1);

    vi.advanceTimersByTime(60_000);
    expect(setNow).toHaveBeenCalledTimes(2);

    cleanup?.();
    vi.advanceTimersByTime(60_000);
    expect(setNow).toHaveBeenCalledTimes(2);
  });
});
