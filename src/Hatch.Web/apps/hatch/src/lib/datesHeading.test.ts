import { describe, expect, it } from 'vitest';
import { datesHeading } from './datesHeading';
import { momentTitle, parseMoment } from './schedule';

const title = (text: string) => momentTitle(parseMoment(text)!);

describe('datesHeading', () => {
  it('is null when neither date is set', () => {
    expect(datesHeading('', '')).toBeNull();
    expect(datesHeading(null, undefined)).toBeNull();
  });

  it('names the ready date and its day', () => {
    expect(datesHeading('2026-12-15', '')).toBe(`Ready to start ${title('2026-12-15')}`);
  });

  it('names the due date and its day', () => {
    expect(datesHeading('', '2026-12-15')).toBe(`Due ${title('2026-12-15')}`);
  });

  it('names both, ready first', () => {
    expect(datesHeading('2026-12-15', '2027-01-04')).toBe(
      `Ready to start ${title('2026-12-15')} · Due ${title('2027-01-04')}`,
    );
  });

  it('carries a time when the date has one', () => {
    const at = '2026-12-15T09:30:00';

    expect(datesHeading('', at)).toBe(`Due ${title(at)}`);
    expect(datesHeading('', at)).not.toBe(datesHeading('', '2026-12-15'));
  });

  it('skips a string that is not a date', () => {
    expect(datesHeading('not a date', '')).toBeNull();
    expect(datesHeading('not a date', '2026-12-15')).toBe(`Due ${title('2026-12-15')}`);
  });
});
