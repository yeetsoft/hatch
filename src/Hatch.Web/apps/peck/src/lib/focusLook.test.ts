import { afterEach, describe, expect, it, vi } from 'vitest';
import { LOOKS, LOOK_KEY, readLook, writeLook } from './focusLook';

const store = (initial: Record<string, string> = {}) => {
  const kept = new Map(Object.entries(initial));
  return {
    kept,
    storage: {
      getItem: (key: string) => kept.get(key) ?? null,
      setItem: (key: string, value: string) => void kept.set(key, value),
    },
  };
};

afterEach(() => vi.unstubAllGlobals());

describe('the look of Focus', () => {
  it('is kept under a name of Peck’s own, and offers night, day and orange in that order', () => {
    expect(LOOK_KEY).toBe('peck.focus.look');
    expect(LOOKS).toEqual(['night', 'day', 'orange']);
  });

  it('starts as night where nothing is kept', () => {
    vi.stubGlobal('localStorage', store().storage);
    expect(readLook()).toBe('night');
  });

  it('reads back what was written, for each look', () => {
    const { storage, kept } = store();
    vi.stubGlobal('localStorage', storage);
    for (const look of LOOKS) {
      writeLook(look);
      expect(kept.get(LOOK_KEY)).toBe(look);
      expect(readLook()).toBe(look);
    }
  });

  it('reads anything else as night', () => {
    for (const junk of ['', 'Orange', 'dark', 'auto', '{"look":"day"}']) {
      vi.stubGlobal('localStorage', store({ [LOOK_KEY]: junk }).storage);
      expect(readLook()).toBe('night');
    }
  });

  it('reads as night, silently, where the store throws', () => {
    vi.stubGlobal('localStorage', {
      getItem: () => {
        throw new Error('storage is off');
      },
    });
    expect(readLook()).toBe('night');
  });

  it('reads as night where there is no store at all', () => {
    vi.stubGlobal('localStorage', undefined);
    expect(readLook()).toBe('night');
  });

  it('writes silently where the store throws', () => {
    vi.stubGlobal('localStorage', {
      setItem: () => {
        throw new Error('storage is full');
      },
    });
    expect(() => writeLook('orange')).not.toThrow();
  });
});
