import { describe, expect, it } from 'vitest';
import { ageWords } from './ageWords';

const now = new Date('2026-12-05T12:00:00Z');
const ago = (ms: number) => new Date(now.getTime() - ms).toISOString();

describe('ageWords', () => {
  it('reads now under a minute', () => {
    expect(ageWords(ago(59_000), now)).toBe('now');
  });

  it('reads a whole minute at 60 seconds', () => {
    expect(ageWords(ago(60_000), now)).toBe('1m');
  });

  it('counts minutes up to 59', () => {
    expect(ageWords(ago(59 * 60_000), now)).toBe('59m');
  });

  it('counts hours once a minute would be 60', () => {
    expect(ageWords(ago(60 * 60_000), now)).toBe('1h');
    expect(ageWords(ago(3 * 60 * 60_000), now)).toBe('3h');
  });

  it('counts days once an hour would be 24', () => {
    expect(ageWords(ago(24 * 60 * 60_000), now)).toBe('1d');
    expect(ageWords(ago(6 * 24 * 60 * 60_000), now)).toBe('6d');
  });

  it('counts weeks once a day would be 7', () => {
    expect(ageWords(ago(7 * 24 * 60 * 60_000), now)).toBe('1w');
  });

  it('reads now for a time after now, rather than go negative', () => {
    expect(ageWords(new Date(now.getTime() + 60_000).toISOString(), now)).toBe('now');
  });
});
