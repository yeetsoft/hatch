import { afterEach, describe, expect, it, vi } from 'vitest';
import type { Stretch } from '../keep';

/* There is no DOM here to render into, so React is stood in for, as useShownList.test.ts does: `useState` keeps one
   slot, the effect is kept and run by hand, and `useSyncExternalStore` reads the version a test sets. */
let slot: unknown;
let effect: (() => void | (() => void)) | undefined;
let cleanup: (() => void) | undefined;

vi.mock('react', () => ({
  useSyncExternalStore: (_subscribe: unknown, get: () => unknown) => get(),
  useState: (init: unknown) => [slot === undefined ? init : slot, (next: unknown) => (slot = next)],
  useEffect: (run: () => void | (() => void)) => {
    effect = run;
  },
}));

const stretch = vi.fn<() => Promise<Stretch | undefined>>();
let version = 1;
vi.mock('../keep', () => ({ keep: { subscribe: () => () => {}, version: () => version, stretch } }));

const { useStretch } = await import('./useStretch');
const read = useStretch;

const flush = () => Promise.resolve().then(() => Promise.resolve());
const open: Stretch = { list: 'FERN', todo: 'TODO-3', startedAt: 1000, banked: 0 };

async function mount() {
  read();
  cleanup?.();
  cleanup = effect!() ?? undefined;
  await flush();
  return read();
}

afterEach(() => {
  cleanup?.();
  cleanup = undefined;
  slot = undefined;
  version = 1;
  stretch.mockReset();
});

describe('useStretch', () => {
  it('answers undefined before the first read, so no clock is drawn before it is known', () => {
    stretch.mockReturnValue(new Promise(() => {}));

    expect(read()).toBeUndefined();
  });

  it('answers the stretch once it is read', async () => {
    stretch.mockResolvedValue(open);

    expect(await mount()).toEqual(open);
  });

  it('reads again when keep moves, so another window’s change reaches it', async () => {
    stretch.mockResolvedValue(open);
    await mount();

    version = 2;
    stretch.mockResolvedValue(undefined);

    expect(await mount()).toBeUndefined();
    expect(stretch).toHaveBeenCalledTimes(2);
  });

  it('draws no clock where the phone cannot read its copy', async () => {
    stretch.mockRejectedValue(new Error('no database'));

    expect(await mount()).toBeUndefined();
  });

  it('drops an answer that lands after the effect was cleaned up', async () => {
    let land: (value: Stretch) => void = () => {};
    stretch.mockReturnValue(new Promise<Stretch>((resolve) => (land = resolve)));
    read();
    effect!()?.();

    land(open);
    await flush();

    expect(read()).toBeUndefined();
  });
});
