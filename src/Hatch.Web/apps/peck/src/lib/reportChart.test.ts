import { describe, expect, it } from 'vitest';
import { addDays, type Period } from './reportPeriod';
import { GAP, HEIGHT, LEAST_PITCH, MOST_BAR, PLOT_HEIGHT, TOP, inAndOutChart, inAndOutRows, ticksFor } from './reportChart';

const now = new Date(2026, 11, 7, 12);
const week: Period = { kind: 'week', first: '2026-11-30' };
const row = (day: string, cameIn = 0, done = 0, dropped = 0) => ({ day, cameIn, done, dropped });

/** A known week: Monday 3 in, 0 out; Tuesday 1 in, 3 out (2 done, 1 dropped); the rest empty. */
const known = [row('2026-11-30', 3), row('2026-12-01', 1, 2, 1)];

/** `count` days from a day, each with one in and one done. */
const run = (first: string, count: number) => Array.from({ length: count }, (_, at) => row(addDays(first, at), 1, 1));

describe('ticksFor', () => {
  it('steps by 1 from 0 to 5', () => {
    expect(ticksFor(0)).toEqual([0]);
    expect(ticksFor(1)).toEqual([0, 1]);
    expect(ticksFor(5)).toEqual([0, 1, 2, 3, 4, 5]);
  });

  it('steps by 2 for 6 to 10, then by 5', () => {
    expect(ticksFor(6)).toEqual([0, 2, 4, 6]);
    expect(ticksFor(7)).toEqual([0, 2, 4, 6, 8]);
    expect(ticksFor(10)).toEqual([0, 2, 4, 6, 8, 10]);
    expect(ticksFor(12)).toEqual([0, 5, 10, 15]);
  });

  it('goes on by 10, 20, 50, 100', () => {
    expect(ticksFor(48)).toEqual([0, 10, 20, 30, 40, 50]);
    expect(ticksFor(51)).toEqual([0, 20, 40, 60]);
    expect(ticksFor(130)).toEqual([0, 50, 100, 150]);
  });

  it('never has more than six ticks, all whole, the top at or above the largest', () => {
    for (let largest = 0; largest <= 2000; largest += 1) {
      const ticks = ticksFor(largest);
      expect(ticks.length).toBeLessThanOrEqual(6);
      expect(ticks[ticks.length - 1]).toBeGreaterThanOrEqual(largest);
      expect(ticks.every(Number.isInteger)).toBe(true);
    }
  });
});

describe('inAndOutRows', () => {
  it('is a row a day for a week, empty days included, out being done and dropped', () => {
    const { unit, rows } = inAndOutRows(known, week, now);
    expect(unit).toBe('day');
    expect(rows).toHaveLength(7);
    expect(rows[1]).toMatchObject({ first: '2026-12-01', label: 'Tue 1', words: 'Tue 1 Dec', cameIn: 1, done: 2, dropped: 1, wentOut: 3 });
    expect(rows[6]).toMatchObject({ cameIn: 0, wentOut: 0 });
  });

  it('draws 31 days by day and 32 by week', () => {
    const by31 = inAndOutRows(run('2026-11-02', 31), { kind: 'range', first: '2026-11-02', last: '2026-12-02' }, now);
    expect(by31.unit).toBe('day');
    expect(by31.rows).toHaveLength(31);
    const by32 = inAndOutRows(run('2026-11-02', 32), { kind: 'range', first: '2026-11-02', last: '2026-12-03' }, now);
    expect(by32.unit).toBe('week');
    // 2 Nov is a Monday: 32 days are four whole weeks and four days of a fifth.
    expect(by32.rows.map((r) => r.first)).toEqual(['2026-11-02', '2026-11-09', '2026-11-16', '2026-11-23', '2026-11-30']);
    expect(by32.rows.map((r) => r.cameIn)).toEqual([7, 7, 7, 7, 4]);
    expect(by32.rows[0]).toMatchObject({ label: '2 Nov', words: 'Week of 2 Nov' });
  });

  it('names a week that starts before the period by its Monday and counts only the days inside', () => {
    // From a Wednesday, 40 days: 2 Dec to 10 Jan.
    const { unit, rows } = inAndOutRows(run('2026-12-02', 40), { kind: 'range', first: '2026-12-02', last: '2027-01-10' }, now);
    expect(unit).toBe('week');
    expect(rows[0]).toMatchObject({ first: '2026-11-30', words: 'Week of 30 Nov', cameIn: 5 });
    expect(rows[rows.length - 1].first).toBe('2027-01-04');
    expect(rows.reduce((sum, r) => sum + r.cameIn, 0)).toBe(40);
  });

  it('says the year of a week that is not this one', () => {
    const { rows } = inAndOutRows(run('2027-01-04', 40), { kind: 'range', first: '2027-01-04', last: '2027-02-12' }, now);
    expect(rows[0].words).toBe('Week of 4 Jan 2027');
  });

  it('reads a day the report has no row for as nothing', () => {
    expect(inAndOutRows([], week, now).rows).toHaveLength(7);
  });
});

describe('inAndOutChart', () => {
  it('places a known week: the baseline, the heights and the pairs, came in on the left', () => {
    const chart = inAndOutChart(known, week, 700, now);
    expect(chart.name).toBe('In and out, by day');
    expect(chart.empty).toBe(false);
    expect(chart.baseline).toBe(TOP + PLOT_HEIGHT);
    // The largest is 3, so the ticks run 0 to 3 and the tallest bar fills the plot.
    expect(chart.ticks.map((t) => t.value)).toEqual([0, 1, 2, 3]);
    expect(chart.ticks[3].y).toBe(TOP);
    expect(chart.pitch).toBe(100);
    expect(chart.plotWidth).toBe(700);

    const [monday, tuesday] = chart.buckets;
    expect(monday.inBar.height).toBe(PLOT_HEIGHT);
    expect(monday.inBar.y).toBe(TOP);
    expect(monday.outBar.height).toBe(0);
    expect(tuesday.inBar.height).toBeCloseTo(PLOT_HEIGHT / 3);
    expect(tuesday.outBar.height).toBe(PLOT_HEIGHT);
    expect(tuesday.inBar.y + tuesday.inBar.height).toBe(chart.baseline);

    expect(chart.barWidth).toBe(MOST_BAR);
    expect(monday.inBar.x).toBeLessThan(monday.outBar.x);
    expect(monday.outBar.x - (monday.inBar.x + monday.inBar.width)).toBe(GAP);
    // The pair is in the middle of its day's room.
    const middle = (monday.inBar.x + monday.outBar.x + monday.outBar.width) / 2;
    expect(middle).toBeCloseTo(50);
    expect(tuesday.slot).toEqual({ x: 100, width: 100 });
    expect(tuesday.inBar.x).toBeCloseTo(monday.inBar.x + 100);
  });

  it('draws something thin for a single ask among many', () => {
    const chart = inAndOutChart([row('2026-11-30', 1), row('2026-12-01', 400)], week, 700, now);
    expect(chart.buckets[0].inBar.height).toBeGreaterThanOrEqual(2);
  });

  it('says every pair in words', () => {
    expect(inAndOutChart(known, week, 700, now).buckets[1].say).toBe('Tue 1 Dec: 1 came in, 3 went out');
  });

  it('names its colours in a legend in words, came in first', () => {
    expect(inAndOutChart(known, week, 700, now).legend).toEqual([
      { label: 'Came in', side: 'came-in' },
      { label: 'Went out', side: 'went-out' },
    ]);
  });

  it('sums up by day: totals, days, the busiest', () => {
    expect(inAndOutChart(known, week, 700, now).sentence).toBe('4 came in and 3 went out over 7 days. The busiest day was Tue 1 Dec, with 1 in and 3 out.');
  });

  it('gives a tie to the earliest day, and says one day in the singular', () => {
    const tie = inAndOutChart([row('2026-11-30', 2), row('2026-12-02', 1, 1)], week, 700, now);
    expect(tie.sentence).toContain('The busiest day was Mon 30 Nov, with 2 in and 0 out.');
    const one = inAndOutChart([row('2026-11-30', 1)], { kind: 'range', first: '2026-11-30', last: '2026-11-30' }, 300, now);
    expect(one.sentence).toBe('1 came in and 0 went out over 1 day. The busiest day was Mon 30 Nov, with 1 in and 0 out.');
  });

  it('says week for day when it draws by week, and names itself so', () => {
    const chart = inAndOutChart(run('2026-11-02', 40), { kind: 'range', first: '2026-11-02', last: '2026-12-11' }, 700, now);
    expect(chart.unit).toBe('week');
    expect(chart.name).toBe('In and out, by week');
    expect(chart.sentence).toBe('40 came in and 40 went out over 6 weeks. The busiest week was Week of 2 Nov, with 7 in and 7 out.');
  });

  it('is empty where nothing came in or went out', () => {
    const chart = inAndOutChart([row('2026-11-30'), row('2026-12-01')], week, 700, now);
    expect(chart.empty).toBe(true);
    expect(chart.sentence).toBe('Nothing came in or went out in this period.');
  });

  it('narrows the bars to fit 390px, down to the width of a day name, then scrolls', () => {
    // A phone at 390px: the card's inner width less its padding and the axis.
    const seven = inAndOutChart(known, week, 300, now);
    expect(seven.pitch).toBeCloseTo(300 / 7);
    expect(seven.plotWidth).toBeCloseTo(300);
    expect(seven.barWidth).toBeLessThan(MOST_BAR);

    const month = inAndOutChart(run('2026-11-02', 31), { kind: 'range', first: '2026-11-02', last: '2026-12-02' }, 300, now);
    expect(month.pitch).toBe(LEAST_PITCH);
    expect(month.plotWidth).toBe(31 * LEAST_PITCH);
    expect(month.plotWidth).toBeGreaterThan(300);
    expect(month.barWidth).toBeGreaterThan(0);
  });

  it('shows every number where a bar has room for the widest, and only the pointed one otherwise', () => {
    expect(inAndOutChart(known, week, 300, now).showNumbers).toBe(true);
    expect(inAndOutChart(known, week, 1100, now).showNumbers).toBe(true);
    const big = [row('2026-11-30', 120), row('2026-12-01', 3)];
    expect(inAndOutChart(big, week, 300, now).showNumbers).toBe(false);
    expect(inAndOutChart(big, week, 1100, now).showNumbers).toBe(true);
  });

  it('is taller than its plot, for the numbers above and the names under', () => {
    expect(HEIGHT).toBeGreaterThan(TOP + PLOT_HEIGHT);
  });
});
