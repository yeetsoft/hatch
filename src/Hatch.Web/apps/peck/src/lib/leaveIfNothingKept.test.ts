import { describe, expect, it, vi } from 'vitest';
import { leaveIfNothingKept } from './leaveIfNothingKept';

describe('leaveIfNothingKept', () => {
  it('goes to sign in where Hatch refused and the phone holds no copy', async () => {
    const leave = vi.fn();

    expect(await leaveIfNothingKept({ kind: 'refused' }, async () => [], leave)).toEqual({ kind: 'loading' });

    expect(leave).toHaveBeenCalledOnce();
  });

  it('counts a copy that cannot be read as none', async () => {
    const leave = vi.fn();

    await leaveIfNothingKept({ kind: 'refused' }, () => Promise.reject(new Error('storage')), leave);

    expect(leave).toHaveBeenCalledOnce();
  });

  it('stays where Hatch refused and the phone holds a copy', async () => {
    const leave = vi.fn();

    expect(await leaveIfNothingKept({ kind: 'refused' }, async () => [{ key: 'AAA' }], leave)).toEqual({ kind: 'refused' });

    expect(leave).not.toHaveBeenCalled();
  });

  it.each([{ kind: 'named', name: 'Mary' }, { kind: 'signed-out' }, { kind: 'error' }, { kind: 'loading' }] as const)(
    'passes %j through and does not look',
    async (answer) => {
      const copy = vi.fn(async () => []);
      const leave = vi.fn();

      expect(await leaveIfNothingKept(answer, copy, leave)).toEqual(answer);

      expect(copy).not.toHaveBeenCalled();
      expect(leave).not.toHaveBeenCalled();
    },
  );
});
