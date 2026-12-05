import { afterEach, describe, expect, it, vi } from 'vitest';
import { busyReasons, isBusy } from './busy';

/* There is no DOM here to render into, so `useEffect` is stood in for: the
   effect is kept, and run and cleaned up by hand. */
let effect: (() => void | (() => void)) | undefined;
vi.mock('react', () => ({
  useEffect: (run: () => void | (() => void)) => {
    effect = run;
  },
}));

const { useBusy, useBusyDraft } = await import('./useBusy');

/** Renders once and runs the effect; the result is its cleanup. */
function render(hook: () => void): () => void {
  effect = undefined;
  hook();
  return effect!() ?? (() => {});
}

afterEach(() => {
  expect(isBusy()).toBe(false);
});

describe('useBusy', () => {
  it('holds while active, and lets go on cleanup', () => {
    const cleanup = render(() => useBusy(true, 'sheet'));

    expect(busyReasons()).toEqual(['sheet']);

    cleanup();

    expect(isBusy()).toBe(false);
  });

  it('holds nothing while not active', () => {
    render(() => useBusy(false, 'sheet'));

    expect(isBusy()).toBe(false);
  });
});

describe('useBusyDraft', () => {
  it('is busy while the draft is not what was saved', () => {
    const cleanup = render(() => useBusyDraft('half a sentence', ''));

    expect(busyReasons()).toEqual(['draft']);

    cleanup();
  });

  it.each([
    ['nothing typed', '', ''],
    ['typed text that is saved', 'done', 'done'],
  ])('is not busy with %s', (_, draft, saved) => {
    render(() => useBusyDraft(draft, saved));

    expect(isBusy()).toBe(false);
  });
});
