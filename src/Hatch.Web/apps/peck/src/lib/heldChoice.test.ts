import { describe, expect, it, vi } from 'vitest';
import type { ChangeInput } from '../keep';
import { clearHeld, replayHeld, stashHeld } from './heldChoice';

const fakeStore = () => {
  const rows = new Map<string, string>();
  return {
    rows,
    getItem: (key: string) => rows.get(key) ?? null,
    setItem: (key: string, value: string) => void rows.set(key, value),
    removeItem: (key: string) => void rows.delete(key),
  };
};

const place = { kind: 'state', todo: 'PECK-1', state: 'dropped' } as unknown as ChangeInput;
const second = { kind: 'state', todo: 'PECK-2', state: 'dropped' } as unknown as ChangeInput;

describe('a held Sort choice', () => {
  it('is sent in order by the next start, and only once', async () => {
    const store = fakeStore();
    stashHeld(store, [place, second]);
    const send = vi.fn().mockResolvedValue(undefined);

    await replayHeld(store, send);
    await replayHeld(store, send);

    expect(send.mock.calls.map(([change]) => change)).toEqual([place, second]);
    expect(store.rows.size).toBe(0);
  });

  it('is not sent once it is taken out, as when it was sent or taken back', async () => {
    const store = fakeStore();
    stashHeld(store, [place]);
    clearHeld(store);
    const send = vi.fn();

    await replayHeld(store, send);

    expect(send).not.toHaveBeenCalled();
  });

  it('keeps only the latest choice', async () => {
    const store = fakeStore();
    stashHeld(store, [place]);
    stashHeld(store, [second]);
    const send = vi.fn().mockResolvedValue(undefined);

    await replayHeld(store, send);

    expect(send.mock.calls.map(([change]) => change)).toEqual([second]);
  });

  it('is let go when the phone refuses it, and never stops a start', async () => {
    const store = fakeStore();
    stashHeld(store, [place, second]);
    const send = vi.fn().mockRejectedValue(new Error('refused'));

    await expect(replayHeld(store, send)).resolves.toBeUndefined();

    expect(store.rows.size).toBe(0);
  });

  it('survives garbage and a browser with no store', async () => {
    const store = fakeStore();
    store.setItem('peck.sort.held', '{not json');
    const send = vi.fn();

    await replayHeld(store, send);
    await replayHeld(null, send);
    stashHeld(null, [place]);
    clearHeld(null);

    expect(send).not.toHaveBeenCalled();
  });
});
