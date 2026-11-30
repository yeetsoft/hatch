import { describe, expect, it } from 'vitest';
import { isoDay, reportDate, reportPeriod, reportRange, reportTitle, reportView, shortDay, withView } from './ambitionReport';

const params = (search: string) => new URLSearchParams(search);

describe('reportView', () => {
  it('is the report for view=report', () => {
    expect(reportView(params('view=report'))).toBe('report');
  });

  it.each(['', 'view=', 'view=steer', 'view=Report', 'view=reports', 'scope=AER'])('is Steer for "%s"', (search) => {
    expect(reportView(params(search))).toBe('steer');
  });
});

describe('withView', () => {
  it('puts view=report in the address and keeps the scope', () => {
    expect(withView(params('scope=AER,FIL'), 'report').toString()).toBe('scope=AER%2CFIL&view=report');
  });

  it('takes view out for Steer and keeps the scope', () => {
    expect(withView(params('view=report&scope=AER'), 'steer').toString()).toBe('scope=AER');
  });

  it('takes out a view it does not know', () => {
    expect(withView(params('view=other'), 'steer').toString()).toBe('');
  });

  it('leaves the params it was given alone', () => {
    const given = params('scope=AER');
    withView(given, 'report');

    expect(given.toString()).toBe('scope=AER');
  });
});

describe('reportTitle', () => {
  const alpha = { name: 'Alpha' };
  const beta = { name: 'Beta' };
  const gamma = { name: 'Gamma' };

  it('names the one project in scope, and hands it back for its logo', () => {
    expect(reportTitle([beta], true)).toEqual({ title: 'Beta', only: beta });
  });

  it('names the only project held where no scope is chosen', () => {
    expect(reportTitle([alpha], false)).toEqual({ title: 'Alpha', only: alpha });
  });

  it('lists the projects in scope, with no logo', () => {
    expect(reportTitle([alpha, beta], true)).toEqual({ title: 'Alpha and Beta', only: null });
    expect(reportTitle([alpha, beta, gamma], true)).toEqual({ title: 'Alpha, Beta and Gamma', only: null });
  });

  it('says Every project where no scope is chosen and several are held', () => {
    expect(reportTitle([alpha, beta, gamma], false)).toEqual({ title: 'Every project', only: null });
  });

  it('says Every project where Hatch holds none', () => {
    expect(reportTitle([], false)).toEqual({ title: 'Every project', only: null });
  });
});

/* Dates are built from local parts, and read back in local parts, so these hold
   in whatever zone the runner is in. */
describe('the period and its dates', () => {
  const covering = (now: Date) => reportRange(reportPeriod(now));

  it('is today and the 13 days before it', () => {
    const { from, to } = reportPeriod(new Date(2026, 10, 29, 23, 59));

    expect([isoDay(from), isoDay(to)]).toEqual(['2026-11-16', '2026-11-29']);
    expect([from.getHours(), to.getHours()]).toEqual([0, 0]);
  });

  it('is the same period at any hour of the day', () => {
    expect(covering(new Date(2026, 10, 29, 0, 0))).toBe(covering(new Date(2026, 10, 29, 23, 59)));
  });

  it('gives a date day then month, with the month in full and the year', () => {
    expect(reportDate(new Date(2026, 10, 29))).toBe('29 November 2026');
    expect(reportDate(new Date(2027, 0, 8))).toBe('8 January 2027');
  });

  it('gives a short day with the month in three letters and no year in the year of now', () => {
    const now = new Date(2026, 10, 29);

    expect(shortDay(new Date(2026, 0, 30, 23, 30), now)).toBe('30 Jan');
    expect(shortDay(new Date(2026, 11, 8), now)).toBe('8 Dec');
  });

  it('adds the year to a short day in another year', () => {
    const now = new Date(2026, 10, 29);

    expect(shortDay(new Date(2027, 0, 30), now)).toBe('30 Jan 2027');
    expect(shortDay(new Date(2025, 4, 1), now)).toBe('1 May 2025');
  });

  it('says the month and the year once inside one month', () => {
    expect(covering(new Date(2026, 10, 29))).toBe('16 – 29 November 2026');
  });

  it('names both months where the period crosses one', () => {
    expect(covering(new Date(2026, 11, 6))).toBe('23 November – 6 December 2026');
  });

  it('names both years where the period crosses one', () => {
    expect(covering(new Date(2027, 0, 9))).toBe('27 December 2026 – 9 January 2027');
  });

  it('counts calendar days across February and across a clock change', () => {
    expect(covering(new Date(2028, 2, 5))).toBe('21 February – 5 March 2028');
    expect(covering(new Date(2027, 2, 20))).toBe('7 – 20 March 2027');
    expect(covering(new Date(2027, 10, 10))).toBe('28 October – 10 November 2027');
  });
});
