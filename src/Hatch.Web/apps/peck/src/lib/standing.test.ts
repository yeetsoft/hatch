import { IDBFactory } from 'fake-indexeddb';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import type { Aside, QueuedChange } from '../keep/changes';
import { createKeep } from '../keep/keep';
import type { SendState } from '../keep/send';
import { createHatch, fakeSession } from '../keep/testKit';
import type { Failure } from '../keep/types';
import { createStanding, type Standing, type StandingKeep } from './standing';

const idle: SendState = { state: 'idle', waitingAtStart: 0, gone: 0, todos: {}, filed: [] };

/** A keep whose answers a test sets, and which a test tells when something moved. */
function aKeep() {
  const held = {
    changes: [] as QueuedChange[],
    aside: [] as Aside[],
    send: idle,
    failure: null as Failure | null,
    storageFails: false,
    signedOut: false,
    stranger: false,
  };
  const listeners = new Set<() => void>();
  const keep: StandingKeep = {
    readChanges: async () => {
      if (held.storageFails) throw new Error('storage');
      return held.changes;
    },
    readAside: async () => held.aside,
    sendState: () => held.send,
    status: () => ({ lastTried: null, failure: held.failure }),
    signedOut: () => held.signedOut,
    stranger: () => held.stranger,
    subscribe(listener) {
      listeners.add(listener);
      return () => void listeners.delete(listener);
    },
  };
  return { held, keep, listeners, notify: () => [...listeners].forEach((listener) => listener()) };
}

function aPage(onLine = true) {
  const events = new EventTarget();
  const counts = { added: 0, removed: 0 };
  const page = {
    navigator: { onLine },
    addEventListener: (type: string, listener: () => void) => {
      counts.added++;
      events.addEventListener(type, listener);
    },
    removeEventListener: (type: string, listener: () => void) => {
      counts.removed++;
      events.removeEventListener(type, listener);
    },
  };
  return { page, counts, go: (type: 'online' | 'offline') => events.dispatchEvent(new Event(type)) };
}

const timers = {
  setTimeout: (run: () => void, ms: number) => globalThis.setTimeout(run, ms),
  clearTimeout: (handle: unknown) => globalThis.clearTimeout(handle as number),
  now: () => Date.now(),
};

const aside = (id: string, seq: number): Aside => ({
  id,
  seq,
  change: { seq, id, madeAt: 0, list: 'AAA', kind: 'comment', todo: 'AAA-1', body: 'x' },
  why: { kind: 'refused', reason: 'no' },
  at: 0,
});

const change = (seq: number): QueuedChange => ({ seq, id: `id-${seq}`, madeAt: 0, list: 'AAA', kind: 'comment', todo: 'AAA-1', body: 'x' });

function setup(options: { onLine?: boolean } = {}) {
  const world = aKeep();
  const page = aPage(options.onLine);
  const standing = createStanding({ keep: world.keep, page: page.page, timers });
  const heard = vi.fn();
  const stop = standing.subscribe(heard);
  /** Lets every read settle, and moves the clock by `ms`. */
  const flush = (ms = 0) => vi.advanceTimersByTimeAsync(ms);
  /** Tells the store something moved, then lets it read. */
  const moved = async (ms = 0) => {
    world.notify();
    await flush(ms);
  };
  return { ...world, standing, page, heard, stop, flush, moved };
}

beforeEach(() => {
  vi.useFakeTimers();
});

afterEach(() => {
  vi.useRealTimers();
});

describe('the standing', () => {
  it('has nothing to say until it has read, and when nothing is wrong', async () => {
    const { standing, flush } = setup();
    expect(standing.get()).toEqual({ kind: 'clear' });

    await flush();

    expect(standing.get()).toEqual({ kind: 'clear' });
  });

  it('says no signal, with what is saved, when the browser says it is offline', async () => {
    const { standing, held, moved } = setup({ onLine: false });
    held.changes = [change(1), change(2)];

    await moved();

    expect(standing.get()).toEqual({ kind: 'no-signal', saved: 2 });
  });

  it('says no signal when the last look failed with no signal', async () => {
    const { standing, held, moved } = setup();
    held.failure = 'no-signal';

    await moved();

    expect(standing.get()).toEqual({ kind: 'no-signal', saved: 0 });
  });

  it.each<Failure>(['signed-out', 'hatch-failing', 'storage'])('shows nothing of %s: another screen owns it', async (failure) => {
    const { standing, held, moved } = setup();
    held.failure = failure;

    await moved();

    expect(standing.get()).toEqual({ kind: 'clear' });
  });

  describe('signed out', () => {
    it('says so, with how many wait, once Hatch has refused and signal is there', async () => {
      const { standing, held, moved } = setup();
      held.changes = [change(1), change(2), change(3)];
      held.signedOut = true;

      await moved();

      expect(standing.get()).toEqual({ kind: 'signed-out', waiting: 3 });
    });

    it('says so with a count of none where nothing waits', async () => {
      const { standing, held, moved } = setup();
      held.signedOut = true;

      await moved();

      expect(standing.get()).toEqual({ kind: 'signed-out', waiting: 0 });
    });

    it('gives way to no signal: with no signal, no signal shows', async () => {
      const { standing, held, moved } = setup({ onLine: false });
      held.changes = [change(1)];
      held.signedOut = true;

      await moved();

      expect(standing.get()).toEqual({ kind: 'no-signal', saved: 1 });
    });

    it('gives way to no signal when the last look failed with none', async () => {
      const { standing, held, moved } = setup();
      held.failure = 'no-signal';
      held.signedOut = true;

      await moved();

      expect(standing.get()).toMatchObject({ kind: 'no-signal' });
    });

    it('comes before sending and before needs you', async () => {
      const { standing, held, moved } = setup();
      held.changes = [change(1)];
      held.aside = [aside('a', 1)];
      held.send = { ...idle, state: 'sending', waitingAtStart: 1 };
      held.signedOut = true;

      await moved(1000);

      expect(standing.get()).toEqual({ kind: 'signed-out', waiting: 1 });
    });

    it('is nothing again once Hatch names somebody', async () => {
      const { standing, held, moved } = setup();
      held.signedOut = true;
      await moved();

      held.signedOut = false;
      await moved();

      expect(standing.get()).toEqual({ kind: 'clear' });
    });

    it('is nothing for a phone that holds another person’s lists, whatever else is true', async () => {
      const { standing, held, moved } = setup({ onLine: false });
      held.changes = [change(1)];
      held.aside = [aside('a', 1)];
      held.signedOut = true;
      held.stranger = true;

      await moved();

      expect(standing.get()).toEqual({ kind: 'clear' });
    });
  });

  it('says no signal when the sender is waiting to retry', async () => {
    const { standing, held, moved } = setup();
    held.changes = [change(1)];
    held.send = { ...idle, state: 'waiting', waitingAtStart: 1 };

    await moved();

    expect(standing.get()).toEqual({ kind: 'no-signal', saved: 1 });
  });

  it('shows nothing, not the old failure, while the sender is out and a second has not passed', async () => {
    const { standing, held, moved } = setup();
    held.failure = 'no-signal';
    held.send = { ...idle, state: 'sending', waitingAtStart: 3, gone: 1 };

    await moved(500);

    expect(standing.get()).toEqual({ kind: 'clear' });
  });

  it('says sending only after the sender has been out for a second', async () => {
    const { standing, held, moved, flush } = setup();
    held.send = { ...idle, state: 'sending', waitingAtStart: 6, gone: 2 };

    await moved(999);
    expect(standing.get()).toEqual({ kind: 'clear' });

    await flush(1);
    expect(standing.get()).toEqual({ kind: 'sending', sent: 2, of: 6 });
  });

  it('keeps up with how many are sent while it shows', async () => {
    const { standing, held, moved } = setup();
    held.send = { ...idle, state: 'sending', waitingAtStart: 6, gone: 2 };
    await moved(1000);

    held.send = { ...held.send, gone: 4 };
    await moved();

    expect(standing.get()).toEqual({ kind: 'sending', sent: 4, of: 6 });
  });

  it('starts the second again after a break', async () => {
    const { standing, held, moved, flush } = setup();
    held.send = { ...idle, state: 'sending', waitingAtStart: 6 };
    await moved(600);

    held.send = { ...held.send, state: 'idle' };
    await moved();
    held.send = { ...held.send, state: 'sending' };
    await moved(999);
    expect(standing.get()).toEqual({ kind: 'clear' });

    await flush(1);
    expect(standing.get()).toMatchObject({ kind: 'sending' });
  });

  it('does not call a run that finds nothing sending, however long it takes', async () => {
    const { standing, held, moved } = setup();
    held.send = { ...idle, state: 'sending', waitingAtStart: 0 };

    await moved(5000);

    expect(standing.get()).toEqual({ kind: 'clear' });
  });

  it('stops saying sending when the run ends', async () => {
    const { standing, held, moved } = setup();
    held.send = { ...idle, state: 'sending', waitingAtStart: 6, gone: 3 };
    await moved(1000);

    held.send = { ...held.send, state: 'idle', gone: 6 };
    await moved();

    expect(standing.get()).toEqual({ kind: 'clear' });
  });
});

describe('what needs the person', () => {
  it('says how many need them, with nothing sent where this window sent none', async () => {
    const { standing, held, moved } = setup();
    held.aside = [aside('a', 1), aside('b', 2), aside('c', 3)];

    await moved();

    expect(standing.get()).toEqual({ kind: 'needs-you', aside: 3, sent: 0, of: 0 });
  });

  it('says how many were sent of how many waited, once a run has settled', async () => {
    const { standing, held, moved } = setup();
    held.send = { ...idle, state: 'idle', waitingAtStart: 6, gone: 5 };
    held.aside = [aside('a', 1)];

    await moved();

    expect(standing.get()).toEqual({ kind: 'needs-you', aside: 1, sent: 5, of: 6 });
  });

  it('remembers that run when quiet runs, which start each minute, zero the sender', async () => {
    const { standing, held, moved } = setup();
    held.send = { ...idle, waitingAtStart: 6, gone: 5 };
    held.aside = [aside('a', 1)];
    await moved();

    held.send = { ...idle, state: 'sending' };
    await moved();
    held.send = idle;
    await moved();

    expect(standing.get()).toEqual({ kind: 'needs-you', aside: 1, sent: 5, of: 6 });
  });

  it('forgets that run once nothing needs the person', async () => {
    const { standing, held, moved } = setup();
    held.send = { ...idle, waitingAtStart: 6, gone: 5 };
    held.aside = [aside('a', 1)];
    await moved();
    held.send = idle;
    held.aside = [];
    await moved();
    expect(standing.get()).toEqual({ kind: 'clear' });

    held.aside = [aside('b', 2)];
    await moved();

    expect(standing.get()).toEqual({ kind: 'needs-you', aside: 1, sent: 0, of: 0 });
  });
});

describe('the order', () => {
  it('puts no signal over sending', async () => {
    const { standing, held, moved } = setup({ onLine: false });
    held.send = { ...idle, state: 'sending', waitingAtStart: 6, gone: 2 };
    held.aside = [aside('a', 1)];

    await moved(2000);

    expect(standing.get()).toEqual({ kind: 'no-signal', saved: 0 });
  });

  it('puts sending over needs you', async () => {
    const { standing, held, moved } = setup();
    held.send = { ...idle, state: 'sending', waitingAtStart: 6, gone: 2 };
    held.aside = [aside('a', 1)];

    await moved(1000);

    expect(standing.get()).toEqual({ kind: 'sending', sent: 2, of: 6 });
  });

  it('puts needs you over nothing, and no signal returns when the page goes offline and back', async () => {
    const { standing, held, page, flush, moved } = setup();
    held.aside = [aside('a', 1)];
    await moved();
    expect(standing.get()).toMatchObject({ kind: 'needs-you' });

    page.page.navigator.onLine = false;
    page.go('offline');
    await flush();
    expect(standing.get()).toMatchObject({ kind: 'no-signal' });

    page.page.navigator.onLine = true;
    page.go('online');
    await flush();
    expect(standing.get()).toMatchObject({ kind: 'needs-you' });
  });
});

describe('the store', () => {
  it('tells a subscriber only when the value changed', async () => {
    const { held, heard, moved } = setup();
    held.aside = [aside('a', 1)];
    await moved();
    expect(heard).toHaveBeenCalledTimes(1);
    const before = heard.mock.calls.length;

    await moved();
    await moved();

    expect(heard).toHaveBeenCalledTimes(before);
  });

  it('keeps the same value object while nothing changed', async () => {
    const { standing, held, moved } = setup();
    held.aside = [aside('a', 1)];
    await moved();
    const first = standing.get();

    await moved();

    expect(standing.get()).toBe(first);
  });

  it('answers with the latest read when an older one comes back late', async () => {
    const world = aKeep();
    const slow: ((changes: QueuedChange[]) => void)[] = [];
    let reads = 0;
    world.keep.readChanges = () => {
      reads++;
      return new Promise((resolve) => slow.push(resolve));
    };
    const standing = createStanding({ keep: world.keep, page: aPage(false).page, timers });
    standing.subscribe(() => {});
    await vi.advanceTimersByTimeAsync(0);
    world.notify();
    await vi.advanceTimersByTimeAsync(0);
    expect(reads).toBe(2);

    slow[1]([change(1)]);
    await vi.advanceTimersByTimeAsync(0);
    slow[0]([change(1), change(2), change(3)]);
    await vi.advanceTimersByTimeAsync(0);

    expect(standing.get()).toEqual({ kind: 'no-signal', saved: 1 });
  });

  it('shows nothing where the phone cannot read its own storage', async () => {
    const { standing, held, moved } = setup({ onLine: false });
    held.storageFails = true;

    await moved();

    expect(standing.get()).toEqual({ kind: 'clear' });
  });

  it('listens from the first subscriber to the last, so a double mount is safe', async () => {
    const { standing, listeners, page, stop, flush } = setup();
    await flush();
    expect(listeners.size).toBe(1);
    const listening = page.counts.added;

    const second = standing.subscribe(() => {});
    expect(listeners.size).toBe(1);
    expect(page.counts.added).toBe(listening);

    second();
    expect(listeners.size).toBe(1);

    stop();
    expect(listeners.size).toBe(0);
    expect(page.counts.removed).toBe(listening);

    standing.subscribe(() => {});
    expect(listeners.size).toBe(1);
  });

  it('stops its one-second timer with the last subscriber', async () => {
    const { held, stop, moved } = setup();
    held.send = { ...idle, state: 'sending', waitingAtStart: 6 };
    await moved(100);
    expect(vi.getTimerCount()).toBe(1);

    stop();

    expect(vi.getTimerCount()).toBe(0);
  });
});

describe('with a real keep', () => {
  beforeEach(() => {
    vi.useRealTimers();
  });

  function aRealKeep(newId?: () => string) {
    const hatch = createHatch();
    const keep = createKeep({
      fetch: hatch.fetch,
      indexedDB: new IDBFactory(),
      session: fakeSession(),
      now: () => new Date(Date.UTC(2026, 11, 5, 9, 14)),
      newId,
      // A wait that never ends: the sender stays waiting to retry.
      wait: () => new Promise<void>(() => {}),
    });
    const standing = createStanding({ keep, page: aPage().page, timers });
    return { hatch, keep, standing };
  }

  const until = (standing: { get(): Standing }, expected: Partial<Standing>) => vi.waitFor(() => expect(standing.get()).toMatchObject(expected));

  it('says no signal, with what is saved, while the sender waits to retry', async () => {
    const { hatch, keep, standing } = aRealKeep();
    hatch.hold('AAA', 'a1', ['One']);
    await keep.refresh();
    standing.subscribe(() => {});
    hatch.state.broken.set('/api/todos/changes', () => {
      throw new TypeError('Failed to fetch');
    });

    await keep.change({ kind: 'comment', todo: 'AAA-1', body: 'one' });

    await until(standing, { kind: 'no-signal', saved: 1 });
  });

  it('says no signal after a look that found none', async () => {
    const { hatch, keep, standing } = aRealKeep();
    standing.subscribe(() => {});
    hatch.state.broken.set('/api/lists', () => {
      throw new TypeError('Failed to fetch');
    });

    await keep.refresh();

    await until(standing, { kind: 'no-signal', saved: 0 });
  });

  it('says what was sent and what needs the person when a run settles with one refused', async () => {
    const { hatch, keep, standing } = aRealKeep(() => '00000000-0000-4000-8000-000000000001');
    hatch.hold('AAA', 'a1', ['One']);
    await keep.refresh();
    hatch.changes.answer('00000000-0000-4000-8000-000000000001', { outcome: 'refused', reason: 'Not yours' });
    standing.subscribe(() => {});

    await keep.change({ kind: 'comment', todo: 'AAA-1', body: 'one' });

    await until(standing, { kind: 'needs-you', aside: 1, sent: 1, of: 1 });
  });
});
