import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { SWALLOW_TAP_MS, swallowTap } from './swallowTap';

const click = () => new Event('click', { cancelable: true });

describe('swallowTap', () => {
  beforeEach(() => {
    vi.useFakeTimers();
  });
  afterEach(() => {
    vi.useRealTimers();
  });

  it('refuses a click that arrives after a lift ended, before anything else on the target sees it', () => {
    const target = new EventTarget();
    const seen = vi.fn();
    swallowTap(target);
    target.addEventListener('click', seen);

    const event = click();
    target.dispatchEvent(event);

    expect(event.defaultPrevented).toBe(true);
    expect(seen).not.toHaveBeenCalled();
  });

  it('lets a click through once the window has passed', () => {
    const target = new EventTarget();
    const seen = vi.fn();
    target.addEventListener('click', seen);
    swallowTap(target);

    vi.advanceTimersByTime(SWALLOW_TAP_MS + 1);
    const event = click();
    target.dispatchEvent(event);

    expect(event.defaultPrevented).toBe(false);
    expect(seen).toHaveBeenCalledTimes(1);
  });

  it('starts the window over when asked again inside it, with one listener on the target', () => {
    const target = new EventTarget();
    const seen = vi.fn();
    swallowTap(target);
    // Added after the first ask, as a row's own listener is: below the window in the tree, and run after it.
    target.addEventListener('click', seen);
    vi.advanceTimersByTime(SWALLOW_TAP_MS - 50);
    swallowTap(target);
    vi.advanceTimersByTime(SWALLOW_TAP_MS - 50);

    target.dispatchEvent(click());
    expect(seen).not.toHaveBeenCalled();

    vi.advanceTimersByTime(100);
    target.dispatchEvent(click());
    expect(seen).toHaveBeenCalledTimes(1);
  });

  it('ends early when told to', () => {
    const target = new EventTarget();
    const seen = vi.fn();
    target.addEventListener('click', seen);
    swallowTap(target)();

    target.dispatchEvent(click());
    expect(seen).toHaveBeenCalledTimes(1);
  });
});
