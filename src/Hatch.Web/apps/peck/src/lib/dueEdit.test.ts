import { describe, expect, it } from 'vitest';
import { dueDay, dueOutcome } from './dueEdit';

describe('dueDay', () => {
  it('is the day of a date, and of a date with a time', () => {
    expect(dueDay('2026-12-24')).toBe('2026-12-24');
    expect(dueDay('2026-12-24T17:30:00+00:00')).toBe('2026-12-24');
  });

  it('is nothing for no date', () => {
    expect(dueDay(null)).toBe('');
  });
});

describe('dueOutcome', () => {
  it('saves a picked day as a date alone', () => {
    expect(dueOutcome(null, '2026-12-24')).toEqual({ kind: 'save', to: '2026-12-24' });
  });

  it('writes an empty text to clear the date', () => {
    expect(dueOutcome('2026-12-24', '')).toEqual({ kind: 'save', to: '' });
  });

  it('writes nothing to clear what is not there', () => {
    expect(dueOutcome(null, '')).toEqual({ kind: 'keep' });
  });

  it('writes nothing for the day the todo already has, even where it has a time', () => {
    expect(dueOutcome('2026-12-24T17:30:00+00:00', '2026-12-24')).toEqual({ kind: 'keep' });
  });

  it('writes nothing for what is not a day', () => {
    expect(dueOutcome(null, 'tomorrow')).toEqual({ kind: 'keep' });
  });
});
