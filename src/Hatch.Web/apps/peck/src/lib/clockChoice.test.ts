import { describe, expect, it } from 'vitest';
import { chooseEarlierEnd, chooseLateEnd, chooseStart } from './clockChoice';

const now = new Date(2026, 11, 5, 14, 30);
const started = new Date(2026, 11, 5, 9, 0, 30).toISOString();

describe('chooseStart', () => {
  it('takes a time today, or yesterday where it is ahead of now', () => {
    expect(chooseStart('08:00', now)).toEqual({ ok: true, at: new Date(2026, 11, 5, 8, 0).toISOString() });
    expect(chooseStart('20:00', now)).toEqual({ ok: true, at: new Date(2026, 11, 4, 20, 0).toISOString() });
  });

  it('asks for a time where none was given', () => {
    expect(chooseStart('', now)).toEqual({ ok: false, sentence: 'Say a time first.' });
  });
});

describe('chooseEarlierEnd', () => {
  it('takes a time between the start and now', () => {
    expect(chooseEarlierEnd('12:15', started, now)).toEqual({ ok: true, at: new Date(2026, 11, 5, 12, 15).toISOString() });
  });

  it('refuses a time before the start, in a sentence, without sending anything', () => {
    expect(chooseEarlierEnd('08:00', started, now)).toEqual({ ok: false, sentence: 'That is before you clocked in.' });
  });

  it('reads the minute the session began in as its start', () => {
    expect(chooseEarlierEnd('09:00', started, now)).toEqual({ ok: true, at: started });
  });
});

describe('chooseLateEnd', () => {
  const long = new Date(2026, 11, 1, 9, 0).toISOString();

  it('takes a date and time from the start to 24 hours on', () => {
    expect(chooseLateEnd('2026-12-01T17:30', long, now)).toEqual({ ok: true, at: new Date(2026, 11, 1, 17, 30).toISOString() });
    expect(chooseLateEnd('2026-12-02T09:00', long, now)).toEqual({ ok: true, at: new Date(2026, 11, 2, 9, 0).toISOString() });
  });

  it('refuses one before the start, or past 24 hours on, or in the future', () => {
    expect(chooseLateEnd('2026-11-30T23:00', long, now)).toMatchObject({ ok: false, sentence: 'That is before you clocked in.' });
    expect(chooseLateEnd('2026-12-02T09:01', long, now)).toMatchObject({ ok: false });
    expect(chooseLateEnd('2026-12-05T15:00', started, now)).toMatchObject({ ok: false });
  });

  it('asks for a time where none was given', () => {
    expect(chooseLateEnd('', long, now)).toEqual({ ok: false, sentence: 'Say a time first.' });
  });
});
