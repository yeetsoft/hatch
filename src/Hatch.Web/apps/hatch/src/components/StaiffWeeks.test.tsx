import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import type { WaitWeek } from '../types';
import { StaiffWeeksBody } from './StaiffWeeks';

const week = (from: string, over: Partial<WaitWeek> = {}): WaitWeek => ({
  from,
  to: new Date(Date.parse(from) + 7 * 86_400_000).toISOString(),
  finished: true,
  personHours: 0,
  tickets: 0,
  waited: 0,
  share: 0,
  firstPass: false,
  ...over,
});

const html = (weeks: WaitWeek[]): string =>
  renderToStaticMarkup(<StaiffWeeksBody weeks={weeks} waiting={[]} now={new Date('2026-01-21T00:00:00Z')} />);

describe('StaiffWeeksBody', () => {
  const weeks = [
    week('2026-01-05T00:00:00Z', { personHours: 20, tickets: 4, waited: 2, share: 0.5, firstPass: true }),
    week('2026-01-12T00:00:00Z'),
    week('2026-01-19T00:00:00Z', { finished: false, personHours: 5, tickets: 1, waited: 1, share: 0.25 }),
  ];

  it('draws a row a week, oldest first, with its figures', () => {
    const out = html(weeks);
    expect(out.indexOf('5 Jan')).toBeLessThan(out.indexOf('12 Jan'));
    expect(out.indexOf('12 Jan')).toBeLessThan(out.indexOf('19 Jan'));
    expect(out).toContain('20 h');
    expect(out).toContain('50%');
    expect(out).toContain('width:100%');
    expect(out).toContain('width:25%');
  });

  it('shows zero for a week with nothing finished', () => {
    const out = html([week('2026-01-12T00:00:00Z')]);
    expect(out).toContain('0 h');
    expect(out).toContain('0%');
    expect(out).toContain('width:0%');
  });

  it('draws only the week that is not over as unfinished, and says so far', () => {
    const out = html(weeks);
    expect(out.match(/hatch-staiff-week-fill-open/g)).toHaveLength(1);
    expect(out.match(/>so far</g)).toHaveLength(1);
    expect(out.indexOf('>so far<')).toBeGreaterThan(out.indexOf('19 Jan'));
  });

  it('marks the week of the first pass in words', () => {
    const out = html(weeks);
    expect(out.match(/>First pass</g)).toHaveLength(1);
    expect(out.indexOf('>First pass<')).toBeLessThan(out.indexOf('12 Jan'));
  });
});
