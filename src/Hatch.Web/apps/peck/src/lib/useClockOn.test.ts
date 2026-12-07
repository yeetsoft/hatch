import { afterEach, describe, expect, it, vi } from 'vitest';

/* There is no DOM here to render into, so React is stood in for, as useStretch.test.ts does: `useState` keeps one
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

const clockOn = vi.fn<() => Promise<boolean>>();
let version = 1;
vi.mock('../keep', () => ({ keep: { subscribe: () => () => {}, version: () => version, clockOn } }));

const { useClockOn } = await import('./useClockOn');
const read = useClockOn;

const flush = () => Promise.resolve().then(() => Promise.resolve());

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
  clockOn.mockReset();
});

describe('useClockOn', () => {
  it('answers undefined before the first read, so no clock starts before it is known', () => {
    clockOn.mockReturnValue(new Promise(() => {}));

    expect(read()).toBeUndefined();
  });

  it('answers the setting once it is read, off as well as on', async () => {
    clockOn.mockResolvedValue(false);
    expect(await mount()).toBe(false);

    version = 2;
    clockOn.mockResolvedValue(true);
    expect(await mount()).toBe(true);
    expect(clockOn).toHaveBeenCalledTimes(2);
  });

  it('answers undefined where the phone cannot read its copy', async () => {
    clockOn.mockRejectedValue(new Error('no database'));

    expect(await mount()).toBeUndefined();
  });

  it('drops an answer that lands after the effect was cleaned up', async () => {
    let land: (value: boolean) => void = () => {};
    clockOn.mockReturnValue(new Promise<boolean>((resolve) => (land = resolve)));
    read();
    effect!()?.();

    land(false);
    await flush();

    expect(read()).toBeUndefined();
  });
});
