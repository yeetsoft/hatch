import { afterEach, describe, expect, it, vi } from 'vitest';
import { VIEW_KEY, readView, writeView } from './reportView';

const store = (initial: Record<string, string> = {}) => {
  const kept = new Map(Object.entries(initial));
  return {
    kept,
    storage: { getItem: (key: string) => kept.get(key) ?? null, setItem: (key: string, value: string) => void kept.set(key, value) },
  };
};

afterEach(() => vi.unstubAllGlobals());

describe('the view of the report card', () => {
  it('is kept under a name of Peck’s own', () => {
    expect(VIEW_KEY).toBe('peck.report.view');
  });

  it('opens on the chart where nothing is kept', () => {
    vi.stubGlobal('localStorage', store().storage);
    expect(readView()).toBe('chart');
  });

  it('reads back what was written, for each view', () => {
    const { storage, kept } = store();
    vi.stubGlobal('localStorage', storage);
    writeView('table');
    expect(kept.get(VIEW_KEY)).toBe('table');
    expect(readView()).toBe('table');
    writeView('chart');
    expect(readView()).toBe('chart');
  });

  it('reads anything else as the chart', () => {
    vi.stubGlobal('localStorage', store({ [VIEW_KEY]: 'pie' }).storage);
    expect(readView()).toBe('chart');
  });

  it('reads as the chart, and writes nothing, where the store throws', () => {
    const broken = {
      getItem: () => {
        throw new Error('off');
      },
      setItem: () => {
        throw new Error('off');
      },
    };
    vi.stubGlobal('localStorage', broken);
    expect(readView()).toBe('chart');
    expect(() => writeView('table')).not.toThrow();
  });

  it('reads as the chart where there is no store', () => {
    vi.stubGlobal('localStorage', undefined);
    expect(readView()).toBe('chart');
  });
});
