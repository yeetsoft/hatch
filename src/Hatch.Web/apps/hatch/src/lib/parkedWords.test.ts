import { describe, expect, it } from 'vitest';
import { parkedWords } from './parkedWords';
import type { Parked } from '../types';

const NOW = new Date('2026-12-31T12:00:00Z');
const agoMs = (ms: number) => new Date(NOW.getTime() - ms).toISOString();
const DAY = 86_400_000;
const park = (over: Partial<Parked> = {}): Parked => ({
  pause: 'own',
  from: null,
  since: agoMs(12 * DAY),
  by: 'Cass Nebula',
  ...over,
});
const words = (parked: Parked | null) => parkedWords({ parked, projectKey: 'CAFE' }, NOW);

describe('parkedWords', () => {
  it('is null where the ticket is not parked', () => {
    expect(words(null)).toBeNull();
    expect(parkedWords({ projectKey: 'CAFE' }, NOW)).toBeNull();
  });

  it('says its own pause with the span, who set it, and what brings it back', () => {
    expect(words(park())).toEqual({
      mark: '12d',
      hover: 'Parked 12 days ago by Cass Nebula',
      line: 'Parked 12 days ago by Cass Nebula. Set its priority to bring it back.',
    });
  });

  it('says a ticket above it by key', () => {
    expect(words(park({ pause: 'ancestor', from: 'CAFE-22', by: null }))).toEqual({
      mark: 'with CAFE-22',
      hover: 'Parked with CAFE-22, 12 days ago',
      line: 'Parked with CAFE-22, 12 days ago. Resume CAFE-22 to bring back everything under it, or give this ticket a level of its own to run it alone.',
    });
  });

  it('names no key for a ticket above that the reader may not see', () => {
    const said = words(park({ pause: 'ancestor', from: null, by: null }))!;

    expect(said.mark).toBe('with a ticket above it');
    expect(said.hover).toBe('Parked with a ticket above it, 12 days ago');
    expect(said.line).toBe(
      'Parked with a ticket above it, 12 days ago. Resume that ticket to bring back everything under it, or give this ticket a level of its own to run it alone.',
    );
    expect(JSON.stringify(said)).not.toMatch(/[A-Z]+-\d+/);
  });

  it('says its project, weeks ago', () => {
    expect(words(park({ pause: 'project', by: null, since: agoMs(21 * DAY) }))).toEqual({
      mark: 'with its project',
      hover: 'Parked with project CAFE, 3 weeks ago',
      line: 'Parked with project CAFE, 3 weeks ago. An owner resumes the project.',
    });
  });

  it('appends who set an ancestor or project pause where one is recorded', () => {
    expect(words(park({ pause: 'ancestor', from: 'CAFE-22' }))!.hover).toBe('Parked with CAFE-22, 12 days ago by Cass Nebula');
    expect(words(park({ pause: 'project', since: agoMs(21 * DAY) }))!.hover).toBe(
      'Parked with project CAFE, 3 weeks ago by Cass Nebula',
    );
  });

  it('leaves out "by" where nobody is recorded', () => {
    const said = words(park({ by: null }))!;

    expect(said.hover).toBe('Parked 12 days ago');
    expect(said.line).not.toContain(' by ');
  });

  it('steps the ago phrase: minutes, days, weeks, months', () => {
    const hover = (ms: number) => words(park({ since: agoMs(ms), by: null }))!.hover;
    const mark = (ms: number) => words(park({ since: agoMs(ms), by: null }))!.mark;

    expect(hover(4 * 60_000)).toBe('Parked 4 minutes ago');
    expect(mark(4 * 60_000)).toBe('4m');
    expect(mark(3 * 3_600_000)).toBe('3h');
    expect(hover(14 * DAY)).toBe('Parked 14 days ago');
    expect(hover(15 * DAY)).toBe('Parked 2 weeks ago');
    expect(hover(59 * DAY)).toBe('Parked 8 weeks ago');
    expect(hover(60 * DAY)).toBe('Parked 2 months ago');
    expect(hover(200 * DAY)).toBe('Parked 6 months ago');
    expect(mark(200 * DAY)).toBe('200d');
  });
});
