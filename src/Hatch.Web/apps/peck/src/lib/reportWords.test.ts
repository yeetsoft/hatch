import { describe, expect, it } from 'vitest';
import { agedAt, askerRows, comparedWords, engineeringFigures, nothingIn, sourceRows, tilesOf } from './reportWords';
import { emptyReport, sampleReport } from './reportSamples';
import type { Period } from './reportPeriod';

const now = new Date(2026, 11, 7, 12);
const lastWeek: Period = { kind: 'week', first: '2026-11-30' };

const tiles = (report = sampleReport(), before: ReturnType<typeof sampleReport> | null = null, period = lastWeek) =>
  tilesOf({ report, before, period, now, ownerName: 'Mary' });

describe('comparedWords', () => {
  it('compares this week with last week, and an older one with the week before', () => {
    expect(comparedWords({ kind: 'week', first: '2026-12-07' }, 31, 25, now)).toBe('6 more than last week');
    expect(comparedWords(lastWeek, 3, 5, now)).toBe('2 fewer than the week before');
    expect(comparedWords({ kind: 'week', first: '2026-12-07' }, 4, 4, now)).toBe('Same as last week');
  });

  it('does the same for months', () => {
    expect(comparedWords({ kind: 'month', first: '2026-12-01' }, 2, 1, now)).toBe('1 more than last month');
    expect(comparedWords({ kind: 'month', first: '2026-11-01' }, 1, 3, now)).toBe('2 fewer than the month before');
  });

  it('compares picked dates with nothing', () => {
    expect(comparedWords({ kind: 'range', first: '2026-11-03', last: '2026-11-14' }, 4, 1, now)).toBeNull();
  });
});

describe('tilesOf', () => {
  it('says came in, went out, open, median, time and asked again', () => {
    const before = sampleReport();
    before.totals.cameIn = 1;
    expect(tiles(sampleReport(), before)).toEqual([
      { title: 'Came in', value: '4', line: '3 more than the week before' },
      { title: 'Went out', value: '3', line: '2 done · 1 dropped' },
      { title: 'Open', value: '6', line: '+1 over the period' },
      { title: 'Median to done', value: '2 h 05 min', line: 'from asked to done' },
      { title: 'Time', value: '1 h 30 min', line: 'You 1 h 10 min\nSam 20 min' },
      { title: 'Asked again', value: '2', line: 'asked for more than once' },
    ]);
  });

  it('says open now while the period runs, and how far it fell', () => {
    const report = sampleReport();
    report.readAt = '2026-12-02T12:00:00Z';
    report.totals.openAtStart = 9;
    expect(tiles(report)[2]).toEqual({ title: 'Open now', value: '6', line: '−3 over the period' });
  });

  it('has a dash with nothing done, "0" with no time, and no comparison it was not given', () => {
    const [cameIn, , open, median, time] = tiles(emptyReport());
    expect(cameIn.line).toBeNull();
    expect(open.line).toBe('No change over the period');
    expect(median).toEqual({ title: 'Median to done', value: '—', line: 'Nothing done' });
    expect(time).toEqual({ title: 'Time', value: '0', line: null });
    expect(tiles(emptyReport())[5]).toEqual({ title: 'Asked again', value: '0', line: 'asked for more than once' });
  });

  it('gives no shares where one person kept the time, and names one who has left', () => {
    const report = sampleReport();
    report.time.people = [{ personId: 'p1', name: 'Mary', countedSeconds: 600 }];
    expect(tiles(report)[4].line).toBeNull();
    report.time.people = [
      { personId: 'p1', name: 'Mary', countedSeconds: 600 },
      { personId: 'p9', name: null, countedSeconds: 60 },
    ];
    expect(tiles(report)[4].line).toBe('You 10 min\nSomeone who has left 1 min');
  });
});

describe('the rows', () => {
  it('says who asked, the reader as You and the unnamed as Nobody named, with a bar against the most', () => {
    expect(askerRows(sampleReport(), 'Mary')).toEqual([
      { label: 'Theo', words: '2 in · 2 out', share: 1 },
      { label: 'You', words: '1 in · 1 out', share: 0.5 },
      { label: 'Nobody named', words: '1 in · 0 out', share: 0.5 },
    ]);
  });

  it('counts all five places, the empty ones too', () => {
    expect(sourceRows(sampleReport()).map((row) => `${row.label} ${row.words}`)).toEqual(['Meetings 2', 'Slack 1', 'Email 0', 'Elsewhere 0', 'Not said 1']);
    expect(sourceRows(emptyReport()).every((row) => row.share === 0)).toBe(true);
  });

  it('says what went to engineering', () => {
    expect(engineeringFigures(sampleReport()).map((figure) => `${figure.value} ${figure.words}`)).toEqual([
      '2 tickets sent',
      '1 of those landed',
      '1 shelved',
      '1 todo came back',
      '2 shipped',
    ]);
  });
});

describe('nothingIn', () => {
  it('is a period with nothing in, out, kept or ticketed, whatever stays open', () => {
    const report = emptyReport();
    report.totals.openAtStart = report.totals.openAtEnd = 3;
    expect(nothingIn(report)).toBe(true);
    expect(nothingIn(sampleReport())).toBe(false);
    expect(nothingIn({ ...emptyReport(), cameBack: 1 })).toBe(false);
    expect(nothingIn({ ...emptyReport(), shelved: 1 })).toBe(false);
    expect(nothingIn({ ...emptyReport(), askedAgain: 1, repeatAsks: 1 })).toBe(false);
  });
});

describe('agedAt', () => {
  it('is the period’s end, or the read while it runs', () => {
    expect(agedAt({ to: '2026-12-07T00:00:00Z', readAt: '2026-12-09T00:00:00Z' }).toISOString()).toBe('2026-12-07T00:00:00.000Z');
    expect(agedAt({ to: '2026-12-14T00:00:00Z', readAt: '2026-12-09T00:00:00Z' }).toISOString()).toBe('2026-12-09T00:00:00.000Z');
  });
});
