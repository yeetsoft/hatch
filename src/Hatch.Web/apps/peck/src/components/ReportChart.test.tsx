import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import { GAP } from '../lib/reportChart';
import { addDays, type Period } from '../lib/reportPeriod';
import { ReportChart } from './ReportChart';

const now = new Date(2026, 11, 7, 12);
const week: Period = { kind: 'week', first: '2026-11-30' };
const row = (day: string, cameIn = 0, done = 0, dropped = 0) => ({ day, cameIn, done, dropped });
const known = [row('2026-11-30', 3), row('2026-12-01', 1, 2, 1)];

const draw = (days = known, period: Period = week) => renderToStaticMarkup(<ReportChart days={days} period={period} now={now} />);
const words = (markup: string) => markup.replace(/<[^>]+>/g, ' ').replace(/\s+/g, ' ');

describe('ReportChart', () => {
  it('is one group with a name and the sentence that sums it up, tied to it', () => {
    const markup = draw();
    expect(markup).toMatch(/role="group" aria-label="In and out, by day" aria-describedby="([^"]+)"/);
    const id = /aria-describedby="([^"]+)"/.exec(markup)?.[1];
    expect(markup).toContain(`id="${id}"`);
    expect(words(markup)).toContain('4 came in and 3 went out over 7 days. The busiest day was Tue 1 Dec, with 1 in and 3 out.');
  });

  it('draws a pair a day, each a picture with its words, and one tab stop among them', () => {
    const markup = draw();
    expect(markup.match(/role="img"/g)).toHaveLength(7);
    expect(markup).toContain('aria-label="Mon 30 Nov: 3 came in, 0 went out"');
    expect(markup).toContain('aria-label="Tue 1 Dec: 1 came in, 3 went out"');
    expect(markup.match(/tabindex="0"/g)).toHaveLength(1);
    expect(markup.match(/tabindex="-1"/g)).toHaveLength(6);
  });

  it('puts came in at the left of each pair, and names each day under it', () => {
    const markup = draw();
    expect(markup.indexOf('peck-chart-bar--came-in')).toBeLessThan(markup.indexOf('peck-chart-bar--went-out'));
    expect(words(markup)).toContain('Mon 30');
    expect(words(markup)).toContain('Tue 1');
  });

  it('puts a number above each bar where they have the room', () => {
    const markup = draw();
    expect(markup.match(/class="peck-chart-number peck-chart-number--came-in"/g)).toHaveLength(7);
    expect(markup.match(/class="peck-chart-number peck-chart-number--went-out"/g)).toHaveLength(7);
  });

  it('keeps the numbers back where the bars are too narrow, to be shown by pointing', () => {
    const days = Array.from({ length: 31 }, (_, at) => row(addDays('2026-11-02', at), at === 0 ? 1234 : 0));
    const markup = draw(days, { kind: 'range', first: '2026-11-02', last: '2026-12-02' });
    expect(markup).not.toContain('peck-chart-number');
  });

  it('names each colour in a legend, in words', () => {
    const markup = draw();
    expect(markup).toContain('peck-chart-key peck-chart-key--came-in');
    expect(markup).toContain('peck-chart-key peck-chart-key--went-out');
    expect(words(markup)).toContain('Came in Went out');
  });

  it('has a count axis of whole numbers that a screen reader skips', () => {
    const markup = draw();
    expect(markup).toMatch(/<svg class="peck-chart-axis"[^>]*aria-hidden="true"/);
    expect(words(markup)).toContain('0 1 2 3');
  });

  it('draws by week, named by its Monday, past 31 days', () => {
    const days = Array.from({ length: 40 }, (_, at) => row(addDays('2026-11-02', at), 1, 1));
    const markup = draw(days, { kind: 'range', first: '2026-11-02', last: '2026-12-11' });
    expect(markup).toContain('aria-label="In and out, by week"');
    expect(markup).toContain('aria-label="Week of 2 Nov: 7 came in, 7 went out"');
    expect(markup.match(/role="img"/g)).toHaveLength(6);
  });

  it('puts the legend, the order, the numbers and a gap in the markup both looks share', () => {
    const markup = draw();
    expect(words(markup)).toContain('Came in Went out');
    expect(markup.indexOf('peck-chart-bar--came-in')).toBeLessThan(markup.indexOf('peck-chart-bar--went-out'));
    expect(markup).toContain('peck-chart-number');
    expect(GAP).toBeGreaterThan(0);
    const [first, second] = [...markup.matchAll(/<rect class="peck-chart-bar[^"]*" x="([\d.]+)" y="[\d.]+" width="([\d.]+)"/g)];
    expect(Number(second[1]) - (Number(first[1]) + Number(first[2]))).toBeCloseTo(GAP);
  });

  it('says nothing came in or went out, with no axis and no svg', () => {
    const markup = draw([]);
    expect(words(markup)).toContain('Nothing came in or went out in this period.');
    expect(markup).not.toContain('<svg');
    expect(markup).not.toContain('role="group"');
  });
});

