import { afterEach, describe, expect, it, vi } from 'vitest';
import {
  coveringMasthead,
  coveringPeriod,
  coveringWords,
  readCovering,
  readReader,
  readStoredReader,
  reportLink,
  READER_STORAGE_KEY,
  withCovering,
  withReader,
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
    expect(coveringWords('2w')).toBe('in these two weeks');
    expect(coveringWords('4w')).toBe('in these four weeks');
    expect(coveringWords('start')).toBe('since each ambition started');
  });

  it('words the masthead', () => {
    expect(coveringMasthead(NOW, '2w')).toBe('Covering 16 – 29 November 2026');
    expect(coveringMasthead(NOW, '4w')).toBe('Covering 2 – 29 November 2026');
    expect(coveringMasthead(NOW, 'start')).toBe('Covering each ambition since it started');
  });
});

describe('the link that opens the same report', () => {
  const base = 'https://example.test/ambitions';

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
