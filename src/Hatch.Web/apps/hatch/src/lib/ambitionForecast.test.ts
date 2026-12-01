import { describe, expect, it } from 'vitest';
import {
  forecastChip,
  forecastLine,
  forecastSentence,
  isCut,
  laneForecast,
  phoneLine,
  progressChip,
  progressHeader,
} from './ambitionForecast';
import { laneAxis, nowX } from './ambitionLanes';
import { xOf } from './timeline';
import type { AmbitionProgress, AmbitionProgressNow, AmbitionReportRow } from '../types';

/* Every instant is written in UTC and read at an offset given by hand, so the
   figures are the same wherever the tests run. */

const NOW = new Date('2026-11-29T12:00:00Z');

type Likely = NonNullable<AmbitionProgressNow['likely']>;
type Moved = NonNullable<AmbitionProgress['moved']>;

const range = (from: string, to: string = from, basis: Likely['basis'] = 'both'): Likely => ({
  from: `${from}T12:00:00Z`,
  to: `${to}T12:00:00Z`,
  basis,
});

const figures = (likely: Likely | null, over: Partial<AmbitionProgressNow> = {}): AmbitionProgressNow => ({
  scope: 9,
  delivered: 7,
  remaining: 2,
  paceSinceStart: null,
  paceRecent: 0,
  likely,
  reason: likely ? null : 'too-early',
  needs: likely ? null : 2,
  ...over,
});

function row(
  over: {
    likely?: Likely | null;
    now?: Partial<AmbitionProgressNow>;
    was?: Likely | null;
    moved?: Moved | null;
    reason?: string | null;
    finishedOn?: string | null;
    from?: string;
  } = {},
): AmbitionReportRow {
  const { likely = range('2027-01-25', '2027-01-30'), was = null, finishedOn = null, reason = null } = over;
  const now = figures(likely, over.now);
  const moved = over.moved !== undefined ? over.moved : now.likely ? { kind: 'first' as const, days: 0 } : null;

  return {
    progress: {
      key: 'HA-12',
      title: 'Pay by card',
      startedAt: '2026-10-01T09:00:00Z',
      from: over.from ?? '2026-11-16T00:00:00Z',
      deliveries: [],
      now,
      atStart: figures(was),
      moved,
    } as unknown as AmbitionProgress,
    finishedOn,
    reason,
    capabilities: { total: 17, holds: 5, inFlight: 0, waitsOnPerson: 0, notStarted: 12 },
  } as AmbitionReportRow;
}

const complete = row({ likely: null, now: { reason: 'complete', needs: null } });
const tooEarly = row({ likely: null });
const noPace = row({ likely: null, now: { reason: 'no-pace', needs: null } });
const finished = row({ finishedOn: '2026-11-20' });

/** A lane's marks on the axis its own row asks for, with a capsule 2 units wide. */
function drawn(of: AmbitionReportRow, min = 2, now = NOW) {
  const scale = laneAxis([of], now, 0);

  return { scale, today: nowX(scale, now), ...laneForecast(of, 'client', scale, now, 0, min) };
}

describe('the chip', () => {
  const chip = (moved: Moved) => forecastChip(row({ moved }));

  it('says complete, and too early where there is no range, whatever the reason', () => {
    expect(forecastChip(complete)).toEqual({ words: 'Complete', tone: 'holds' });
    expect(forecastChip(tooEarly)).toEqual({ words: 'Too early to say', tone: 'not-started' });
    expect(forecastChip(noPace)).toEqual({ words: 'Too early to say', tone: 'not-started' });
  });

  it('says how the range moved, in days without a sign', () => {
    expect(chip({ kind: 'first', days: 0 })).toEqual({ words: 'First forecast', tone: 'in-flight' });
    expect(chip({ kind: 'steady', days: 2 })).toEqual({ words: 'Steady', tone: 'in-flight' });
    expect(chip({ kind: 'sooner', days: -12 })).toEqual({ words: '12 days sooner', tone: 'holds' });
    expect(chip({ kind: 'later', days: 10 })).toEqual({ words: '10 days later', tone: 'waiting' });
    expect(chip({ kind: 'later', days: 1 })?.words).toBe('1 day later');
  });

  it('is none for an ambition that has finished', () => {
    expect(forecastChip(finished)).toBeNull();
  });
});

describe('the dates', () => {
  const line = (from: string, to?: string) => forecastLine(row({ likely: range(from, to) }), 'client', NOW, 0);

  it('says one day once', () => {
    expect(line('2026-12-30')).toBe('Likely 30 Dec');
  });

  it('says a shared month once', () => {
    expect(line('2026-12-25', '2026-12-30')).toBe('Likely 25 – 30 Dec');
  });

  it('says both ends in full across months', () => {
    expect(line('2026-11-30', '2026-12-05')).toBe('Likely 30 Nov – 5 Dec');
  });

  it('says the year only where it is not today’s', () => {
    expect(line('2027-01-25', '2027-01-30')).toBe('Likely 25 – 30 Jan 2027');
    expect(line('2026-12-28', '2027-01-04')).toBe('Likely 28 Dec – 4 Jan 2027');
  });

  /* The cases AmbitionReportSummaryTests pins for AmbitionReport.ShortRange (HA-2913), which a progress
     report message uses for the likely range. */
  it.each([
    ['2027-01-25', '2027-01-30', '25 – 30 Jan 2027'],
    ['2026-12-28', '2027-01-04', '28 Dec – 4 Jan 2027'],
    ['2027-04-09', '2027-05-05', '9 Apr 2027 – 5 May 2027'],
    ['2025-01-25', '2026-01-30', '25 Jan 2025 – 30 Jan'],
    ['2026-12-30', '2026-12-30', '30 Dec'],
  ])('says %s to %s as %s', (from, to, expected) => {
    expect(line(from, to)).toBe(`Likely ${expected}`);
  });

  it('cuts the instants into days at the reader’s offset', () => {
    const of = row({ likely: { from: '2026-12-25T23:00:00Z', to: '2026-12-30T01:00:00Z', basis: 'both' } });

    expect(forecastLine(of, 'client', NOW, 0)).toBe('Likely 25 – 30 Dec');
    expect(forecastLine(of, 'client', NOW, 120)).toBe('Likely 26 – 30 Dec');
    expect(forecastLine(of, 'client', NOW, -120)).toBe('Likely 25 – 29 Dec');
  });
});

describe('the line under the chip', () => {
  it('says every capability is in, in each reader’s words', () => {
    expect(forecastLine(complete, 'client', NOW, 0)).toBe('Every capability delivered');
    expect(forecastLine(complete, 'team', NOW, 0)).toBe('Every capability holds');
  });

  it('is none with no range, and none for a finished ambition', () => {
    expect(forecastLine(tooEarly, 'client', NOW, 0)).toBeNull();
    expect(forecastLine(noPace, 'client', NOW, 0)).toBeNull();
    expect(forecastLine(finished, 'client', NOW, 0)).toBeNull();
  });
});

describe('the line under a phone’s lane', () => {
  const april = row({ likely: range('2026-04-09', '2026-05-05') });

  it('adds the range to the count', () => {
    expect(phoneLine(april, 'client', new Date('2026-03-01T12:00:00Z'), 0)).toBe(
      '5 of 17 delivered · likely 9 Apr – 5 May',
    );
    expect(phoneLine(april, 'team', new Date('2026-03-01T12:00:00Z'), 0)).toBe('5 of 17 hold · likely 9 Apr – 5 May');
  });

  it('is the count alone with no range', () => {
    expect(phoneLine(tooEarly, 'client', NOW, 0)).toBe('5 of 17 delivered');
    expect(phoneLine(noPace, 'team', NOW, 0)).toBe('5 of 17 hold');
  });

  it('says every capability is in, with no count', () => {
    expect(phoneLine(complete, 'client', NOW, 0)).toBe('Every capability delivered');
    expect(phoneLine(complete, 'team', NOW, 0)).toBe('Every capability holds');
  });

  it('keeps the day a finished ambition finished', () => {
    expect(phoneLine(finished, 'client', NOW, 0)).toBe('5 of 17 delivered · Finished 20 Nov');
  });
});

describe('the marks', () => {
  it('draws a dotted line from today to the range, which runs between the middles of its days', () => {
    const { ahead, range: capsule, outline, move, scale, today } = drawn(row());

    expect(capsule).toMatchObject({ cut: false, end: null, dates: '25 – 30 Jan 2027' });
    expect(capsule!.x).toBeCloseTo(xOf(scale, '2027-01-25T12:00:00Z'));
    expect(capsule!.x + capsule!.width).toBeCloseTo(xOf(scale, '2027-01-30T12:00:00Z'));
    expect(ahead).toEqual({ x: today, width: capsule!.x - today, faded: false, words: null, tip: null });
    expect(outline).toBeNull();
    expect(move).toBeNull();
  });

  it('holds a range of one day at its smallest width, about the middle of the day', () => {
    const { range: capsule, scale } = drawn(row({ likely: range('2027-01-25') }), 4);

    expect(capsule!.width).toBeCloseTo(4);
    expect(capsule!.x + 2).toBeCloseTo(xOf(scale, '2027-01-25T12:00:00Z'));
  });

  it('holds a widened range right of today', () => {
    const { range: capsule, today } = drawn(row({ likely: range('2026-11-29') }), 8);

    expect(capsule!.x).toBeCloseTo(today);
    expect(capsule!.width).toBeCloseTo(8);
  });

  it('holds a widened range inside the right edge, and inside what is left past today', () => {
    // A year behind it leaves today close to the right edge.
    const late = row({ likely: range('2026-11-30') });
    late.progress.startedAt = '2025-01-01T00:00:00Z';
    const wide = drawn(late, 1.5);
    expect(wide.range!.x + wide.range!.width).toBeLessThanOrEqual(100);
    expect(wide.range!.x).toBeGreaterThanOrEqual(wide.today);

    const wider = drawn(late, 50);
    expect(wider.range!.x).toBeCloseTo(wider.today);
    expect(wider.range!.x + wider.range!.width).toBeCloseTo(100);
  });

  it('cuts a range past the edge flat there, and says its end date', () => {
    const of = row({ likely: range('2027-04-09', '2027-08-05'), was: range('2027-04-01', '2027-07-01') });
    const { range: capsule, outline, scale } = drawn(of);

    expect(isCut(of.progress.now.likely!, scale)).toBe(true);
    expect(capsule).toMatchObject({ cut: true, end: 'to 5 Aug 2027' });
    expect(capsule!.x + capsule!.width).toBeCloseTo(100);
    expect(outline!.cut).toBe(true);
  });

  it('draws a range wholly past the edge at the edge, at its smallest width', () => {
    const { range: capsule } = drawn(row({ likely: range('2028-04-09', '2028-08-05') }), 3);

    expect(capsule!.x).toBeCloseTo(97);
    expect(capsule!.width).toBeCloseTo(3);
  });

  it('fades the dotted line to the edge where there is no range, and says why', () => {
    const { ahead, range: capsule, today } = drawn(tooEarly);

    expect(ahead).toEqual({
      x: today,
      width: 100 - today,
      faded: true,
      words: 'Too early to say',
      tip: '2 more capabilities must be delivered before there is a forecast',
    });
    expect(capsule).toBeNull();
  });

  it('says one capability, the team’s words, and no pace', () => {
    const tip = (of: AmbitionReportRow, reader: 'client' | 'team') =>
      laneForecast(of, reader, laneAxis([of], NOW, 0), NOW, 0, 2).ahead!.tip;
    const one = row({ likely: null, now: { needs: 1 } });

    expect(tip(one, 'client')).toBe('1 more capability must be delivered before there is a forecast');
    expect(tip(one, 'team')).toBe('1 more capability must hold before there is a forecast');
    expect(tip(tooEarly, 'team')).toBe('2 more capabilities must hold before there is a forecast');
    expect(tip(noPace, 'client')).toBe('Nothing was delivered in the last three weeks');
    expect(tip(noPace, 'team')).toBe('Nothing came to hold in the last three weeks');
  });

  it('draws nothing past today for a complete ambition or a finished one', () => {
    const none = { ahead: null, range: null, outline: null, move: null };

    for (const of of [complete, finished]) {
      of.progress.atStart = figures(range('2027-01-01'));
      expect(drawn(of)).toMatchObject(none);
      of.progress.atStart = figures(null);
    }
  });

  it('outlines where the range stood, with a range now or without one', () => {
    const was = range('2027-02-06', '2027-02-11');

    expect(drawn(row({ was, moved: { kind: 'sooner', days: -12 } })).outline).not.toBeNull();
    expect(drawn(row({ likely: null, was })).outline).not.toBeNull();
    expect(drawn(row({ likely: null, was })).move).toBeNull();
  });

  it('draws no line under a steady range, or under a first forecast', () => {
    const was = range('2027-01-26', '2027-01-31');

    expect(drawn(row({ was, moved: { kind: 'steady', days: 1 } })).outline).not.toBeNull();
    expect(drawn(row({ was, moved: { kind: 'steady', days: 1 } })).move).toBeNull();
    expect(drawn(row()).outline).toBeNull();
    expect(drawn(row()).move).toBeNull();
  });
});

describe('how far it moved', () => {
  const was = range('2027-02-06', '2027-02-11');
  const move = (kind: 'sooner' | 'later', days: number, reason: string | null) =>
    drawn(row({ was, moved: { kind, days }, reason })).move!;
  const why = '2 capabilities were added on 8 January';

  it('points left for sooner, with the arrow before the days', () => {
    expect(move('sooner', -12, null).label).toBe('← 12 days sooner');
    expect(move('sooner', -12, why).label).toBe(`← 12 days sooner · ${why}`);
  });

  it('points right for later, with the arrow between the days and the reason', () => {
    expect(move('later', 10, null).label).toBe('10 days later →');
    expect(move('later', 10, why).label).toBe(`10 days later → ${why}`);
  });

  it('runs from the outline’s middle to the range’s', () => {
    const { move: line, range: capsule, outline } = drawn(row({ was, moved: { kind: 'sooner', days: -12 } }));

    expect(line!.x1).toBeCloseTo(outline!.x + outline!.width / 2);
    expect(line!.x2).toBeCloseTo(capsule!.x + capsule!.width / 2);
    expect(line!.x2).toBeLessThan(line!.x1);
  });
});

describe('the tooltips', () => {
  const tip = (likely: Likely) => drawn(row({ likely })).range!.tip;

  it('says the range in full, with the pace it rests on', () => {
    expect(tip(range('2026-12-25', '2026-12-30'))).toBe(
      'Likely to finish between 25 and 30 December, at the pace so far',
    );
    expect(tip(range('2026-12-28', '2027-01-04'))).toBe(
      'Likely to finish between 28 December and 4 January 2027, at the pace so far',
    );
  });

  it('says one day with "on", and which pace stands alone', () => {
    expect(tip(range('2026-12-30'))).toBe('Likely to finish on 30 December, at the pace so far');
    expect(tip(range('2026-12-30', '2026-12-30', 'since-start'))).toBe(
      'Likely to finish on 30 December, at the pace since it started',
    );
    expect(tip(range('2026-12-30', '2026-12-30', 'recent'))).toBe(
      'Likely to finish on 30 December, at the pace of the last three weeks',
    );
  });

  it('says where the range stood on the day the period began', () => {
    const of = row({ was: range('2026-12-06', '2026-12-11') });

    expect(drawn(of).outline!.tip).toBe('On 16 November the likely finish was 6 – 11 December');
  });

  it('names the period’s first day across a clock change', () => {
    // Midnight on the 2nd was an hour east; today's offset is none, so `from` reads as the 1st.
    const of = row({ was: range('2026-12-06'), from: '2026-11-01T23:00:00Z' });

    expect(drawn(of).outline!.tip).toBe('On 2 November the likely finish was 6 December');
  });
});

describe('the sentence', () => {
  const said = (of: AmbitionReportRow) => forecastSentence(of, 'client', NOW, 0);
  const likely = range('2026-12-25', '2026-12-30');
  const when = 'Likely to finish between 25 and 30 December, at the pace so far.';

  it('adds nothing for a finished ambition', () => {
    expect(said(finished)).toBe('');
  });

  it('says every capability is in', () => {
    expect(said(complete)).toBe('Every capability delivered.');
    expect(forecastSentence(complete, 'team', NOW, 0)).toBe('Every capability holds.');
  });

  it('says it is too early, and why', () => {
    expect(said(tooEarly)).toBe(
      'Too early to say when it will finish. 2 more capabilities must be delivered before there is a forecast.',
    );
    expect(said(noPace)).toBe(
      'Too early to say when it will finish. Nothing was delivered in the last three weeks.',
    );
  });

  it('says the range and how far it moved', () => {
    const moved = (kind: Moved['kind'], days: number, reason: string | null = null) =>
      said(row({ likely, moved: { kind, days }, reason }));

    expect(moved('first', 0)).toBe(`${when} This is the first forecast.`);
    expect(moved('steady', 1, 'not said')).toBe(`${when} That is steady since the start of the period.`);
    expect(moved('sooner', -12)).toBe(`${when} That is 12 days sooner than at the start of the period.`);
    expect(moved('later', 10, '2 capabilities were added on 8 January')).toBe(
      `${when} That is 10 days later than at the start of the period: 2 capabilities were added on 8 January.`,
    );
  });
});

describe('progressChip', () => {
  it('is the report chip, and says complete for a finished ambition too', () => {
    expect(progressChip(row({ moved: { kind: 'sooner', days: -12 } }).progress)).toEqual({
      words: '12 days sooner',
      tone: 'holds',
    });
    expect(progressChip(finished.progress)).toEqual(progressChip(row().progress));
    expect(progressChip(complete.progress)).toEqual({ words: 'Complete', tone: 'holds' });
  });
});

describe('the Progress section on an ambition', () => {
  const read = (
    over: Parameters<typeof row>[0] = {},
    because: AmbitionProgress['because'] = [],
    to = '2026-11-30T12:00:00Z',
  ): AmbitionProgress => ({
    ...row({ from: '2026-11-16T12:00:00Z', ...over }).progress,
    to,
    because,
  });

  it('writes the chip and the range, at the pace so far', () => {
    const header = progressHeader(
      read({ likely: range('2026-12-09', '2027-01-05'), moved: { kind: 'sooner', days: -12 } }),
      0,
    );

    expect(header.chip).toEqual({ words: '12 days sooner', tone: 'holds' });
    expect(header.line).toBe('Likely done 9 Dec – 5 Jan 2027, at the pace so far');
  });

  it('says which pace a range rests on alone', () => {
    const line = (basis: Likely['basis']) => progressHeader(read({ likely: range('2026-12-09', '2026-12-12', basis) }), 0).line;

    expect(line('both')).toBe('Likely done 9 – 12 Dec, at the pace so far');
    expect(line('since-start')).toBe('Likely done 9 – 12 Dec, at the pace since it started');
    expect(line('recent')).toBe('Likely done 9 – 12 Dec, at the pace of the last three weeks');
  });

  it('writes a one-day range as that day', () => {
    expect(progressHeader(read({ likely: range('2026-12-09') }), 0).line).toBe(
      'Likely done 9 Dec, at the pace so far',
    );
  });

  it('cuts the range into the reader\'s own days', () => {
    const late = read({ likely: { from: '2026-12-09T23:30:00Z', to: '2026-12-12T12:00:00Z', basis: 'both' } });

    expect(progressHeader(late, 0).line).toBe('Likely done 9 – 12 Dec, at the pace so far');
    /* Five hours behind UTC, 23:30 is 18:30 the same day; five ahead it is the next. */
    expect(progressHeader(late, 300).line).toBe('Likely done 10 – 12 Dec, at the pace so far');
    expect(progressHeader(late, -300).line).toBe('Likely done 9 – 12 Dec, at the pace so far');
  });

  it('says why there is no range in the board’s words, to the team', () => {
    const line = (over: Parameters<typeof row>[0]) => progressHeader(read({ likely: null, ...over }), 0, 'team').line;

    expect(line({ now: { reason: 'too-early', needs: 2 } })).toBe(
      'Too early to say: 2 more capabilities must hold before there is a forecast',
    );
    expect(line({ now: { reason: 'too-early', needs: 1 } })).toBe(
      'Too early to say: 1 more capability must hold before there is a forecast',
    );
    expect(line({ now: { reason: 'complete', needs: null } })).toBe('Every capability holds');
    expect(line({ now: { reason: 'no-pace', needs: null } })).toBe('Nothing came to hold lately, so there is no forecast');
  });

  it('words a range the same for either reader', () => {
    const late = read({ likely: range('2026-12-09', '2026-12-12') });

    expect(progressHeader(late, 0, 'team')).toEqual(progressHeader(late, 0, 'client'));
  });

  it('says why there is no range', () => {
    const line = (over: Parameters<typeof row>[0]) => progressHeader(read({ likely: null, ...over }), 0).line;

    expect(line({ now: { reason: 'too-early', needs: 2 } })).toBe(
      'Too early to say: 2 more capabilities must be delivered before there is a forecast',
    );
    expect(line({ now: { reason: 'too-early', needs: 1 } })).toBe(
      'Too early to say: 1 more capability must be delivered before there is a forecast',
    );
    expect(line({ now: { reason: 'complete', needs: null } })).toBe('Every capability is delivered');
    expect(line({ now: { reason: 'no-pace', needs: null } })).toBe(
      'Nothing was delivered lately, so there is no forecast',
    );
  });

  it('names the period the chip compares with, in the reader\'s days', () => {
    expect(progressHeader(read(), 0).period).toBe('Compared over 16 – 30 November');
    expect(progressHeader(read({}, [], '2026-12-02T12:00:00Z'), 0).period).toBe('Compared over 16 November – 2 December');
    /* Eleven hours ahead, noon UTC on the 30th is 23:00 that day; thirteen ahead, 01:00 on the 1st. */
    expect(progressHeader(read(), 780).period).toBe('Compared over 17 November – 1 December');
  });

  it('names each day\'s capabilities added or removed, oldest first, added before removed', () => {
    const header = progressHeader(
      read({}, [
        { day: '2026-11-24', added: 0, removed: 1 },
        { day: '2026-11-21', added: 2, removed: 1 },
        { day: '2026-11-22', added: 0, removed: 0 },
        { day: '2026-11-26', added: 1, removed: 0 },
      ]),
      0,
    );

    expect(header.changes).toEqual([
      '2 capabilities were added on 21 November',
      '1 capability was removed on 21 November',
      '1 capability was removed on 24 November',
      '1 capability was added on 26 November',
    ]);
  });

  it('has no changes where none are named', () => {
    expect(progressHeader(read(), 0).changes).toEqual([]);
  });
});
