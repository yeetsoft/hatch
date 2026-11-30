import { describe, expect, it } from 'vitest';
import {
  countWords,
  dayOf,
  dayX,
  DOT_ROOM_PX,
  dotName,
  dotTip,
  drawnRanges,
  finishedWords,
  finishedX,
  inUnits,
  laneAxis,
  laneDots,
  laneMonths,
  laneSentence,
  MONTH_ROOM_PX,
  nowX,
  runBar,
} from './ambitionLanes';
import type { AmbitionProgress, AmbitionReportRow } from '../types';

/* Every instant is written in UTC and read at an offset given by hand, so the
   figures are the same wherever the tests run. `now` is the one exception in
   form only: it is an instant too. */

const NOW = new Date('2026-11-29T12:00:00Z');
const DAY = 86_400_000;

type Delivery = AmbitionProgress['deliveries'][number];

const delivery = (
  day: string,
  count = 1,
  landed: Delivery['landed'] = [],
  names: (string | null)[] = [],
): Delivery => ({
  day,
  count,
  capabilities: Array.from({ length: count }, (_, i) => ({
    id: Number(day.slice(-2)) * 100 + i,
    position: i + 1,
    statement: `Part ${i + 1} of ${day}`,
    name: names[i] ?? null,
  })),
  landed,
});

function row(over: {
  startedAt?: string | null;
  finishedOn?: string | null;
  holds?: number;
  total?: number;
  deliveries?: Delivery[];
  /** The last day of the likely range, and of the one at the period's start. */
  likelyTo?: string | null;
  wasTo?: string | null;
  complete?: boolean;
} = {}): AmbitionReportRow {
  const { startedAt = '2026-11-03T09:00:00Z', finishedOn = null, holds = 7, total = 9, deliveries = [] } = over;
  const figures = (to: string | null = null, reason: string | null = null) => ({
    likely: to === null ? null : { from: `${to}T12:00:00Z`, to: `${to}T12:00:00Z`, basis: 'both' },
    reason,
  });

  return {
    progress: {
      key: 'HA-12',
      title: 'Pay by card',
      startedAt,
      deliveries,
      now: figures(over.likelyTo, over.complete ? 'complete' : null),
      atStart: figures(over.wasTo),
    } as unknown as AmbitionProgress,
    finishedOn,
    capabilities: { total, holds, inFlight: 0, waitsOnPerson: 0, notStarted: total - holds },
  } as AmbitionReportRow;
}

const iso = (at: number) => new Date(at).toISOString();

describe('the axis', () => {
  it('starts a week before the earliest start and ends a week past today', () => {
    const axis = laneAxis(
      [row({ startedAt: '2026-11-03T09:00:00Z' }), row({ startedAt: '2026-10-20T23:00:00Z' })],
      NOW,
      0,
    );

    expect(iso(axis.from)).toBe('2026-10-13T00:00:00.000Z');
    // The seventh day after the 29th is the 6th, and it is drawn whole.
    expect(iso(axis.to)).toBe('2026-12-07T00:00:00.000Z');
  });

  it('cuts both ends at the reader’s midnight', () => {
    // 23:00 UTC on the 20th is the 21st two hours east; noon on the 29th is still the 29th.
    const east = laneAxis([row({ startedAt: '2026-10-20T23:00:00Z' })], NOW, 120);
    expect(iso(east.from)).toBe('2026-10-13T22:00:00.000Z');
    expect(iso(east.to)).toBe('2026-12-06T22:00:00.000Z');

    // 03:00 UTC on the 21st is still the 20th five hours west.
    const west = laneAxis([row({ startedAt: '2026-10-21T03:00:00Z' })], NOW, -300);
    expect(iso(west.from)).toBe('2026-10-13T05:00:00.000Z');
  });

  it('runs from two weeks back where nothing has started', () => {
    for (const rows of [[], [row({ startedAt: null })]]) {
      const axis = laneAxis(rows, NOW, 0);

      expect(iso(axis.from)).toBe('2026-11-15T00:00:00.000Z');
      expect(iso(axis.to)).toBe('2026-12-07T00:00:00.000Z');
    }
  });
});

describe('where the axis ends', () => {
  const end = (...rows: AmbitionReportRow[]) => iso(laneAxis(rows, NOW, 0).to);

  it('is a week past the latest range', () => {
    expect(end(row({ likelyTo: '2027-01-30' }), row({ likelyTo: '2027-01-10' }))).toBe('2027-02-07T00:00:00.000Z');
  });

  it('is a week past an outline that is later than every range', () => {
    expect(end(row({ likelyTo: '2027-01-10', wasTo: '2027-02-11' }))).toBe('2027-02-19T00:00:00.000Z');
    expect(end(row({ wasTo: '2027-02-11' }))).toBe('2027-02-19T00:00:00.000Z');
  });

  it('is never less than a week past today', () => {
    expect(end(row({ likelyTo: '2026-11-29' }))).toBe('2026-12-07T00:00:00.000Z');
  });

  it('takes no account of a finished ambition’s range, or a complete one’s', () => {
    expect(end(row({ likelyTo: '2027-01-30', finishedOn: '2026-11-20' }))).toBe('2026-12-07T00:00:00.000Z');
    expect(end(row({ wasTo: '2027-01-30', complete: true }))).toBe('2026-12-07T00:00:00.000Z');
  });

  it('stops at 26 weeks past today', () => {
    // 30 May 2027 is the 182nd day after 29 November, and it is drawn whole.
    expect(end(row({ likelyTo: '2027-05-22' }))).toBe('2027-05-30T00:00:00.000Z');
    expect(end(row({ likelyTo: '2027-05-30' }))).toBe('2027-05-31T00:00:00.000Z');
    expect(end(row({ likelyTo: '2028-01-01' }))).toBe('2027-05-31T00:00:00.000Z');
  });

  it('is cut at the reader’s midnight', () => {
    expect(iso(laneAxis([row({ likelyTo: '2027-01-30' })], NOW, 780).to)).toBe('2027-02-07T11:00:00.000Z');
  });
});

describe('the ranges a lane draws', () => {
  it('are the likely finish and where it stood', () => {
    const drawn = drawnRanges(row({ likelyTo: '2027-01-10', wasTo: '2027-02-11' }));

    expect([drawn.likely?.to, drawn.was?.to]).toEqual(['2027-01-10T12:00:00Z', '2027-02-11T12:00:00Z']);
  });

  it('are none for a finished ambition or a complete one', () => {
    for (const over of [{ finishedOn: '2026-11-20' }, { complete: true }]) {
      expect(drawnRanges(row({ ...over, likelyTo: '2027-01-10', wasTo: '2027-02-11' }))).toEqual({
        likely: null,
        was: null,
      });
    }
  });
});

describe('a mark’s place on the lane', () => {
  // Twenty days, 10 to 30 November, so a day is five units.
  const axis = { from: Date.parse('2026-11-10T00:00:00Z'), to: Date.parse('2026-11-30T00:00:00Z') };

  it('is the middle of its day', () => {
    expect(dayX(axis, '2026-11-10', NOW, 0)).toBeCloseTo(2.5);
    expect(dayX(axis, '2026-11-20', NOW, 0)).toBeCloseTo(52.5);
  });

  it('is the middle of the reader’s day', () => {
    // Six hours east, the 20th begins at 18:00 UTC on the 19th and its middle is 06:00 UTC.
    expect(dayX(axis, '2026-11-20', NOW, 360)).toBeCloseTo(51.25);
  });

  it('is never past now, so today’s dot is not to the right of today’s line', () => {
    const early = new Date('2026-11-29T02:00:00Z');

    expect(dayX(axis, '2026-11-29', early, 0)).toBeCloseTo(nowX(axis, early));
  });

  it('stops at the left edge for a day before the axis', () => {
    expect(dayX(axis, '2026-10-01', NOW, 0)).toBe(0);
  });

  it('puts today’s line at now', () => {
    expect(nowX(axis, NOW)).toBeCloseTo(97.5);
  });

  it('names the reader’s day', () => {
    expect(dayOf(Date.parse('2026-11-29T23:30:00Z'), 60)).toBe('2026-11-30');
    expect(dayOf(Date.parse('2026-11-29T00:30:00Z'), -60)).toBe('2026-11-28');
  });
});

describe('the months', () => {
  const axis = (from: string, to: string) => ({ from: Date.parse(from), to: Date.parse(to) });
  const labels = (marks: { label: string }[]) => marks.map((m) => m.label);

  it('cuts each month at the reader’s offset', () => {
    // Ten hours east, 1 December begins at 14:00 UTC on 30 November.
    const scale = axis('2026-10-31T14:00:00Z', '2026-12-30T14:00:00Z');
    const marks = laneMonths(scale, 600, 5);

    expect(labels(marks)).toEqual(['Nov', 'Dec']);
    expect(marks[0].x).toBe(0);
    // Thirty of the sixty days.
    expect(marks[1].x).toBeCloseTo(50);
  });

  it('names the month the axis opens in at the left edge', () => {
    const marks = laneMonths(axis('2026-11-03T00:00:00Z', '2026-12-13T00:00:00Z'), 0, 10);

    expect(labels(marks)).toEqual(['Nov', 'Dec']);
    expect(marks[0].x).toBe(0);
    expect(marks[1].x).toBeCloseTo(70);
  });

  it('names a month where no 1st falls inside the axis', () => {
    expect(laneMonths(axis('2026-11-03T00:00:00Z', '2026-11-25T00:00:00Z'), 0, 10)).toEqual([
      { x: 0, label: 'Nov' },
    ]);
  });

  it('leaves the opening month unnamed where the next one is too close', () => {
    expect(labels(laneMonths(axis('2026-11-28T00:00:00Z', '2026-12-28T00:00:00Z'), 0, 20))).toEqual(['Dec']);
  });

  it('leaves a 1st at the right edge unnamed rather than running off it', () => {
    expect(labels(laneMonths(axis('2026-11-03T00:00:00Z', '2026-12-03T00:00:00Z'), 0, 20))).toEqual(['Nov']);
  });

  it('says the year on the first name and on January where the axis crosses one', () => {
    expect(labels(laneMonths(axis('2026-11-01T00:00:00Z', '2027-03-01T00:00:00Z'), 0, 5))).toEqual([
      'Nov 2026',
      'Dec',
      'Jan 2027',
      'Feb',
    ]);
  });

  it('thins the names until they have room, keeping the same months', () => {
    const scale = axis('2026-02-10T00:00:00Z', '2027-02-10T00:00:00Z');
    // A phone's lane: about two months between names.
    const marks = laneMonths(scale, 0, inUnits(MONTH_ROOM_PX, 300));

    expect(labels(marks)).toEqual(['Apr 2026', 'Jul', 'Oct', 'Jan 2027']);
    for (let i = 1; i < marks.length; i++) {
      expect(marks[i].x - marks[i - 1].x).toBeGreaterThanOrEqual(inUnits(MONTH_ROOM_PX, 300));
    }
  });
});

describe('which dots merge', () => {
  // A hundred days, so a day is one unit.
  const axis = { from: Date.parse('2026-08-22T00:00:00Z'), to: Date.parse('2026-08-22T00:00:00Z') + 100 * DAY };
  const dots = (deliveries: Delivery[], minGap = 3) => laneDots(deliveries, axis, NOW, 0, minGap);
  const days = (found: ReturnType<typeof dots>) => found.map((d) => d.days.map((day) => day.day));

  it('leaves days far enough apart as they are', () => {
    const found = dots([delivery('2026-09-01'), delivery('2026-09-04', 2)]);

    expect(days(found)).toEqual([['2026-09-01'], ['2026-09-04']]);
    expect(found.map((d) => d.count)).toEqual([1, 2]);
  });

  it('draws two that would overlap as one, halfway between them, holding the sum', () => {
    const found = dots([delivery('2026-09-01', 2), delivery('2026-09-03', 3)]);

    expect(days(found)).toEqual([['2026-09-01', '2026-09-03']]);
    expect(found[0].count).toBe(5);
    expect(found[0].x).toBeCloseTo(11.5);
  });

  it('lists a merged dot’s days first first, whatever order they came in', () => {
    expect(days(dots([delivery('2026-09-03'), delivery('2026-09-01')]))).toEqual([['2026-09-01', '2026-09-03']]);
  });

  it('merges a chain of three that all crowd one place', () => {
    const found = dots([delivery('2026-09-01'), delivery('2026-09-02'), delivery('2026-09-03')]);

    expect(days(found)).toEqual([['2026-09-01', '2026-09-02', '2026-09-03']]);
    expect(found[0].count).toBe(3);
  });

  it('merges again where a merged dot lands on the one before it', () => {
    // 1 and 5 are clear of each other; 5 and 7 merge at 6, which is then within 5.5 of 1.
    const found = dots([delivery('2026-09-01'), delivery('2026-09-07'), delivery('2026-09-09')], 7.5);

    expect(days(found)).toEqual([['2026-09-01', '2026-09-07', '2026-09-09']]);
  });

  it('does not run a long row of days into one dot, and no two drawn dots overlap', () => {
    const month = Array.from({ length: 20 }, (_, i) => delivery(`2026-09-${String(i + 1).padStart(2, '0')}`));
    const found = dots(month);

    expect(found.length).toBeGreaterThan(3);
    expect(found.reduce((sum, d) => sum + d.count, 0)).toBe(20);
    for (let i = 1; i < found.length; i++) expect(found[i].x - found[i - 1].x).toBeGreaterThanOrEqual(3);
  });

  it('merges more on a narrow lane than on a wide one', () => {
    const pair = [delivery('2026-09-01'), delivery('2026-09-07')];

    // Six units apart: 38px on a 640px lane, 18px on a 300px one, and a dot wants 26px.
    expect(dots(pair, inUnits(DOT_ROOM_PX, 640))).toHaveLength(2);
    expect(dots(pair, inUnits(DOT_ROOM_PX, 300))).toHaveLength(1);
  });

  it('draws nothing for no delivery', () => {
    expect(dots([])).toEqual([]);
  });
});

describe('the run so far', () => {
  const axis = laneAxis([row()], NOW, 0);

  it('runs from the start to now, and says how long', () => {
    const bar = runBar(row(), axis, NOW, 0)!;

    expect(bar.words).toBe('Started 3 Nov, 26 days so far');
    expect(bar.x + bar.width).toBeCloseTo(nowX(axis, NOW));
    expect(bar.x).toBeGreaterThan(0);
  });

  it('says one day, and today', () => {
    expect(runBar(row({ startedAt: '2026-11-28T09:00:00Z' }), axis, NOW, 0)!.words).toBe(
      'Started 28 Nov, 1 day so far',
    );
    expect(runBar(row({ startedAt: '2026-11-29T09:00:00Z' }), axis, NOW, 0)!.words).toBe('Started 29 Nov, today');
  });

  it('ends on the day it finished', () => {
    const finished = row({ finishedOn: '2026-11-20' });
    const bar = runBar(finished, axis, NOW, 0)!;

    expect(bar.words).toBe('Started 3 Nov, finished 20 Nov, 17 days');
    expect(bar.x + bar.width).toBeCloseTo(dayX(axis, '2026-11-20', NOW, 0));
    expect(finishedWords(finished, NOW, 0)).toBe('Finished 20 Nov');
    expect(finishedWords(row(), NOW, 0)).toBeNull();
  });

  it('is never narrower than nothing', () => {
    const sameDay = row({ startedAt: '2026-11-20T23:00:00Z', finishedOn: '2026-11-20' });

    expect(runBar(sameDay, axis, NOW, 0)!.width).toBe(0);
  });

  it('says the year of a day in another one', () => {
    expect(runBar(row({ startedAt: '2025-12-30T09:00:00Z' }), axis, NOW, 0)!.words).toBe(
      'Started 30 Dec 2025, 334 days so far',
    );
  });

  it('is nothing for an ambition with no start', () => {
    expect(runBar(row({ startedAt: null }), axis, NOW, 0)).toBeNull();
  });
});

describe('where the finishing day is written', () => {
  it('is after the bar where there is room before today', () => {
    expect(finishedX(40, 90, 20)).toBe(40);
    expect(finishedX(70, 90, 20)).toBe(70);
  });

  it('is after today’s line where it would run across it', () => {
    expect(finishedX(80, 90, 20)).toBe(90);
    expect(finishedX(90, 90, 20)).toBe(90);
  });
});

describe('the count beside the bar', () => {
  it('reads delivered for the client and hold for the team', () => {
    expect(countWords(row(), 'client')).toBe('7 of 9 delivered');
    expect(countWords(row(), 'team')).toBe('7 of 9 hold');
    expect(countWords(row({ holds: 1 }), 'team')).toBe('1 of 9 holds');
  });
});

describe('a lane as a sentence', () => {
  const two = row({ deliveries: [delivery('2026-11-10'), delivery('2026-11-20')] });

  it('says the title, the count, the start and how many days delivered', () => {
    expect(laneSentence(two, 'client', NOW, 0)).toBe(
      'Pay by card. 7 of 9 capabilities delivered. Started 3 Nov. Capabilities were delivered on 2 days.',
    );
    expect(laneSentence(two, 'team', NOW, 0)).toBe(
      'Pay by card (HA-12). 7 of 9 capabilities hold. Started 3 Nov. Capabilities were delivered on 2 days.',
    );
  });

  it('says the day it finished', () => {
    expect(laneSentence(row({ finishedOn: '2026-11-20', deliveries: [delivery('2026-11-20')] }), 'client', NOW, 0)).toBe(
      'Pay by card. 7 of 9 capabilities delivered. Started 3 Nov, finished 20 Nov. Capabilities were delivered on 1 day.',
    );
  });

  it('says so where there is no start and nothing delivered', () => {
    expect(laneSentence(row({ startedAt: null, holds: 0, total: 1 }), 'client', NOW, 0)).toBe(
      'Pay by card. 0 of 1 capability delivered. No start is recorded. Capabilities were delivered on 0 days.',
    );
  });
});

describe('a dot’s words', () => {
  const axis = laneAxis([row()], NOW, 0);
  const landed = [{ key: 'HA-40', title: 'Take a card' }];
  const [one] = laneDots([delivery('2026-11-10', 2, landed)], axis, NOW, 0, 1);
  const [merged] = laneDots([delivery('2026-11-10', 2, landed), delivery('2026-11-12')], axis, NOW, 0, 50);

  it('names the dot by its count and its day or days', () => {
    expect(dotName(one, NOW, 0)).toBe('2 capabilities delivered on 10 Nov');
    expect(dotName(merged, NOW, 0)).toBe('3 capabilities delivered on 2 days, 10 Nov to 12 Nov');
    expect(dotName(laneDots([delivery('2026-11-10')], axis, NOW, 0, 1)[0], NOW, 0)).toBe(
      '1 capability delivered on 10 Nov',
    );
  });

  it('heads one day with the day, with each statement and each epic by its title', () => {
    expect(dotTip(one, 'client', NOW, 0)).toEqual({
      heading: '10 Nov',
      days: [
        {
          day: '10 Nov',
          capabilities: [
            { id: 1000, name: null, statement: 'Part 1 of 2026-11-10' },
            { id: 1001, name: null, statement: 'Part 2 of 2026-11-10' },
          ],
          landed: [{ id: 'HA-40', title: 'Take a card', key: null }],
        },
      ],
    });
  });

  it('carries a written name beside its statement, and null for a capability with none', () => {
    const [named] = laneDots([delivery('2026-11-10', 2, [], ['Take a card'])], axis, NOW, 0, 1);

    expect(dotTip(named, 'client', NOW, 0).days[0].capabilities).toEqual([
      { id: 1000, name: 'Take a card', statement: 'Part 1 of 2026-11-10' },
      { id: 1001, name: null, statement: 'Part 2 of 2026-11-10' },
    ]);
  });

  it('lists the same capabilities, named, to the client and to the team', () => {
    const [named] = laneDots([delivery('2026-11-10', 2, [{ key: 'HA-40', title: 'Take a card' }], ['Take a card'])], axis, NOW, 0, 1);

    expect(dotTip(named, 'team', NOW, 0).days[0].capabilities).toEqual(dotTip(named, 'client', NOW, 0).days[0].capabilities);
  });

  it('shows an epic’s key to the team and never to the client', () => {
    expect(dotTip(one, 'team', NOW, 0).days[0].landed[0].key).toBe('HA-40');
    expect(dotTip(one, 'client', NOW, 0).days[0].landed[0].key).toBeNull();
  });

  it('lists each day of a merged dot', () => {
    const tip = dotTip(merged, 'client', NOW, 0);

    expect(tip.heading).toBe('3 delivered on 2 days');
    expect(tip.days.map((d) => d.day)).toEqual(['10 Nov', '12 Nov']);
  });
});
