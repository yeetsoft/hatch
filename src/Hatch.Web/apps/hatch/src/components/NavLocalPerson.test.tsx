import { describe, expect, it, vi } from 'vitest';
import { decideSignOut, signOutAndClear } from './NavLocalPerson';

describe('signOutAndClear', () => {
  it('signs out, then clears, in that order', async () => {
    const calls: string[] = [];

    await signOutAndClear({
      signOut: async () => void calls.push('signOut'),
      clear: async () => void calls.push('clear'),
    });

    expect(calls).toEqual(['signOut', 'clear']);
  });

  it('waits for the sign-out to finish before it clears', async () => {
    const calls: string[] = [];

    await signOutAndClear({
      signOut: async () => {
        await Promise.resolve();
        await Promise.resolve();
        calls.push('signOut');
      },
      clear: async () => void calls.push('clear'),
    });

    expect(calls).toEqual(['signOut', 'clear']);
  });

  it('still clears when the sign-out rejects, as an offline board does', async () => {
    const calls: string[] = [];

    await signOutAndClear({
      signOut: async () => {
        calls.push('signOut');
        throw new Error('offline');
      },
      clear: async () => void calls.push('clear'),
    });

    expect(calls).toEqual(['signOut', 'clear']);
  });

  it('resolves when the clear rejects, so the person still reaches sign-in', async () => {
    await expect(
      signOutAndClear({
        signOut: async () => undefined,
        clear: async () => {
          throw new Error('would not delete');
        },
      }),
    ).resolves.toBeUndefined();
  });
});

describe('decideSignOut', () => {
  it('leaves with no question when nothing is unsent', () => {
    const leave = vi.fn();
    const ask = vi.fn();

    decideSignOut({ countUnsent: 0, leave, ask });

    expect(leave).toHaveBeenCalledTimes(1);
    expect(ask).not.toHaveBeenCalled();
  });

  it('asks instead of leaving when a change is unsent', () => {
    const leave = vi.fn();
    const ask = vi.fn();

    decideSignOut({ countUnsent: 1, leave, ask });

    expect(ask).toHaveBeenCalledTimes(1);
    expect(ask).toHaveBeenCalledWith(1);
    expect(leave).not.toHaveBeenCalled();
  });
});
