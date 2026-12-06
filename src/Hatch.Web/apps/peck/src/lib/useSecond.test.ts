import { afterEach, describe, expect, it, vi } from 'vitest';

/* No DOM here: `useState` and `useEffect` are stood in for, and the effect run and cleaned up by hand, as useNow.test.ts does. */
const draw = vi.fn();
let effect: (() => void | (() => void)) | undefined;
let deps: unknown[] | undefined;
vi.mock('react', () => ({
  useState: () => [0, draw],
  useEffect: (run: () => void | (() => void), given?: unknown[]) => {
    effect = run;
    deps = given;
  },
}));

const listeners = new Map<string, () => void>();
const documentStub = {
  visibilityState: 'visible',
  addEventListener: (name: string, run: () => void) => listeners.set(name, run),
  removeEventListener: (name: string) => listeners.delete(name),
};
vi.stubGlobal('document', documentStub);

const { useSecond } = await import('./useSecond');

afterEach(() => {
  vi.useRealTimers();
  draw.mockClear();
  listeners.clear();
  documentStub.visibilityState = 'visible';
});

describe('useSecond', () => {
  it('draws every second, and stops on cleanup', () => {
    vi.useFakeTimers();

    useSecond();
    const cleanup = effect!();
    vi.advanceTimersByTime(3000);
    expect(draw).toHaveBeenCalledTimes(3);

    cleanup?.();
    vi.advanceTimersByTime(3000);
    expect(draw).toHaveBeenCalledTimes(3);
  });

  it('answers the time at the draw, not a count of ticks', () => {
    vi.useFakeTimers();
    vi.setSystemTime(new Date('2026-12-06T09:00:00Z'));

    expect(useSecond()).toBe(Date.parse('2026-12-06T09:00:00Z'));
  });

  it('draws at once when the page comes back to the front, and not while it is hidden', () => {
    vi.useFakeTimers();
    useSecond();
    effect!();

    documentStub.visibilityState = 'hidden';
    listeners.get('visibilitychange')!();
    expect(draw).not.toHaveBeenCalled();

    documentStub.visibilityState = 'visible';
    listeners.get('visibilitychange')!();
    expect(draw).toHaveBeenCalledTimes(1);
  });

  it('draws nothing while off, and lets go of the page when cleaned up', () => {
    vi.useFakeTimers();

    useSecond(false);
    expect(deps).toEqual([false]);
    expect(effect!()).toBeUndefined();
    vi.advanceTimersByTime(5000);
    expect(draw).not.toHaveBeenCalled();

    useSecond(true);
    effect!()?.();
    expect(listeners.has('visibilitychange')).toBe(false);
  });
});
