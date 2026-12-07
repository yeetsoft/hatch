import { afterEach, describe, expect, it, vi } from 'vitest';
import { hoursKey, readHours, writeHours } from './hoursChoice';

function store() {
  const held = new Map<string, string>();
  return {
    held,
    getItem: (key: string) => held.get(key) ?? null,
    setItem: (key: string, value: string) => void held.set(key, value),
    removeItem: (key: string) => void held.delete(key),
  };
}

afterEach(() => vi.unstubAllGlobals());

describe('whether the client’s version includes the hours', () => {
  it('is off where nothing was kept', () => {
    vi.stubGlobal('localStorage', store());
    expect(readHours('FERN')).toBe(false);
  });

  it('is kept for each list apart, and read back', () => {
    vi.stubGlobal('localStorage', store());

    writeHours('FERN', true);

    expect(hoursKey('FERN')).toBe('peck.report.hours.FERN');
    expect(readHours('FERN')).toBe(true);
    expect(readHours('OAK')).toBe(false);
  });

  it('is off again once it is unticked', () => {
    vi.stubGlobal('localStorage', store());
    writeHours('FERN', true);
    writeHours('FERN', false);
    expect(readHours('FERN')).toBe(false);
  });

  it('reads as off from anything but the tick, and from a store that throws', () => {
    const local = store();
    local.held.set(hoursKey('FERN'), 'maybe');
    vi.stubGlobal('localStorage', local);
    expect(readHours('FERN')).toBe(false);

    const refuse = () => {
      throw new Error('no');
    };
    vi.stubGlobal('localStorage', { getItem: refuse, setItem: refuse, removeItem: refuse });
    expect(readHours('FERN')).toBe(false);
    expect(() => writeHours('FERN', true)).not.toThrow();
  });
});
