import { afterEach, describe, expect, it, vi } from 'vitest';
import type { ShownList, Status } from '../keep';

/* There is no DOM here to render into, so `useState` and `useEffect` are stood
   in for: the effect is kept, and run and cleaned up by hand, as useBusy.test.ts
   does. `useSyncExternalStore` just reads the snapshot once. */
let state: unknown;
const setState = vi.fn((next: unknown) => (state = next));
let effect: (() => void | (() => void)) | undefined;

vi.mock('react', () => ({
  useSyncExternalStore: (_subscribe: unknown, get: () => unknown) => get(),
  useState: (init: unknown) => {
    if (state === undefined) state = typeof init === 'function' ? (init as () => unknown)() : init;
    return [state, setState];
  },
  useEffect: (run: () => void | (() => void)) => {
    effect = run;
  },
}));

const shownList = vi.fn();
const version = vi.fn(() => 1);
const status = vi.fn<() => Status>(() => ({ lastTried: null, failure: null }));

vi.mock('../keep', () => ({
  keep: {
    subscribe: () => () => {},
    version,
    shownList,
    status,
  },
}));

const { useShownList } = await import('./useShownList');

const flush = () => Promise.resolve().then(() => Promise.resolve());

afterEach(() => {
  state = undefined;
  setState.mockClear();
  shownList.mockReset();
  status.mockReset();
});

describe('useShownList', () => {
  it('answers found once the list is read', async () => {
    const list = { key: 'AAA' } as unknown as ShownList;
    shownList.mockResolvedValue(list);

    useShownList('AAA');
    effect!();
    await flush();

    expect(setState).toHaveBeenCalledWith({ kind: 'found', list });
  });

  it('answers none once Hatch has been tried and the list is not there', async () => {
    shownList.mockResolvedValue(undefined);
    status.mockReturnValue({ lastTried: 1000, failure: null });

    useShownList('AAA');
    effect!();
    await flush();

    expect(setState).toHaveBeenCalledWith({ kind: 'none' });
  });

  it('stays loading, never none, before Hatch has been tried once', async () => {
    shownList.mockResolvedValue(undefined);
    status.mockReturnValue({ lastTried: null, failure: null });

    useShownList('AAA');
    effect!();
    await flush();

    expect(setState).toHaveBeenCalledWith({ kind: 'loading' });
  });

  it('drops an answer that comes back after the effect was cleaned up', async () => {
    let resolve!: (value: ShownList | undefined) => void;
    shownList.mockReturnValue(new Promise((r) => (resolve = r)));

    useShownList('AAA');
    const cleanup = effect!();
    cleanup?.();
    resolve(undefined);
    await flush();

    expect(setState).not.toHaveBeenCalled();
  });
});
