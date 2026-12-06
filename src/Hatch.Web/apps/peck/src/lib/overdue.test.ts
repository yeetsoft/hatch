import { describe, expect, it } from 'vitest';
import { isOverdue } from './overdue';

const now = new Date('2026-12-05T12:00:00Z');

describe('isOverdue', () => {
  it('is false with no due date', () => {
    expect(isOverdue(null, 'open', now)).toBe(false);
  });

  it('is false for a closed todo, however old the date', () => {
    expect(isOverdue('2020-01-01', 'done', now)).toBe(false);
    expect(isOverdue('2020-01-01', 'dropped', now)).toBe(false);
  });

  it('a bare date is overdue once its day is behind, not before', () => {
    expect(isOverdue('2026-12-04', 'open', now)).toBe(true);
    expect(isOverdue('2026-12-05', 'open', now)).toBe(false);
    expect(isOverdue('2026-12-06', 'open', now)).toBe(false);
  });

  it('a moment with a time is overdue the minute it has passed', () => {
    expect(isOverdue('2026-12-05T11:59:00Z', 'open', now)).toBe(true);
    expect(isOverdue('2026-12-05T12:01:00Z', 'open', now)).toBe(false);
  });

  it('is false for text that will not parse as a date', () => {
    expect(isOverdue('whenever', 'open', now)).toBe(false);
  });
});
