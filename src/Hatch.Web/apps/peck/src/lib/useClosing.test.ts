import { describe, expect, it, vi } from 'vitest';
import type { ChangeInput } from '../keep';
import { makeInOrder } from './useClosing';

const open: ChangeInput = { kind: 'state', todo: 'A', state: 'open' };
const place: ChangeInput = { kind: 'place', todo: 'A', above: [], below: [] };

describe('makeInOrder', () => {
  it('makes the changes one after another, each only once the one before is kept', async () => {
    const log: string[] = [];
    const send = async (change: ChangeInput) => {
      log.push(`start ${change.kind}`);
      await Promise.resolve();
      log.push(`kept ${change.kind}`);
    };

    await makeInOrder(new Set(), 'A', [open, place], send);

    expect(log).toEqual(['start state', 'kept state', 'start place', 'kept place']);
  });

  it('holds the todo while it is being made, so a second tap meanwhile can see it is, and lets go after', async () => {
    const making = new Set<string>();
    let seen: boolean | undefined;
    const done = makeInOrder(making, 'A', [open], async () => {
      seen = making.has('A');
    });
    expect(making.has('A')).toBe(true);
    await done;

    expect(seen).toBe(true);
    expect(making.has('A')).toBe(false);
  });

  it('does not hold another todo', async () => {
    const making = new Set<string>();
    const pending = makeInOrder(making, 'A', [open], () => Promise.resolve());

    expect(making.has('B')).toBe(false);
    await pending;
  });

  it('runs what follows only after every change was kept', async () => {
    const then = vi.fn();

    await makeInOrder(new Set(), 'A', [open, place], () => Promise.resolve(), then);

    expect(then).toHaveBeenCalledTimes(1);
  });

  it('stops at a change the phone refuses, runs nothing after it, and still lets the todo go', async () => {
    const making = new Set<string>();
    const then = vi.fn();
    const send = vi.fn(async (change: ChangeInput) => {
      if (change.kind === 'state') throw new Error('refused');
    });

    await makeInOrder(making, 'A', [open, place], send, then);

    expect(send).toHaveBeenCalledTimes(1);
    expect(then).not.toHaveBeenCalled();
    expect(making.has('A')).toBe(false);
  });
});
