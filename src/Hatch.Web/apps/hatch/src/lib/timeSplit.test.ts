import { describe, expect, it } from 'vitest';
import type { TimeSplitReason, TimeSplitRow, TimeSplitTicket } from '../types';
import {
  barSegments,
  emptyWords,
  hoursWords,
  isEmpty,
  longestFirst,
  REASONS,
  reasonWords,
  resolveMeasure,
  resolveType,
  rowValues,
  segmentLines,
  shareWords,
  spanWords,
  ticketSegmentLines,
  ticketValues,
  topReason,
  withMeasure,
  withTicket,
  withType,
} from './timeSplit';

/** A ticket that took `hours`. Its seconds add to them: what `seconds` leaves
    over waited for a runner. */
const ticket = (key: string, hours: number, seconds: Record<string, number> = {}): TimeSplitTicket => {
  const named = Object.values(seconds).reduce((a, b) => a + b, 0);

  return {
    key,
    title: key,
    spanStart: '2026-12-01T00:00:00Z',
    spanEnd: new Date(Date.parse('2026-12-01T00:00:00Z') + hours * 3_600_000).toISOString(),
    seconds: { ...seconds, runner: (seconds.runner ?? 0) + hours * 3600 - named },
  };
};

const row = (reasons: Partial<TimeSplitReason>[], tickets = 1): TimeSplitRow => ({
  projectId: null,
  key: null,
  tickets,
  reasons: REASONS.map((reason, i) => ({ reason, totalHours: 0, share: 0, medianHours: null, ...reasons[i] })),
});

const sum = (xs: number[]) => xs.reduce((a, b) => a + b, 0);

describe('barSegments', () => {
  it('adds up to the width exactly, thirds of 100 included', () => {
    const segments = barSegments([1, 1, 1], 100, 5);
    expect(segments.map((s) => s.width)).toEqual([33.33, 33.33, 33.34]);
    expect(sum(segments.map((s) => s.width))).toBeCloseTo(100, 10);
    expect(segments[2].x + segments[2].width).toBeCloseTo(100, 10);
  });

  it('adds up to the width over awkward values', () => {
    for (const values of [[1, 2, 3, 4, 5, 6, 7], [0.1, 0.2, 0.7], [3, 0, 0, 0, 0, 0, 1]]) {
      const segments = barSegments(values, 137, 1);
      expect(sum(segments.map((s) => s.width))).toBeCloseTo(137, 8);
    }
  });

  it('keeps the order of the reasons whatever the values, each x the sum before it', () => {
    const segments = barSegments([1, 9, 0, 3, 0, 5, 2], 100, 0);
    expect(segments.map((s) => s.reason)).toEqual(['agent', 'person', 'wip', 'train', 'runner']);
    let x = 0;
    for (const s of segments) {
      expect(s.x).toBeCloseTo(x, 8);
      x += s.width;
    }
  });

  it('gives a zero value no segment, and an all-zero bar none at all', () => {
    expect(barSegments([0, 4, 0, 0, 0, 0, 0], 50, 0).map((s) => s.reason)).toEqual(['person']);
    expect(barSegments([0, 0, 0, 0, 0, 0, 0], 50, 0)).toEqual([]);
    expect(barSegments([], 50, 0)).toEqual([]);
  });

  it('labels a segment only where it is wide enough', () => {
    const segments = barSegments([1, 99], 100, 5);
    expect(segments.map((s) => s.label)).toEqual([false, true]);
    expect(barSegments([5, 95], 100, 5)[0].label).toBe(true);
  });
});

describe('the URL choices', () => {
  const params = new URLSearchParams('project=HA&measure=median&type=story&ticket=HA-1');

  it('read the measure and the type', () => {
    expect(resolveMeasure(params)).toBe('median');
    expect(resolveMeasure(new URLSearchParams('measure=bogus'))).toBe('share');
    expect(resolveType(params)).toBe('story');
    expect(resolveType(new URLSearchParams('type=bogus'))).toBeNull();
    expect(resolveType(new URLSearchParams())).toBeNull();
  });

  it('keep every other param and drop the default', () => {
    expect(withMeasure(params, 'share').toString()).toBe('project=HA&type=story&ticket=HA-1');
    expect(withType(params, null).toString()).toBe('project=HA&measure=median&ticket=HA-1');
    expect(withTicket(params, null).toString()).toBe('project=HA&measure=median&type=story');
  });

  it('write a choice, never mutating the input', () => {
    const empty = new URLSearchParams('project=HA');
    expect(withMeasure(empty, 'median').get('measure')).toBe('median');
    expect(withType(empty, 'bug').get('type')).toBe('bug');
    expect(withTicket(empty, 'HA-9').get('ticket')).toBe('HA-9');
    expect(empty.toString()).toBe('project=HA');
  });
});

describe('values', () => {
  it('reads a row by share or by median, a missing median as 0', () => {
    const r = row([{ share: 0.25, medianHours: 2 }, { share: 0.75, medianHours: null }]);
    expect(rowValues(r, 'share')).toEqual([0.25, 0.75, 0, 0, 0, 0, 0]);
    expect(rowValues(r, 'median')).toEqual([2, 0, 0, 0, 0, 0, 0]);
  });

  it('reads a ticket in order, missing as 0', () => {
    expect(ticketValues({ seconds: { runner: 7, agent: 3 } })).toEqual([3, 0, 0, 0, 0, 0, 7]);
  });
});

describe('topReason', () => {
  it('is the reason with most seconds', () => {
    expect(topReason({ seconds: { agent: 1, build: 9 } })).toBe('build');
  });

  it('takes the earlier on a tie', () => {
    expect(topReason({ seconds: { runner: 5, person: 5, agent: 1 } })).toBe('person');
  });
});

describe('longestFirst', () => {
  it('sorts by span then key, leaving the input alone', () => {
    const input = [ticket('B-2', 5), ticket('A-1', 5), ticket('C-3', 9), ticket('D-4', 1)];
    expect(longestFirst(input).map((t) => t.key)).toEqual(['C-3', 'A-1', 'B-2', 'D-4']);
    expect(input.map((t) => t.key)).toEqual(['B-2', 'A-1', 'C-3', 'D-4']);
  });
});

describe('words', () => {
  it('says a share', () => {
    expect(shareWords(0.42)).toBe('42%');
    expect(shareWords(0.004)).toBe('<1%');
    expect(shareWords(0)).toBe('0%');
    expect(shareWords(1)).toBe('100%');
  });

  it('says hours', () => {
    expect(hoursWords(3.5)).toBe('3.5 h');
    expect(hoursWords(0.01)).toBe('<0.1 h');
    expect(hoursWords(0)).toBe('0.0 h');
  });

  it('says a span, the reasons, and the empty state', () => {
    expect(spanWords(ticket('A-1', 26))).toBe('1d 2h');
    expect(reasonWords('wip')).toBe('Held by the WIP limit');
    expect(REASONS.map(reasonWords)).toHaveLength(7);
    expect(emptyWords()).toBe('No ticket finished in this window.');
  });

  it('is empty when the board row counts no ticket', () => {
    expect(isEmpty({ board: row([], 0) })).toBe(true);
    expect(isEmpty({ board: row([], 3) })).toBe(false);
  });
});

describe('segmentLines', () => {
  const r = row([{ totalHours: 12.34, share: 0.5, medianHours: 2.5 }, { totalHours: 1, share: 0.2 }]);

  it('says the reason, the hours in all, the share and the median ticket', () => {
    expect(segmentLines(r, 'agent')).toEqual(['An agent working', '12.3 h in all', '50% of the time', 'Median ticket: 2.5 h']);
  });

  it('leaves the median line out where there is none', () => {
    expect(segmentLines(r, 'person')).toEqual(['Waiting on a person', '1.0 h in all', '20% of the time']);
  });

  it('reads a reason the row lacks as nothing', () => {
    expect(segmentLines({ ...r, reasons: [] }, 'runner')).toEqual(['Waiting for a runner', '0.0 h in all', '0% of the time']);
  });
});

describe('ticketSegmentLines', () => {
  it('says the reason, its hours and its share of the ticket', () => {
    expect(ticketSegmentLines([3600, 10800, 0, 0, 0, 0, 0], 'person')).toEqual(['Waiting on a person', '3.0 h', '75% of the time']);
  });

  it('reads a ticket with no time as 0%', () => {
    expect(ticketSegmentLines([0, 0, 0, 0, 0, 0, 0], 'agent')[2]).toBe('0% of the time');
  });
});
