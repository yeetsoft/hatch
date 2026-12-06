import { describe, expect, it } from 'vitest';
import { timeWords } from './timeWords';

describe('timeWords', () => {
  it.each([
    [0, 'under a minute'],
    [1, 'under a minute'],
    [59, 'under a minute'],
    [60, '1 min'],
    [61, '1 min'],
    [119, '1 min'],
    [2460, '41 min'],
    [3599, '59 min'],
    [3600, '1 h 00 min'],
    [7500, '2 h 05 min'],
    [36000, '10 h 00 min'],
  ])('reads %s seconds as %s', (seconds, words) => {
    expect(timeWords(seconds)).toBe(words);
  });

  it('reads a number that is not a time as under a minute', () => {
    expect(timeWords(Number.NaN)).toBe('under a minute');
    expect(timeWords(-90)).toBe('under a minute');
    expect(timeWords(Number.POSITIVE_INFINITY)).toBe('under a minute');
  });
});
