import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

/* There is no DOM here to render into, so React is stood in for, as useClockOn.test.ts does: each `useState` keeps a
   slot in order, each effect is kept and run by hand, and `useSyncExternalStore` reads the value a test sets. */
let slots: unknown[] = [];
let at = 0;
let effects: (() => void | (() => void))[] = [];

vi.mock('react', () => ({
  useSyncExternalStore: (_subscribe: unknown, get: () => unknown) => get(),
  useState: (init: unknown) => {
    const index = at++;
    if (!(index in slots)) slots[index] = typeof init === 'function' ? (init as () => unknown)() : init;
    return [slots[index], (next: unknown) => (slots[index] = next)];
  },
  useEffect: (run: () => void | (() => void)) => void effects.push(run),
}));

const workSession = vi.fn<() => Promise<{ id: string; startedAt: string } | null>>();
let card: unknown = null;
vi.mock('../keep', () => ({
  keep: { subscribe: () => () => {}, version: () => 1, workSession: () => workSession(), workSessionCard: () => card },
}));

const { useWorkSession, TICK_MS } = await import('./useWorkSession');

// Named `read`, as useClockOn.test.ts does, so it is not a hook called outside a component.
const read = useWorkSession;

const NOW = new Date(2026, 11, 5, 14, 30);
const flush = async () => {
  for (let i = 0; i < 5; i++) await Promise.resolve();
};

/** One render: the hook's state in order, and its effects collected. */
function rendered() {
  at = 0;
  effects = [];
  return read();
}

/**
 * Renders, runs every effect of that render, and renders again so what they set is read; then runs the effects
 * the second render asks for, as React does when a value they depend on has changed.
 */
async function mount() {
  rendered();
  const first = effects.map((run) => run() ?? (() => {}));
  await flush();
  rendered();
  first.forEach((clean) => clean());
  const cleanups = effects.map((run) => run() ?? (() => {}));
  await flush();
  return { state: rendered(), cleanups };
}

beforeEach(() => {
  slots = [];
  card = null;
  workSession.mockReset();
  vi.useFakeTimers();
  vi.setSystemTime(NOW);
});

afterEach(() => {
  vi.useRealTimers();
});

describe('useWorkSession', () => {
  it('is not ready before the phone has been asked, and holds none', () => {
    workSession.mockReturnValue(new Promise(() => {}));

    expect(rendered()).toMatchObject({ ready: false, session: null, card: null });
  });

  it('holds the session the phone holds once it is asked, and none where it holds none', async () => {
    workSession.mockResolvedValue({ id: 'ws-1', startedAt: '2026-12-05T09:00:00.000Z' });
    const held = await mount();
    expect(held.state).toMatchObject({ ready: true, session: { id: 'ws-1' } });
    held.cleanups.forEach((clean) => clean());

    slots = [];
    workSession.mockResolvedValue(null);
    const none = await mount();
    expect(none.state).toMatchObject({ ready: true, session: null });
  });

  it('is ready with none where the phone cannot be read', async () => {
    workSession.mockRejectedValue(new Error('storage'));

    expect((await mount()).state).toMatchObject({ ready: true, session: null });
  });

  it('carries the card of the session that just ended', async () => {
    workSession.mockResolvedValue(null);
    card = { id: 'ws-1', startedAt: 'a', endedAt: 'b' };

    expect((await mount()).state.card).toEqual(card);
  });

  it('moves `now` each minute while a session runs, and stops when the screen goes', async () => {
    workSession.mockResolvedValue({ id: 'ws-1', startedAt: '2026-12-05T09:00:00.000Z' });
    const { state, cleanups } = await mount();
    const first = state.now.getTime();

    vi.advanceTimersByTime(TICK_MS);
    expect(rendered().now.getTime()).toBe(first + TICK_MS);
    vi.advanceTimersByTime(TICK_MS);
    expect(rendered().now.getTime()).toBe(first + 2 * TICK_MS);

    cleanups.forEach((clean) => clean());
    vi.advanceTimersByTime(5 * TICK_MS);
    expect(rendered().now.getTime()).toBe(first + 2 * TICK_MS);
    expect(vi.getTimerCount()).toBe(0);
  });

  it('keeps no timer while no session runs', async () => {
    workSession.mockResolvedValue(null);

    await mount();

    expect(vi.getTimerCount()).toBe(0);
  });
});
