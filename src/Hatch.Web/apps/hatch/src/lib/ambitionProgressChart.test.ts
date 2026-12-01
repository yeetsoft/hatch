import { describe, expect, it } from 'vitest';
import { chartAxis, legendWords, progressChart, scopeChanges, sideTicks } from './ambitionProgressChart';
import type { AmbitionProgress, AmbitionProgressNow, CapabilityState } from '../types';

/* Every instant is written in UTC and read at an offset given by hand, so the
   figures are the same wherever the tests run.

   The case worked by hand: started 1 December 2026 holding three capabilities,
   a fourth added on the 8th, one delivered on the 5th and two on the 12th, read
   at noon on the 20th, likely done between 29 December and 2 January. The axis
   runs to the end of 9 January, forty days, so a day is 2.5 of the plot, and
   with four capabilities the top of the plot, each is 25. */

type Likely = NonNullable<AmbitionProgressNow['likely']>;

const range = (from: string, to: string = from): Likely => ({
  from: `${from}T12:00:00Z`,
  to: `${to}T12:00:00Z`,
  basis: 'both',
});

const step = (at: string, scope: number) => ({ at: at.includes('T') ? at : `${at}T09:00:00Z`, scope });

const delivery = (day: string, count: number) => ({ day, count, capabilities: [], landed: [] });

const states = (...of: CapabilityState[]) =>
  of.map((state, i) => ({ id: i + 1, state })) as AmbitionProgress['capabilities'];

const figures = (over: Partial<AmbitionProgressNow> = {}): AmbitionProgressNow => ({
  scope: 4,
  delivered: 3,
  remaining: 1,
  paceSinceStart: 0.1,
  paceRecent: 0.1,
  likely: range('2026-12-29', '2027-01-02'),
  reason: null,
  needs: null,
  ...over,
});

const progress = (over: Partial<AmbitionProgress> = {}): AmbitionProgress =>
  ({
    key: 'AER-1',
    startedAt: '2026-12-01T09:00:00Z',
    from: '2026-12-06T00:00:00Z',
    to: '2026-12-20T12:00:00Z',
    now: figures(),
    because: [],
    moved: null,
    deliveries: [delivery('2026-12-05', 1), delivery('2026-12-12', 2)],
    scopeSteps: [step('2026-12-01', 3), step('2026-12-08', 4)],
    capabilities: states('delivered', 'delivered', 'delivered', 'in-progress'),
    ...over,
  }) as AmbitionProgress;

const NO_RANGE = figures({ likely: null, reason: 'too-early', needs: 2 });

const chart = (over: Partial<AmbitionProgress> = {}, width = 640, offset = 0) =>
  progressChart(progress(over), offset, width);

const day = (instant: number) => new Date(instant).toISOString().slice(0, 10);

const axis = (over: Partial<AmbitionProgress> = {}) => {
  const { from, to } = chartAxis(progress(over), 0);

  return [day(from), day(to)];
};

describe('the chart worked by hand', () => {
  const drawn = chart();

  it('runs from the start to a week past the likely range', () => {
    /* The end of 9 January, the seventh day after the 2nd. */
    expect(axis()).toEqual(['2026-12-01', '2027-01-10']);
  });

  it('counts up the side in whole numbers, topped by the largest scope', () => {
    expect(drawn.ticks).toEqual([
      { count: 0, top: 100 },
      { count: 1, top: 75 },
      { count: 2, top: 50 },
      { count: 3, top: 25 },
      { count: 4, top: 0 },
    ]);
  });

  it('names the months along the bottom', () => {
    expect(drawn.months).toEqual([
      { x: 0, label: 'Dec 2026' },
      { x: 77.5, label: 'Jan 2027' },
    ]);
  });

  it('steps the delivered line up on each day, to today, and tints beneath it', () => {
    expect(drawn.delivered.line).toBe('M 0 100 H 11.25 V 75 H 28.75 V 25 H 48.75');
    expect(drawn.delivered.area).toBe('M 0 100 H 11.25 V 75 H 28.75 V 25 H 48.75 V 100 H 0 Z');
  });

  it('ends the delivered line at the count the header shows', () => {
    const sum = progress().deliveries.reduce((total, d) => total + d.count, 0);

    expect(sum).toBe(progress().now.delivered);
    expect(drawn.steps.filter((s) => s.line === 'delivered').at(-1)?.tip).toContain('3 Delivered in all');
  });

  it('opens the scope line at the starting count, and dashes it past today', () => {
    expect(drawn.today).toBe(48.75);
    expect(drawn.scope).toEqual({ line: 'M 0 25 H 18.75 V 0 H 48.75', ahead: 'M 48.75 0 H 100' });
  });

  it('gives each step a place and a tooltip, left to right', () => {
    expect(drawn.steps).toEqual([
      {
        line: 'delivered',
        day: '2026-12-05',
        x: 11.25,
        top: 75,
        height: 25,
        tip: '5 Dec: 1 capability delivered, 1 Delivered in all',
      },
      {
        line: 'scope',
        day: '2026-12-08',
        x: 18.75,
        top: 0,
        height: 25,
        tip: '8 Dec: 1 capability added, 4 in scope',
      },
      {
        line: 'delivered',
        day: '2026-12-12',
        x: 28.75,
        top: 25,
        height: 50,
        tip: '12 Dec: 2 capabilities delivered, 3 Delivered in all',
      },
    ]);
  });

  it('labels the change after the start with its size and day', () => {
    expect(drawn.labels).toEqual([
      { day: '2026-12-08', anchor: 'start', at: 18.75, top: 0, words: '+1 capability, 8 Dec' },
    ]);
  });

  it('raises a bar at today by the capabilities in progress', () => {
    expect(drawn.bar).toEqual({
      x: 48.75,
      top: 0,
      height: 25,
      tip: 'Today: 3 Delivered, 1 In progress, of 4',
    });
  });

  it('fans from the delivered count to both ends of the range on the scope line', () => {
    const tip = 'Likely to finish between 29 December and 2 January 2027, at the pace so far';

    expect(drawn.fan).toEqual({
      points: '48.75,25 71.25,0 81.25,0',
      x: 48.75,
      width: 32.5,
      top: 0,
      height: 25,
      tip,
    });
    expect(drawn.band).toEqual({ x: 71.25, width: 10, top: 0, tip, cut: false });
    expect(drawn.end).toBeNull();
  });

  it('says it all in one sentence', () => {
    expect(drawn.sentence).toBe(
      '3 of 4 capabilities are delivered. Likely done 29 Dec – 2 Jan 2027, at the pace so far.',
    );
  });

  it('names every mark', () => {
    expect(drawn.legend.map((entry) => entry.words)).toEqual([
      'Delivered',
      'Capabilities in the ambition',
      'In progress',
      'Today',
      'Likely finish',
      'Likely range',
    ]);
  });
});

describe('with no range', () => {
  const drawn = chart({ now: NO_RANGE });

  it('runs four weeks past today', () => {
    expect(axis({ now: NO_RANGE })).toEqual(['2026-12-01', '2027-01-18']);
    /* 19.5 of 48 days. */
    expect(drawn.today).toBe(40.625);
  });

  it('draws no fan, no band and no legend entry for either', () => {
    expect(drawn.fan).toBeNull();
    expect(drawn.band).toBeNull();
    expect(drawn.end).toBeNull();
    expect(drawn.legend.map((entry) => entry.mark)).toEqual(['delivered', 'scope', 'in-progress', 'today']);
  });

  it('says why in the sentence', () => {
    expect(drawn.sentence).toBe(
      '3 of 4 capabilities are delivered. Too early to say: 2 more capabilities must be delivered before there is a forecast.',
    );
  });
});

describe('a complete ambition', () => {
  const drawn = chart({
    now: figures({ delivered: 4, remaining: 0, likely: null, reason: 'complete' }),
    deliveries: [delivery('2026-12-05', 4)],
    capabilities: states('delivered', 'delivered', 'delivered', 'delivered'),
  });

  it('ends the delivered line on the scope line, with no bar, fan or band', () => {
    expect(drawn.delivered.line).toMatch(/V 0 H 40\.625$/);
    expect([drawn.bar, drawn.fan, drawn.band]).toEqual([null, null, null]);
    expect(drawn.legend.map((entry) => entry.mark)).toEqual(['delivered', 'scope', 'today']);
    expect(drawn.sentence).toBe('4 of 4 capabilities are delivered. Every capability is delivered.');
  });
});

describe('the axis', () => {
  it('never runs more than 26 weeks past today', () => {
    const now = figures({ likely: range('2027-07-01', '2027-07-14') });

    /* 182 days after 20 December ends where 21 June begins. */
    expect(axis({ now })).toEqual(['2026-12-01', '2027-06-21']);
  });

  it('cuts a range past that edge, and writes its end date', () => {
    const drawn = chart({ now: figures({ likely: range('2027-05-01', '2027-07-14') }) });

    expect(drawn.band?.cut).toBe(true);
    expect(drawn.band!.x + drawn.band!.width).toBe(100);
    expect(drawn.end).toEqual({ words: 'to 14 Jul 2027', top: 0 });
  });

  it('opens at the first capability where there is no start day', () => {
    const over = { startedAt: null, deliveries: [], scopeSteps: [step('2026-12-03', 3), step('2026-12-08', 4)] };

    expect(axis(over)[0]).toBe('2026-12-03');
    expect(scopeChanges(progress(over), 0)).toEqual({
      opening: 3,
      changes: [{ day: '2026-12-08', before: 3, count: 4 }],
    });
  });

  it('opens two weeks back with no start day and no capability ever', () => {
    expect(axis({ startedAt: null, deliveries: [], scopeSteps: [] })[0]).toBe('2026-12-06');
  });
});

describe('the scope line', () => {
  it('takes a change before the start into the opening count', () => {
    const over = { scopeSteps: [step('2026-11-20', 2), step('2026-12-01T23:00:00Z', 3)] };

    expect(scopeChanges(progress(over), 0)).toEqual({ opening: 3, changes: [] });
  });

  it('opens at nought where every capability came after the start', () => {
    const over = { scopeSteps: [step('2026-12-08', 4)] };

    expect(chart(over).scope.line).toBe('M 0 100 H 18.75 V 0 H 48.75');
    expect(chart(over).labels[0].words).toBe('+4 capabilities, 8 Dec');
  });

  it('makes two changes on a day one step, ending on the last count', () => {
    const drawn = chart({
      scopeSteps: [step('2026-12-01', 3), step('2026-12-08T09:00:00Z', 5), step('2026-12-08T15:00:00Z', 4)],
    });

    expect(drawn.scope.line).toBe('M 0 25 H 18.75 V 0 H 48.75');
    expect(drawn.steps.filter((s) => s.line === 'scope').map((s) => s.tip)).toEqual([
      '8 Dec: 1 capability added, 4 in scope',
    ]);
  });

  it('draws no corner for a day that ends where it began', () => {
    const drawn = chart({
      now: figures({ scope: 3, delivered: 3, likely: null, reason: 'complete' }),
      scopeSteps: [step('2026-12-01', 3), step('2026-12-08T09:00:00Z', 4), step('2026-12-08T15:00:00Z', 3)],
    });

    expect(drawn.scope.line).not.toContain('V');
    expect(drawn.labels).toEqual([]);
    expect(drawn.steps.filter((s) => s.line === 'scope')).toEqual([]);
  });

  it('says a removal with a minus sign', () => {
    const drawn = chart({
      now: figures({ scope: 3 }),
      scopeSteps: [step('2026-12-01', 5), step('2026-12-08', 3)],
    });

    expect(drawn.labels[0].words).toBe('−2 capabilities, 8 Dec');
    expect(drawn.steps.find((s) => s.line === 'scope')?.tip).toBe('8 Dec: 2 capabilities removed, 3 in scope');
    expect(drawn.ticks.at(-1)).toEqual({ count: 5, top: 0 });
  });

  it('cuts days at the reader’s offset', () => {
    /* 20:00 on the 7th in UTC is the 8th ten hours east of it. */
    const over = { scopeSteps: [step('2026-12-01', 3), step('2026-12-07T20:00:00Z', 4)] };

    expect(scopeChanges(progress(over), 600).changes[0].day).toBe('2026-12-08');
    expect(scopeChanges(progress(over), 0).changes[0].day).toBe('2026-12-07');
    expect(chart(over, 640, 600).labels[0].words).toBe('+1 capability, 8 Dec');
  });
});

describe('the delivered line', () => {
  it('lies flat at nought where nothing is delivered', () => {
    const drawn = chart({ deliveries: [], now: figures({ delivered: 0, likely: null, reason: 'too-early', needs: 3 }) });

    expect(drawn.delivered.line).toBe('M 0 100 H 40.625');
    expect(drawn.steps.filter((s) => s.line === 'delivered')).toEqual([]);
  });

  it('puts a delivery from before the axis at its start', () => {
    const drawn = chart({ deliveries: [delivery('2026-11-25', 3)] });

    expect(drawn.delivered.line).toBe('M 0 100 H 0 V 25 H 48.75');
  });

  it('never steps to the right of today', () => {
    const drawn = chart({ to: '2026-12-20T06:00:00Z', deliveries: [delivery('2026-12-20', 3)] });

    expect(drawn.steps.find((s) => s.line === 'delivered')?.x).toBe(drawn.today);
  });
});

describe('the bar at today', () => {
  it('is not drawn with nothing in progress', () => {
    const drawn = chart({ capabilities: states('delivered', 'waiting', 'not-started') });

    expect(drawn.bar).toBeNull();
    expect(drawn.legend.map((entry) => entry.mark)).not.toContain('in-progress');
  });
});

describe('the labels', () => {
  const close = [
    step('2026-12-01', 3),
    step('2026-12-08', 4),
    step('2026-12-09', 5),
    step('2026-12-18', 6),
  ];

  it('drop one that would run into the one before, and keep its tooltip', () => {
    const drawn = chart({ now: figures({ scope: 6 }), scopeSteps: close });

    expect(drawn.labels.map((label) => label.day)).toEqual(['2026-12-08', '2026-12-18']);
    expect(drawn.steps.map((s) => s.tip)).toContain('9 Dec: 1 capability added, 5 in scope');
  });

  it('end at their change where they would pass the right edge', () => {
    /* From 1 October to the end of 17 January is 109 days, so the middle of
       18 December is at 72.0183, and a label of 21 characters is 36.75 of a
       400px plot. */
    const drawn = chart(
      {
        startedAt: '2026-10-01T09:00:00Z',
        now: NO_RANGE,
        scopeSteps: [step('2026-10-01', 3), step('2026-12-18', 4)],
      },
      400,
    );

    expect(drawn.labels).toEqual([
      { day: '2026-12-18', anchor: 'end', at: 72.0183, top: 0, words: '+1 capability, 18 Dec' },
    ]);
  });
});

describe('the side', () => {
  it('steps by 1, 2, 5, 10 and so on, and ends on the largest', () => {
    expect(sideTicks(1)).toEqual([0, 1]);
    expect(sideTicks(5)).toEqual([0, 1, 2, 3, 4, 5]);
    expect(sideTicks(9)).toEqual([0, 2, 4, 6, 9]);
    expect(sideTicks(10)).toEqual([0, 2, 4, 6, 8, 10]);
    expect(sideTicks(23)).toEqual([0, 5, 10, 15, 20, 23]);
    expect(sideTicks(180)).toEqual([0, 50, 100, 150, 180]);
  });

  it('still has a scale for an ambition that holds nothing', () => {
    const drawn = chart({
      now: figures({ scope: 0, delivered: 0, likely: null, reason: 'too-early', needs: 3 }),
      deliveries: [],
      scopeSteps: [],
      capabilities: [],
    });

    expect(drawn.ticks).toEqual([
      { count: 0, top: 100 },
      { count: 1, top: 0 },
    ]);
    expect(drawn.scope.ahead).toBe('M 40.625 100 H 100');
  });
});

describe('the reader’s words', () => {
  const client = progressChart(progress(), 0, 640, 'client');
  const team = progressChart(progress(), 0, 640, 'team');

  it('is the client’s where no reader is given, as it was', () => {
    expect(progressChart(progress(), 0, 640)).toEqual(client);
    expect(client.legend.map((entry) => entry.words)).toEqual([
      'Delivered',
      'Capabilities in the ambition',
      'In progress',
      'Today',
      'Likely finish',
      'Likely range',
    ]);
    expect(client.steps.filter((s) => s.line === 'delivered').map((s) => s.tip)).toEqual([
      '5 Dec: 1 capability delivered, 1 Delivered in all',
      '12 Dec: 2 capabilities delivered, 3 Delivered in all',
    ]);
    expect(client.bar?.tip).toBe('Today: 3 Delivered, 1 In progress, of 4');
    expect(client.sentence).toBe(
      '3 of 4 capabilities are delivered. Likely done 29 Dec – 2 Jan 2027, at the pace so far.',
    );
  });

  it('says hold and in flight to the team', () => {
    expect(team.legend.map((entry) => entry.words)).toEqual([
      'Hold',
      'Capabilities in the ambition',
      'In flight',
      'Today',
      'Likely finish',
      'Likely range',
    ]);
    expect(team.steps.filter((s) => s.line === 'delivered').map((s) => s.tip)).toEqual([
      '5 Dec: 1 capability came to hold, 1 holds in all',
      '12 Dec: 2 capabilities came to hold, 3 hold in all',
    ]);
    expect(team.bar?.tip).toBe('Today: 3 hold, 1 in flight, of 4');
    expect(team.sentence).toBe('3 of 4 capabilities hold. Likely done 29 Dec – 2 Jan 2027, at the pace so far.');
  });

  it('says the board’s words where there is no forecast', () => {
    const none = progress({ now: NO_RANGE });

    expect(progressChart(none, 0, 640, 'team').sentence).toBe(
      '3 of 4 capabilities hold. Too early to say: 2 more capabilities must hold before there is a forecast.',
    );
  });

  it('leaves a scope step’s words alone', () => {
    const scope = (c: typeof client) => c.steps.filter((s) => s.line === 'scope');

    expect(scope(team)).toEqual(scope(client));
    expect(team.labels).toEqual(client.labels);
  });

  it('changes only words: every figure and place is the same', () => {
    const figuresOf = (c: typeof client) => ({
      ticks: c.ticks,
      months: c.months,
      delivered: c.delivered,
      scope: c.scope,
      today: c.today,
      steps: c.steps.map(({ tip: _tip, ...rest }) => rest),
      labels: c.labels,
      bar: c.bar && { x: c.bar.x, top: c.bar.top, height: c.bar.height },
      fan: c.fan,
      band: c.band,
      end: c.end,
      marks: c.legend.map((entry) => entry.mark),
    });

    expect(figuresOf(team)).toEqual(figuresOf(client));
  });

  it('names the legend entries it changes, and no others', () => {
    const changed = legendWords('team').filter((entry, i) => entry.words !== legendWords('client')[i].words);

    expect(changed.map((entry) => entry.mark)).toEqual(['delivered', 'in-progress']);
  });
});
