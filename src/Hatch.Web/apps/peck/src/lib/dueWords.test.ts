import { describe, expect, it } from 'vitest';
import { dueWords } from './dueWords';

// Sunday 6 December 2026, late in the evening: still that day.
const now = new Date(2026, 11, 6, 23, 30);

describe('dueWords', () => {
  it('says today and tomorrow', () => {
    expect(dueWords('2026-12-06', now)).toBe('today');
    expect(dueWords('2026-12-07', now)).toBe('tomorrow');
  });

  it('names the day for the rest of the coming week', () => {
    expect(dueWords('2026-12-11', now)).toBe('Fri');
    expect(dueWords('2026-12-12', now)).toBe('Sat');
  });

  it('gives the date from a week out, and for a day gone', () => {
    expect(dueWords('2026-12-13', now)).toBe('13 Dec 2026');
    expect(dueWords('2027-01-05', now)).toBe('5 Jan 2027');
    expect(dueWords('2026-12-05', now)).toBe('5 Dec 2026');
  });

  it('says text that is no date as it is', () => {
    expect(dueWords('nonsense', now)).toBe('nonsense');
  });
});
