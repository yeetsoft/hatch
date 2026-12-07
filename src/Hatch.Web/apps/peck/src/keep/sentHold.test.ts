import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { createSentHold, type SentInput } from './sentHold';

const timers = {
  setTimeout: (run: () => void, ms: number) => globalThis.setTimeout(run, ms),
  clearTimeout: (handle: unknown) => globalThis.clearTimeout(handle as number),
};

const first: SentInput = { kind: 'sent', todo: 'AAA-1', comment: 4 };
const second: SentInput = { kind: 'sent', todo: 'AAA-2', comment: 9 };

/** A commit that is over only when the test says so. */
function slowCommit() {
  const finish: (() => void)[] = [];
  const commit = vi.fn(() => new Promise<void>((resolve) => void finish.push(resolve)));
  return { commit, finishNext: () => finish.shift()?.() };
}

beforeEach(() => void vi.useFakeTimers());
afterEach(() => void vi.useRealTimers());

describe('the five seconds to undo saying a draft was sent', () => {
  it('holds it at once, and commits it once five seconds have gone, not before', async () => {
    const commit = vi.fn(async () => undefined);
    const hold = createSentHold({ commit, timers });

    await hold.hold(first);
    expect(hold.current()).toBe(first);

    await vi.advanceTimersByTimeAsync(4999);
    expect(commit).not.toHaveBeenCalled();
    expect(hold.current()).toBe(first);

    await vi.advanceTimersByTimeAsync(1);
    expect(commit).toHaveBeenCalledExactlyOnceWith(first);
    expect(hold.current()).toBeNull();
  });

  it('keeps showing it while its commit runs, and lets it go once that has settled', async () => {
    const { commit, finishNext } = slowCommit();
    const hold = createSentHold({ commit, timers });
    await hold.hold(first);

    await vi.advanceTimersByTimeAsync(5000);
    expect(commit).toHaveBeenCalledTimes(1);
    expect(hold.current()).toBe(first);

    finishNext();
    await vi.advanceTimersByTimeAsync(0);
    expect(hold.current()).toBeNull();
  });

  it('is the same object from one look to the next, until it changes', async () => {
    const hold = createSentHold({ commit: async () => undefined, timers });
    await hold.hold(first);

    expect(hold.current()).toBe(hold.current());
  });
});

describe('Undo', () => {
  it('drops a mark inside its five seconds and sends nothing', async () => {
    const commit = vi.fn(async () => undefined);
    const hold = createSentHold({ commit, timers });
    await hold.hold(first);

    expect(hold.undo()).toBe(true);
    expect(hold.current()).toBeNull();

    await vi.advanceTimersByTimeAsync(10_000);
    expect(commit).not.toHaveBeenCalled();
  });

  it('does nothing, and says so, with nothing held', () => {
    const hold = createSentHold({ commit: async () => undefined, timers });

    expect(hold.undo()).toBe(false);
  });

  it('does nothing once the commit has started, and the mark is still sent', async () => {
    const { commit, finishNext } = slowCommit();
    const hold = createSentHold({ commit, timers });
    await hold.hold(first);
    await vi.advanceTimersByTimeAsync(5000);

    expect(hold.undo()).toBe(false);
    expect(hold.current()).toBe(first);

    finishNext();
    await vi.advanceTimersByTimeAsync(0);
    expect(commit).toHaveBeenCalledTimes(1);
  });
});

describe('a second mark', () => {
  it('commits the first at once, and no look lacks either', async () => {
    const { commit, finishNext } = slowCommit();
    const hold = createSentHold({ commit, timers });
    const seen: (SentInput | null)[] = [];
    hold.subscribe(() => seen.push(hold.current()));
    await hold.hold(first);

    const queued = hold.hold(second);
    await vi.advanceTimersByTimeAsync(0);
    // The first is on its way, still shown; the second waits its turn.
    expect(commit).toHaveBeenCalledExactlyOnceWith(first);
    expect(hold.current()).toBe(first);

    finishNext();
    await queued;
    expect(hold.current()).toBe(second);
    expect(seen).not.toContain(null);

    await vi.advanceTimersByTimeAsync(5000);
    expect(commit).toHaveBeenLastCalledWith(second);
  });
});

describe('flush', () => {
  it('commits what is held now, and answers once it has settled', async () => {
    const commit = vi.fn(async () => undefined);
    const hold = createSentHold({ commit, timers });
    await hold.hold(first);

    await hold.flush();

    expect(commit).toHaveBeenCalledExactlyOnceWith(first);
    expect(hold.current()).toBeNull();

    // And the timer it started is no longer wanted.
    await vi.advanceTimersByTimeAsync(10_000);
    expect(commit).toHaveBeenCalledTimes(1);
  });

  it('does nothing with nothing held', async () => {
    const commit = vi.fn(async () => undefined);
    const hold = createSentHold({ commit, timers });

    await hold.flush();

    expect(commit).not.toHaveBeenCalled();
  });

  it('joins a commit already running rather than sending twice', async () => {
    const { commit, finishNext } = slowCommit();
    const hold = createSentHold({ commit, timers });
    await hold.hold(first);
    await vi.advanceTimersByTimeAsync(5000);

    let joined = false;
    void hold.flush().then(() => (joined = true));
    await vi.advanceTimersByTimeAsync(0);
    expect(joined).toBe(false);

    finishNext();
    await vi.advanceTimersByTimeAsync(0);
    expect(joined).toBe(true);
    expect(commit).toHaveBeenCalledTimes(1);
  });
});

describe('a commit that throws', () => {
  it('lets the mark go, and is not thrown on', async () => {
    const commit = vi.fn(async () => {
      throw new Error('storage is full');
    });
    const hold = createSentHold({ commit, timers });
    await hold.hold(first);

    await expect(hold.flush()).resolves.toBeUndefined();

    expect(hold.current()).toBeNull();
    // The next one can be held.
    await hold.hold(second);
    expect(hold.current()).toBe(second);
  });

  it('lets it go when it throws at once, before it returns a promise', async () => {
    const hold = createSentHold({
      commit: () => {
        throw new Error('no');
      },
      timers,
    });
    await hold.hold(first);

    await hold.flush();

    expect(hold.current()).toBeNull();
  });
});

describe('telling a screen', () => {
  it('speaks when a mark is held, undone and committed', async () => {
    const hold = createSentHold({ commit: async () => undefined, timers });
    const heard = vi.fn();
    const stop = hold.subscribe(heard);

    await hold.hold(first);
    expect(heard).toHaveBeenCalledTimes(1);

    hold.undo();
    expect(heard).toHaveBeenCalledTimes(2);

    await hold.hold(first);
    await hold.flush();
    expect(heard).toHaveBeenCalledTimes(4);

    stop();
    await hold.hold(second);
    expect(heard).toHaveBeenCalledTimes(4);
  });
});
