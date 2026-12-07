import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { createPickTimer, type Decision } from './pickTimer';

const timers = {
  setTimeout: (run: () => void, ms: number) => globalThis.setTimeout(run, ms),
  clearTimeout: (handle: unknown) => globalThis.clearTimeout(handle as number),
};

const mine: Decision = { asideId: 'row-1', field: 'title', keep: 'mine' };
const theirs: Decision = { asideId: 'row-2', field: 'dueAt', keep: 'theirs' };

beforeEach(() => void vi.useFakeTimers());
afterEach(() => void vi.useRealTimers());

describe('the five seconds to undo', () => {
  it('holds a choice, and commits it once five seconds have gone, not before', () => {
    const commit = vi.fn();
    const timer = createPickTimer({ commit, timers });

    timer.decide(mine);
    expect(timer.current()).toBe(mine);

    vi.advanceTimersByTime(4999);
    expect(commit).not.toHaveBeenCalled();
    expect(timer.current()).toBe(mine);

    vi.advanceTimersByTime(1);
    expect(commit).toHaveBeenCalledExactlyOnceWith(mine);
    expect(timer.current()).toBeNull();
  });

  it('cancel lets it go uncommitted', () => {
    const commit = vi.fn();
    const timer = createPickTimer({ commit, timers });

    timer.decide(mine);
    timer.cancel();
    vi.advanceTimersByTime(10_000);

    expect(commit).not.toHaveBeenCalled();
    expect(timer.current()).toBeNull();
  });

  it('a second decision lets the first go uncommitted, and times its own five seconds', () => {
    const commit = vi.fn();
    const timer = createPickTimer({ commit, timers });

    timer.decide(mine);
    vi.advanceTimersByTime(3000);
    timer.decide(theirs);
    vi.advanceTimersByTime(4999);
    expect(commit).not.toHaveBeenCalled();

    vi.advanceTimersByTime(1);
    expect(commit).toHaveBeenCalledExactlyOnceWith(theirs);
  });

  it('tells listeners when a choice is held, taken back and committed, and not once they stop listening', () => {
    const timer = createPickTimer({ commit: () => {}, timers });
    const heard = vi.fn();
    const stop = timer.subscribe(heard);

    timer.decide(mine);
    expect(heard).toHaveBeenCalledTimes(1);
    timer.cancel();
    expect(heard).toHaveBeenCalledTimes(2);
    timer.cancel();
    expect(heard).toHaveBeenCalledTimes(2);

    timer.decide(mine);
    vi.advanceTimersByTime(5000);
    expect(heard).toHaveBeenCalledTimes(4);

    stop();
    timer.decide(mine);
    expect(heard).toHaveBeenCalledTimes(4);
  });

  it('takes the time it is given', () => {
    const commit = vi.fn();
    const timer = createPickTimer({ commit, timers, ms: 100 });

    timer.decide(mine);
    vi.advanceTimersByTime(100);

    expect(commit).toHaveBeenCalledOnce();
  });
});
