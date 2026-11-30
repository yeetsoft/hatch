import { afterEach, describe, expect, it, vi } from 'vitest';
import { reportView } from './ambitionReport';
import { rawScope } from './scope';
import {
  coveringMasthead,
  coveringPeriod,
  coveringRange,
  coveringWords,
  pastPeriodLine,
  periodDays,
  periodName,
  parseInstant,
  readCovering,
  readDates,
  readReader,
  readStoredReader,
  reportLink,
  READER_STORAGE_KEY,
  withCovering,
  withReader,
  wholeDays,
  writeStoredReader,
} from './reportSettings';

const q = (search: string) => new URLSearchParams(search);
const NOW = new Date(2026, 10, 29, 12, 0);

/** A localStorage that holds what it is given, and can be made to throw. */
function stubStorage(initial: Record<string, string> = {}, throws = false) {
  const data = { ...initial };
  vi.stubGlobal('window', {
    localStorage: {
      getItem: (k: string) => {
        if (throws) throw new Error('blocked');
        return k in data ? data[k] : null;
      },
      setItem: (k: string, v: string) => {
        if (throws) throw new Error('blocked');
        data[k] = v;
      },
    },
  });
  return data;
}

afterEach(() => vi.unstubAllGlobals());

describe('the period the address names', () => {
  it.each([
    ['', '2w'],
    ['covering=4w', '4w'],
    ['covering=start', 'start'],
    ['covering=2w', '2w'],
    ['covering=6w', '2w'],
    ['covering=', '2w'],
    ['covering=START', '2w'],
  ])('reads %j as %s', (search, expected) => {
    expect(readCovering(q(search))).toBe(expected);
  });

  it('writes nothing for two weeks and the name for the others', () => {
    expect(withCovering(q('covering=4w'), '2w').toString()).toBe('');
    expect(withCovering(q(''), '4w').toString()).toBe('covering=4w');
    expect(withCovering(q(''), 'start').toString()).toBe('covering=start');
  });

  it('keeps every other param and never mutates its input', () => {
    const params = q('view=report&scope=AER,FIL&for=team');

    expect(withCovering(params, '4w').toString()).toBe('view=report&scope=AER%2CFIL&for=team&covering=4w');
    expect(params.toString()).toBe('view=report&scope=AER%2CFIL&for=team');
  });
});

describe('who the report is written for', () => {
  it('reads the address first', () => {
    expect(readReader(q('for=team'), 'client')).toBe('team');
    expect(readReader(q('for=client'), 'team')).toBe('client');
  });

  it('falls back to what the browser remembers, then to Client', () => {
    expect(readReader(q(''), 'team')).toBe('team');
    expect(readReader(q(''), null)).toBe('client');
  });

  it.each(['for=', 'for=Team', 'for=everyone'])('reads %j the same as none', (search) => {
    expect(readReader(q(search), 'team')).toBe('team');
    expect(readReader(q(search), null)).toBe('client');
  });

  it('always writes the choice, Client too, and keeps the rest', () => {
    const params = q('view=report');

    expect(withReader(params, 'client').toString()).toBe('view=report&for=client');
    expect(withReader(q('for=client&covering=4w'), 'team').toString()).toBe('for=team&covering=4w');
    expect(params.toString()).toBe('view=report');
  });
});

describe('what the browser remembers', () => {
  it('reads what was written', () => {
    const data = stubStorage();
    writeStoredReader('team');

    expect(data[READER_STORAGE_KEY]).toBe('team');
    expect(readStoredReader()).toBe('team');
  });

  it('reads none for an empty store and for a word it does not know', () => {
    stubStorage();
    expect(readStoredReader()).toBeNull();

    stubStorage({ [READER_STORAGE_KEY]: 'everyone' });
    expect(readStoredReader()).toBeNull();
  });

  it('never throws', () => {
    stubStorage({}, true);

    expect(readStoredReader()).toBeNull();
    expect(() => writeStoredReader('team')).not.toThrow();
  });
});

describe('the days a choice covers', () => {
  const day = (d: Date | null) => d && [d.getFullYear(), d.getMonth() + 1, d.getDate()];

  it('is today and the 13 days before for two weeks', () => {
    const { from, to } = coveringPeriod(NOW, '2w');

    expect(day(from)).toEqual([2026, 11, 16]);
    expect(day(to)).toEqual([2026, 11, 29]);
  });

  it('is today and the 27 days before for four weeks', () => {
    const { from, to } = coveringPeriod(NOW, '4w');

    expect(day(from)).toEqual([2026, 11, 2]);
    expect(day(to)).toEqual([2026, 11, 29]);
  });

  it('has no one start for since each ambition started', () => {
    const { from, to } = coveringPeriod(NOW, 'start');

    expect(from).toBeNull();
    expect(day(to)).toEqual([2026, 11, 29]);
  });

  it('cuts by calendar day across a month and a year', () => {
    expect(day(coveringPeriod(new Date(2027, 0, 10, 23, 30), '4w').from)).toEqual([2026, 12, 14]);
  });
});

describe('the words for a choice', () => {
  it('says each period', () => {
    expect(coveringWords(coveringPeriod(NOW, '2w'))).toBe('in these two weeks');
    expect(coveringWords(coveringPeriod(NOW, '4w'))).toBe('in these four weeks');
    expect(coveringWords(coveringPeriod(NOW, 'start'))).toBe('since each ambition started');
  });

  it('words the masthead', () => {
    expect(coveringMasthead(coveringPeriod(NOW, '2w'))).toBe('Covering 16 – 29 November 2026');
    expect(coveringMasthead(coveringPeriod(NOW, '4w'))).toBe('Covering 2 – 29 November 2026');
    expect(coveringMasthead(coveringPeriod(NOW, 'start'))).toBe('Covering each ambition since it started');
  });
});

const days = (from: [number, number, number], to: [number, number, number]) => ({
  from: new Date(from[0], from[1] - 1, from[2]),
  to: new Date(to[0], to[1] - 1, to[2]),
});

describe('the words from the days of a period', () => {
  it.each([
    [days([2027, 1, 9], [2027, 1, 15]), 'in this week'],
    [days([2027, 1, 2], [2027, 1, 15]), 'in these two weeks'],
    [days([2027, 1, 1], [2027, 1, 28]), 'in these four weeks'],
    [days([2027, 1, 29], [2027, 1, 29]), 'on 29 January'],
    [days([2027, 1, 2], [2027, 1, 11]), 'from 2 to 11 January'],
    [days([2026, 11, 23], [2026, 12, 6]), 'in these two weeks'],
    [days([2026, 11, 23], [2026, 12, 7]), 'from 23 November to 7 December'],
    [days([2026, 12, 20], [2027, 1, 2]), 'in these two weeks'],
    [days([2026, 12, 20], [2027, 1, 5]), 'from 20 December 2026 to 5 January'],
    [days([2027, 3, 20], [2027, 4, 2]), 'in these two weeks'],
  ])('reads %j as %s', (period, words) => {
    expect(coveringWords(period)).toBe(words);
  });

  it('counts calendar days, never hours, across a clock change', () => {
    expect(periodDays(days([2027, 3, 15], [2027, 3, 28]))).toBe(14);
    expect(periodDays(days([2027, 10, 18], [2027, 10, 31]))).toBe(14);
  });
});

/* An instant is read at a stated offset, so these hold in whatever zone the runner is in. */
describe('the whole days of a period', () => {
  const day = (d: Date) => [d.getFullYear(), d.getMonth() + 1, d.getDate()];
  const at = (iso: string) => new Date(iso);
  const named = (from: string, to: string, offset = 0) => {
    const period = wholeDays(at(from), at(to), offset);
    return [day(period.from), day(period.to)];
  };

  it('starts from the first whole day, the day it ends in the last', () => {
    expect(named('2027-01-01T09:00:00Z', '2027-01-15T09:00:00Z')).toEqual([
      [2027, 1, 2],
      [2027, 1, 15],
    ]);
    expect(named('2026-12-18T09:00:00Z', '2027-01-01T09:00:00Z')).toEqual([
      [2026, 12, 19],
      [2027, 1, 1],
    ]);
  });

  it('counts a midnight start, and one in the first hour, as the start of that day', () => {
    expect(named('2027-01-02T00:00:00Z', '2027-01-15T09:00:00Z')[0]).toEqual([2027, 1, 2]);
    expect(named('2027-01-02T00:59:59Z', '2027-01-15T09:00:00Z')[0]).toEqual([2027, 1, 2]);
    expect(named('2027-01-02T01:00:00Z', '2027-01-15T09:00:00Z')[0]).toEqual([2027, 1, 2]);
    expect(named('2027-01-02T01:00:01Z', '2027-01-15T09:00:00Z')[0]).toEqual([2027, 1, 3]);
  });

  it('is the day it ends in alone where no whole day comes before it', () => {
    expect(named('2027-01-29T09:00:00Z', '2027-01-29T17:00:00Z')).toEqual([
      [2027, 1, 29],
      [2027, 1, 29],
    ]);
    expect(named('2027-01-28T09:00:00Z', '2027-01-29T09:00:00Z')).toEqual([
      [2027, 1, 29],
      [2027, 1, 29],
    ]);
  });

  it('cuts days at the reader own offset', () => {
    // 22:00 UTC on the 1st is 09:00 on the 2nd at +11 hours.
    expect(named('2027-01-01T22:00:00Z', '2027-01-15T09:00:00Z', 660)).toEqual([
      [2027, 1, 3],
      [2027, 1, 15],
    ]);
  });

  it('keeps a start an hour off midnight, as a clock change leaves it, to fourteen days', () => {
    // Midnight 13 days back, read with an offset an hour either side of the one it was cut at.
    const to = '2027-03-29T10:00:00Z';
    expect(periodDays(wholeDays(at('2027-03-15T23:00:00Z'), at(to), 60))).toBe(14);
    expect(periodDays(wholeDays(at('2027-03-16T01:00:00Z'), at(to), 0))).toBe(14);
  });
});

describe('the instants an address names', () => {
  it.each([
    ['2027-01-15T09:00:00Z', '2027-01-15T09:00:00.000Z'],
    ['2027-01-15T09:00Z', '2027-01-15T09:00:00.000Z'],
    ['2027-01-15T09:00:00', '2027-01-15T09:00:00.000Z'],
    ['2027-01-15T10:00:00+01:00', '2027-01-15T09:00:00.000Z'],
    ['2027-01-15T04:00:00-05:00', '2027-01-15T09:00:00.000Z'],
    ['2027-01-15T09:00:00.987Z', '2027-01-15T09:00:00.000Z'],
    ['2027-01-15', '2027-01-15T00:00:00.000Z'],
  ])('reads %s', (text, iso) => {
    expect(parseInstant(text)?.toISOString()).toBe(iso);
  });

  it.each([
    null,
    '',
    'start',
    '15 January 2027',
    '01/15/2027',
    '2027-02-30',
    '2027-13-01',
    '2027-01-15T24:00:00Z',
    '2027-01-15 09:00:00Z',
    '2027-01-15T09:00:00+25:00',
  ])('does not read %j', (text) => {
    expect(parseInstant(text)).toBeNull();
  });

  it('names a period only with both there, in order', () => {
    expect(readDates(q('from=2027-01-01T09:00:00Z&to=2027-01-15T09:00:00Z'))).toEqual({
      from: new Date('2027-01-01T09:00:00Z'),
      to: new Date('2027-01-15T09:00:00Z'),
    });
    expect(readDates(q('from=2027-01-01&to=2027-01-01'))).not.toBeNull();
    expect(readDates(q('from=2027-01-01'))).toBeNull();
    expect(readDates(q('to=2027-01-01'))).toBeNull();
    expect(readDates(q('from=2027-01-15&to=2027-01-01'))).toBeNull();
    expect(readDates(q('from=never&to=2027-01-01'))).toBeNull();
  });

  it('beats covering, and falls back to it when no period is named', () => {
    expect(readCovering(q('from=2027-01-01&to=2027-01-15&covering=4w'))).toBe('dates');
    expect(readCovering(q('from=2027-01-01&covering=4w'))).toBe('4w');
    expect(readCovering(q('from=2027-01-15&to=2027-01-01'))).toBe('2w');
    expect(readCovering(q('from=x&to=y&covering=start'))).toBe('start');
  });

  it('is taken out of the address by any choice of the other three', () => {
    const params = q('view=report&from=2027-01-01&to=2027-01-15&for=team');

    for (const covering of ['2w', '4w', 'start'] as const) {
      const next = withCovering(params, covering);
      expect(next.has('from')).toBe(false);
      expect(next.has('to')).toBe(false);
      expect(next.get('for')).toBe('team');
    }
    expect(params.has('from')).toBe(true);
  });

  it('survives a change of reader', () => {
    expect(withReader(q('from=2027-01-01&to=2027-01-15'), 'team').toString()).toBe(
      'from=2027-01-01&to=2027-01-15&for=team',
    );
  });
});

describe('a named period', () => {
  const dates = { from: new Date('2027-01-01T09:00:00Z'), to: new Date('2027-01-15T09:00:00Z') };
  const THEN = new Date(2027, 0, 30, 12, 0);
  const period = wholeDays(dates.from, dates.to, 0);

  it('is the first whole day to the day it ends in', () => {
    expect(coveringWords(period)).toBe('in these two weeks');
    expect(coveringMasthead(period)).toBe('Covering 2 – 15 January 2027');
    expect(periodName(period, THEN)).toBe('2 – 15 January');
  });

  it('says a year only on an end that is not in this year', () => {
    expect(periodName(period, new Date(2028, 0, 3))).toBe('2 – 15 January 2027');
    expect(periodName(days([2026, 12, 19], [2027, 1, 1]), THEN)).toBe('19 December 2026 – 1 January');
    expect(periodName(days([2026, 11, 23], [2026, 12, 6]), THEN)).toBe('23 November – 6 December 2026');
  });

  /* The same cases AmbitionReportSummaryTests pins for AmbitionReport.PeriodName (HA-2913): a progress
     report message names its period with the server's twin of this, so the two must agree. */
  it.each([
    [[2027, 1, 2], [2027, 1, 15], 2027, '2 – 15 January'],
    [[2027, 1, 20], [2027, 2, 2], 2027, '20 January – 2 February'],
    [[2026, 12, 28], [2027, 1, 4], 2027, '28 December 2026 – 4 January'],
    [[2026, 12, 28], [2027, 1, 4], 2026, '28 December – 4 January 2027'],
    [[2026, 12, 2], [2026, 12, 15], 2027, '2 – 15 December 2026'],
    [[2026, 11, 30], [2026, 12, 13], 2027, '30 November – 13 December 2026'],
    [[2026, 12, 15], [2026, 12, 15], 2027, '15 December 2026'],
  ] as const)('names %j to %j, read in %i, as %s', (from, to, year, expected) => {
    expect(periodName(days([...from], [...to]), new Date(year, 5, 1))).toBe(expected);
  });

  it('names one day as that day, in the masthead too', () => {
    const one = days([2027, 1, 29], [2027, 1, 29]);

    expect(periodName(one, THEN)).toBe('29 January');
    expect(coveringMasthead(one)).toBe('Covering 29 January 2027');
  });

  it('asks the read with exactly the two instants', () => {
    expect(coveringRange(period, 'dates', dates)).toEqual({
      from: '2027-01-01T09:00:00.000Z',
      to: '2027-01-15T09:00:00.000Z',
    });
    expect(coveringRange(coveringPeriod(NOW, '2w'), '2w', null).to).toBeNull();
    expect(coveringRange(coveringPeriod(NOW, 'start'), 'start', null)).toEqual({ from: 'start', to: null });
  });

  it('says which parts are as they stand today, and the spend to the team alone', () => {
    expect(pastPeriodLine('client')).toContain('past period');
    expect(pastPeriodLine('client')).not.toContain('spend');
    expect(pastPeriodLine('team')).toContain('the spend');
  });
});

/* The address a progress report message opens, as the server writes it (ChatLinks.Report). The text is
   the fixture ChatLinksReportTests holds, character for character: change one and the other fails. */
describe('the address a progress report message opens', () => {
  const link =
    'https://hatch.example.test/ambitions?view=report&scope=AER,HA&for=team&from=2026-11-16T00:00:00Z&to=2026-11-29T23:59:59Z';
  const params = new URL(link).searchParams;

  it('opens the report', () => {
    expect(reportView(params)).toBe('report');
  });

  it('names the two instants, and the period they make', () => {
    expect(parseInstant(params.get('from'))).toEqual(new Date('2026-11-16T00:00:00Z'));
    expect(parseInstant(params.get('to'))).toEqual(new Date('2026-11-29T23:59:59Z'));
    expect(readDates(params)).toEqual({ from: new Date('2026-11-16T00:00:00Z'), to: new Date('2026-11-29T23:59:59Z') });
    expect(readCovering(params)).toBe('dates');
  });

  it('names who it is written for, whatever the browser remembers', () => {
    expect(readReader(params, 'client')).toBe('team');
    expect(readReader(new URL(link.replace('for=team', 'for=client')).searchParams, 'team')).toBe('client');
  });

  it('names the scope with its commas as they stand', () => {
    expect(rawScope(params)).toEqual(['AER', 'HA']);
    expect(rawScope(new URL(link.replace('scope=AER,HA&', '')).searchParams)).toEqual([]);
  });
});

describe('the link that opens the same report', () => {
  const base = 'https://example.test/ambitions';

  it('writes the two instants in place of covering, and covering again for the others', () => {
    const dates = { from: new Date('2027-01-01T09:00:00Z'), to: new Date('2027-01-15T09:00:00.987Z') };

    expect(reportLink(base, q('covering=4w'), 'dates', 'team', [], dates)).toBe(
      `${base}?view=report&from=2027-01-01T09%3A00%3A00Z&to=2027-01-15T09%3A00%3A00Z&for=team`,
    );
    expect(reportLink(base, q('from=2027-01-01&to=2027-01-15'), '4w', 'team', [], dates)).toBe(
      `${base}?view=report&covering=4w&for=team`,
    );
  });

  it('writes every choice out, the defaults too', () => {
    expect(reportLink(base, q(''), '2w', 'client', [])).toBe(`${base}?view=report&covering=2w&for=client`);
  });

  it.each([
    ['4w', 'team'],
    ['start', 'client'],
  ] as const)('writes %s and %s', (covering, reader) => {
    expect(reportLink(base, q(''), covering, reader, [])).toBe(
      `${base}?view=report&covering=${covering}&for=${reader}`,
    );
  });

  it('writes the scope with its commas', () => {
    expect(reportLink(base, q(''), '4w', 'team', ['AER', 'FIL'])).toBe(
      `${base}?view=report&covering=4w&for=team&scope=AER,FIL`,
    );
  });

  it('replaces what the address holds, and keeps what it does not know', () => {
    expect(reportLink(base, q('covering=bad&for=x&scope=OLD&tab=1'), '2w', 'client', [])).toBe(
      `${base}?covering=2w&for=client&tab=1&view=report`,
    );
  });

  it('never mutates its input', () => {
    const params = q('view=steer');
    reportLink(base, params, '4w', 'team', ['AER']);

    expect(params.toString()).toBe('view=steer');
  });
});
