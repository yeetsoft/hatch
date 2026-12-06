import { describe, expect, it } from 'vitest';
import type { ShownList } from '../keep';
import type { Stretch } from '../keep/stretch';
import { clockWords, readClock, stretchOn } from './focusClock';

const started = Date.parse('2026-12-06T09:00:00Z');
const stretch = (overrides: Partial<Stretch> = {}): Stretch => ({ list: 'FERN', todo: 'TODO-3', startedAt: started, banked: 0, ...overrides });

describe('clockWords', () => {
  it('reads minutes and seconds, and hours from the first', () => {
    expect(clockWords(0)).toBe('0:00');
    expect(clockWords(59)).toBe('0:59');
    expect(clockWords(60)).toBe('1:00');
    expect(clockWords(1122)).toBe('18:42');
    expect(clockWords(3599)).toBe('59:59');
    expect(clockWords(3600)).toBe('1:00:00');
    expect(clockWords(3600 + 5 * 60 + 9)).toBe('1:05:09');
  });

  it('floors a part of a second, and is never negative or NaN', () => {
    expect(clockWords(59.9)).toBe('0:59');
    expect(clockWords(-5)).toBe('0:00');
    expect(clockWords(Number.NaN)).toBe('0:00');
    expect(clockWords(Number.POSITIVE_INFINITY)).toBe('0:00');
  });
});

describe('readClock', () => {
  it('reads the running seconds from the start time, whatever came between', () => {
    const at = started + 125_400;

    expect(readClock({ stretch: stretch(), banked: 0, counted: 0, at })).toEqual({ sitting: 125, total: 125 });
  });

  it('adds the banked pieces to the sitting, and never to the total, which already holds them', () => {
    // 600 s were queued this sitting, so the todo's own count already has them: 2460 in all.
    const clock = readClock({ stretch: stretch({ banked: 600 }), banked: 600, counted: 2460, at: started + 60_000 });

    expect(clock).toEqual({ sitting: 660, total: 2520 });
  });

  it('holds the banked time alone while no stretch runs, as a pause does', () => {
    expect(readClock({ stretch: undefined, banked: 600, counted: 2460, at: started + 999_000 })).toEqual({ sitting: 600, total: 2460 });
  });

  it('never goes backwards, and never reads a count that is not a number', () => {
    expect(readClock({ stretch: stretch(), banked: 0, counted: 0, at: started - 5000 })).toEqual({ sitting: 0, total: 0 });
    expect(readClock({ stretch: undefined, banked: Number.NaN, counted: -3, at: started })).toEqual({ sitting: 0, total: 0 });
  });
});

describe('stretchOn', () => {
  const list = { key: 'FERN', madeKeys: { 'make-1': 'TODO-9' }, full: { open: [{ key: 'TODO-3' }, { key: 'TODO-9' }], closed: [] } } as unknown as ShownList;

  it('answers the stretch for the todo it was opened on', () => {
    expect(stretchOn(stretch(), list, 'TODO-3')).toEqual(stretch());
  });

  it('follows a todo made here to the key it was sent as', () => {
    expect(stretchOn(stretch({ todo: 'make-1' }), list, 'TODO-9')).toBeDefined();
  });

  it('answers nothing for another todo, another list, or no list yet', () => {
    expect(stretchOn(stretch(), list, 'TODO-9')).toBeUndefined();
    expect(stretchOn(stretch({ list: 'OAK' }), list, 'TODO-3')).toBeUndefined();
    expect(stretchOn(stretch(), undefined, 'TODO-3')).toBeUndefined();
    expect(stretchOn(undefined, list, 'TODO-3')).toBeUndefined();
  });
});
