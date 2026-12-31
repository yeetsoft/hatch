import { afterEach, describe, expect, it, vi } from 'vitest';
import { TYPES, choiceKey, readChoice, writeChoice } from './hatchItChoice';

/** A store of strings, the way `localStorage` keeps them. */
function store(start: Record<string, string> = {}) {
  const held = new Map(Object.entries(start));
  return {
    held,
    getItem: (key: string) => held.get(key) ?? null,
    setItem: (key: string, value: string) => void held.set(key, value),
  };
}

const offered = ['HA', 'AER'];

afterEach(() => vi.unstubAllGlobals());

describe('the project and type last used for a list', () => {
  it('is none chosen and work, where nothing was kept', () => {
    vi.stubGlobal('localStorage', store());

    expect(readChoice('FERN', offered)).toEqual({ project: null, type: 'work' });
  });

  it('offers the types the board does, work first', () => {
    expect(TYPES).toEqual(['work', 'epic', 'story', 'task', 'bug']);
  });

  it('is kept under peck.hatchit and the list key, and read back', () => {
    const local = store();
    vi.stubGlobal('localStorage', local);

    writeChoice('FERN', 'AER', 'task');

    expect(choiceKey('FERN')).toBe('peck.hatchit.FERN');
    expect(local.held.has('peck.hatchit.FERN')).toBe(true);
    expect(readChoice('FERN', offered)).toEqual({ project: 'AER', type: 'task' });
  });

  it('is kept for each list apart', () => {
    vi.stubGlobal('localStorage', store());

    writeChoice('FERN', 'AER', 'task');
    writeChoice('MOSS', 'HA', 'bug');

    expect(readChoice('FERN', offered)).toEqual({ project: 'AER', type: 'task' });
    expect(readChoice('MOSS', offered)).toEqual({ project: 'HA', type: 'bug' });
    expect(readChoice('OAK', offered)).toEqual({ project: null, type: 'work' });
  });

  it('keeps none chosen as none', () => {
    vi.stubGlobal('localStorage', store());

    writeChoice('FERN', null, 'story');

    expect(readChoice('FERN', offered)).toEqual({ project: null, type: 'story' });
  });

  it('reads a project no longer offered as none chosen, and keeps the type', () => {
    vi.stubGlobal('localStorage', store());
    writeChoice('FERN', 'GONE', 'story');

    expect(readChoice('FERN', offered)).toEqual({ project: null, type: 'story' });
  });

  it.each([
    ['not JSON', 'story', { project: null, type: 'work' }],
    ['not an object', '"story"', { project: null, type: 'work' }],
    ['null', 'null', { project: null, type: 'work' }],
    ['an empty object', '{}', { project: null, type: 'work' }],
    ['a type off the list', '{"project":"HA","type":"ambition"}', { project: 'HA', type: 'work' }],
    ['a type that is not text', '{"project":"HA","type":3}', { project: 'HA', type: 'work' }],
    ['a project that is not text', '{"project":7,"type":"bug"}', { project: null, type: 'bug' }],
  ])('reads %s as the default, keeping whichever half is good', (_, stored, expected) => {
    vi.stubGlobal('localStorage', store({ 'peck.hatchit.FERN': stored }));

    expect(readChoice('FERN', offered)).toEqual(expected);
  });

  it('reads a store that throws as the default, and writes to one without an error', () => {
    const broken = {
      getItem: () => {
        throw new Error('storage is off');
      },
      setItem: () => {
        throw new Error('storage is off');
      },
    };
    vi.stubGlobal('localStorage', broken);

    expect(readChoice('FERN', offered)).toEqual({ project: null, type: 'work' });
    expect(() => writeChoice('FERN', 'HA', 'story')).not.toThrow();
  });

  it('reads as the default where there is no store at all', () => {
    vi.stubGlobal('localStorage', undefined);

    expect(readChoice('FERN', offered)).toEqual({ project: null, type: 'work' });
    expect(() => writeChoice('FERN', 'HA', 'story')).not.toThrow();
  });
});
