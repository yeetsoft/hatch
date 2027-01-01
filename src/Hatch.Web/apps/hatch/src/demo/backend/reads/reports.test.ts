import { describe, expect, it } from 'vitest';
import type {
  ActivityReport,
  BoardHealth,
  ChangelogReport,
  ConsumptionReport,
  CumulativeFlow,
  DecisionsOwed,
  IssueEvent,
  Rework,
  TimeSplit,
  WaitWeeks,
  Timeline,
  WipReport,
} from '../../../types';
import { buildRunner } from '../../sample/build';
import { STATUS } from '../../sample/project';
import { createDemoState, type DemoState } from '../state';
import { activeColumns, staysOf } from './stays';
import { before, blankState, COLUMN, DAY, HOUR, issuesOf, MINUTE, NOW, questionOf, readFrom, sessionOf, withSessions } from './smallState';

/** A move between two columns, `agoMs` before now. */
function move(id: number, agoMs: number, from: number, to: number, actor: string): IssueEvent {
  return { id, actor, kind: 'status_changed', payload: { fromId: from, toId: to }, at: before(agoMs) };
}

function claim(id: number, agoMs: number, kind: 'claim_taken' | 'claim_released', actor: string): IssueEvent {
  return { id, actor, kind, payload: null, at: before(agoMs) };
}

/** Events as the API holds them: newest first. */
function newestFirst(events: IssueEvent[]): IssueEvent[] {
  return [...events].sort((a, b) => Date.parse(b.at) - Date.parse(a.at) || b.id - a.id);
}

const { todo, doing, review, done } = COLUMN;

/* Now is 09:30. An epic T-1 is doing since ten hours ago. Its story T-2 was
   doing from five days ago, in review from three hours ago (a runner moved it
   and held it for the hour before), and done from fifty minutes ago, moved by
   the board. A loose story T-3 was doing from 100 minutes ago, and has a
   question open since 140 minutes ago. */
const base: DemoState = {
  ...blankState(),
  issues: issuesOf([
    { key: 'T-1', type: 'epic', title: 'E', statusId: doing, createdAt: before(10 * DAY), createdBy: 'Ada Quasar' },
    { key: 'T-2', type: 'story', title: 'S', statusId: done, parentKey: 'T-1', createdAt: before(10 * DAY), createdBy: 'Bo Perigee' },
    { key: 'T-3', type: 'story', title: 'L', statusId: doing, createdAt: before(4 * DAY), createdBy: 'Cass Nebula' },
  ]),
  events: {
    'T-1': newestFirst([move(1, 10 * HOUR, todo, doing, 'Ada Quasar')]),
    'T-2': newestFirst([
      move(2, 5 * DAY, todo, doing, 'Ada Quasar'),
      claim(3, 4 * HOUR, 'claim_taken', 'Pipette'),
      claim(4, 3 * HOUR, 'claim_released', 'Pipette'),
      move(5, 3 * HOUR, doing, review, 'Pipette'),
      move(6, 50 * MINUTE, review, done, 'Hatch'),
    ]),
    'T-3': newestFirst([move(7, 100 * MINUTE, todo, doing, 'Ada Quasar')]),
  },
  questions: [questionOf(1, 'T-3', 140 * MINUTE)],
  runners: [buildRunner({ name: 'Pipette', where: 'here', host: 'host', lastSeenAt: before(MINUTE) })],
};

const iso = (agoMs: number): string => before(agoMs);

describe('the stays of an issue', () => {
  it('are read off its moves, with the first from the day it was made', () => {
    const [, story] = base.issues;
    expect(staysOf(base, story)).toEqual([
      { statusId: todo, from: NOW.getTime() - 10 * DAY, to: NOW.getTime() - 5 * DAY },
      { statusId: doing, from: NOW.getTime() - 5 * DAY, to: NOW.getTime() - 3 * HOUR },
      { statusId: review, from: NOW.getTime() - 3 * HOUR, to: NOW.getTime() - 50 * MINUTE },
      { statusId: done, from: NOW.getTime() - 50 * MINUTE, to: null },
    ]);
  });

  it('are one open stay where an issue has never moved, and the active columns are the middle ones', () => {
    const still = { ...base, events: {} };
    expect(staysOf(still, still.issues[2])).toEqual([{ statusId: doing, from: NOW.getTime() - 4 * DAY, to: null }]);
    expect([...activeColumns(base)]).toEqual([doing, review]);
  });
});

describe('GET /api/reports/timeline', () => {
  it('lists the epic with its story, and the loose story as Other', async () => {
    const { status, body } = await readFrom<Timeline>(base, '/api/reports/timeline');
    expect(status).toBe(200);
    expect(body.epics.map((entry) => entry.issue.key)).toEqual(['T-1']);
    const [epic] = body.epics;
    expect(epic.segments).toEqual([{ statusId: doing, from: iso(10 * HOUR), to: null }]);
    expect(epic.isLeaf).toBe(false);
    expect(epic.children.map((child) => child.issue.key)).toEqual(['T-2']);
    expect(epic.children[0].segments).toEqual([
      { statusId: doing, from: iso(5 * DAY), to: iso(3 * HOUR) },
      { statusId: review, from: iso(3 * HOUR), to: iso(50 * MINUTE) },
    ]);
    expect(epic.children[0].isLeaf).toBe(true);

    expect(body.other?.issue).toMatchObject({ key: 'other', type: 'epic', title: 'Other', statusId: 0, projectKey: '' });
    expect(body.other?.segments).toEqual([{ statusId: doing, from: iso(100 * MINUTE), to: null }]);
    expect(body.other?.children.map((child) => child.issue.key)).toEqual(['T-3']);
    expect(body.creators).toEqual(['Ada Quasar', 'Cass Nebula']);
    expect(body.unresolved).toBe(0);
  });

  it('lists a work ticket with children as an epic, and one with none and no parent as Other', async () => {
    const tree: DemoState = {
      ...base,
      issues: issuesOf([
        { key: 'T-1', type: 'work', title: 'W', statusId: doing, createdAt: before(10 * DAY), createdBy: 'Ada Quasar' },
        { key: 'T-2', type: 'work', title: 'Inner', statusId: doing, parentKey: 'T-1', createdAt: before(10 * DAY) },
        { key: 'T-3', type: 'task', title: 'Leaf', statusId: doing, parentKey: 'T-2', createdAt: before(10 * DAY) },
        { key: 'T-4', type: 'work', title: 'Alone', statusId: doing, createdAt: before(4 * DAY), createdBy: 'Cass Nebula' },
      ]),
      events: {
        'T-1': newestFirst([move(1, 10 * HOUR, todo, doing, 'Ada Quasar')]),
        'T-2': newestFirst([move(2, 9 * HOUR, todo, doing, 'Ada Quasar')]),
        'T-3': newestFirst([move(3, 8 * HOUR, todo, doing, 'Ada Quasar')]),
        'T-4': newestFirst([move(4, 100 * MINUTE, todo, doing, 'Ada Quasar')]),
      },
    };
    const { body } = await readFrom<Timeline>(tree, '/api/reports/timeline');
    expect(body.epics.map((entry) => entry.issue.key)).toEqual(['T-1']);
    const [top] = body.epics;
    expect(top.children.map((child) => child.issue.key)).toEqual(['T-2']);
    expect(top.children[0].children.map((child) => child.issue.key)).toEqual(['T-3']);
    expect(body.other?.children.map((child) => child.issue.key)).toEqual(['T-4']);
  });

  it('clips a stay the range cuts in two, and leaves `to` null where it goes on past the range', async () => {
    const path = `/api/reports/timeline?from=${iso(4 * HOUR)}&to=${iso(2 * HOUR)}`;
    const { body } = await readFrom<Timeline>(base, path);
    const [epic] = body.epics;
    expect(epic.segments).toEqual([{ statusId: doing, from: iso(4 * HOUR), to: null }]);
    expect(epic.children[0].segments).toEqual([
      { statusId: doing, from: iso(4 * HOUR), to: iso(3 * HOUR) },
      { statusId: review, from: iso(3 * HOUR), to: null },
    ]);
    // The loose story was not yet doing, so there is no Other.
    expect(body.other).toBeNull();
  });

  it('narrows the epics by creator, and not the list of creators', async () => {
    const { body } = await readFrom<Timeline>(base, '/api/reports/timeline?createdBy=Cass%20Nebula');
    expect(body.epics).toEqual([]);
    expect(body.creators).toEqual(['Ada Quasar', 'Cass Nebula']);
    expect(body.other?.children.map((child) => child.issue.key)).toEqual(['T-3']);
  });
});

describe('GET /api/reports/cumulative-flow', () => {
  it('counts the issues in each column at an instant, by hand', async () => {
    const { status, body } = await readFrom<CumulativeFlow>(base, '/api/reports/cumulative-flow');
    expect(status).toBe(200);
    expect(body.columns).toEqual([todo, doing, review, done]);
    expect(body.projects).toEqual(['CAFE']);
    // Ten days at a quarter of an hour fits the thousand-point budget; five minutes does not.
    expect(body.stepMinutes).toBe(15);
    const at = (agoMs: number) => body.points.find((point) => point.at === iso(agoMs));

    expect(at(10 * DAY)?.counts).toEqual([2, 0, 0, 0]);
    expect(at(5 * DAY)?.counts).toEqual([1, 1, 0, 0]);
    expect(at(90 * MINUTE)?.counts).toEqual([0, 2, 1, 0]);
    // The last point is now.
    expect(body.points[body.points.length - 1]).toEqual({ at: NOW.toISOString(), counts: [0, 2, 0, 1], projectCounts: [3] });
  });

  it('has no points where nothing is in scope yet', async () => {
    const { body } = await readFrom<CumulativeFlow>(base, '/api/reports/cumulative-flow?project=NOPE');
    expect(body.points).toEqual([]);
  });
});

/* The health read gets ten finished tasks (one to ten hours in doing) so the
   doing column has a normal, and two more tasks in flight to be judged by it. */
const finished = Array.from({ length: 10 }, (_, at) => ({
  key: `T-${10 + at}`,
  type: 'task' as const,
  title: `F${at}`,
  statusId: done,
  createdAt: before(20 * DAY),
}));
const fillerEvents = Object.fromEntries(
  finished.map((seed, at) => [
    seed.key,
    newestFirst([move(100 + at * 2, 10 * DAY, todo, doing, 'Ada Quasar'), move(101 + at * 2, 10 * DAY - (at + 1) * HOUR, doing, done, 'Ada Quasar')]),
  ]),
);
const health: DemoState = {
  ...base,
  issues: issuesOf([
    { key: 'T-1', type: 'epic', title: 'E', statusId: doing, createdAt: before(10 * DAY) },
    { key: 'T-2', type: 'story', title: 'S', statusId: done, parentKey: 'T-1', createdAt: before(10 * DAY) },
    { key: 'T-3', type: 'story', title: 'L', statusId: doing, createdAt: before(4 * DAY) },
    { key: 'T-4', type: 'task', title: 'Old', statusId: doing, createdAt: before(4 * DAY) },
    { key: 'T-5', type: 'task', title: 'Mid', statusId: doing, createdAt: before(4 * DAY) },
    ...finished,
  ]),
  events: {
    ...base.events,
    'T-4': [move(50, 12 * HOUR, todo, doing, 'Hatch')],
    'T-5': [move(51, 7 * HOUR, todo, doing, 'Ada Quasar')],
    ...fillerEvents,
  },
};

describe('GET /api/board/health', () => {
  it('leaves the time a finished task was paused out of what is normal', async () => {
    const paused = (id: number, agoMs: number, from: string, to: string): IssueEvent => ({
      id, actor: 'Ada Quasar', kind: 'priority_changed', payload: { from, to }, at: before(agoMs),
    });
    // Ten days in doing, all but an hour of it paused.
    const withPause: DemoState = {
      ...health,
      issues: [...health.issues, ...issuesOf([{ key: 'T-20', type: 'task', title: 'Set aside', statusId: done, createdAt: before(25 * DAY) }])],
      events: {
        ...health.events,
        'T-20': newestFirst([
          move(200, 20 * DAY, todo, doing, 'Ada Quasar'),
          paused(201, 20 * DAY - HOUR, 'inherit', 'paused'),
          paused(202, 10 * DAY, 'paused', 'inherit'),
          move(203, 10 * DAY, doing, done, 'Ada Quasar'),
        ]),
      },
    };
    const { body } = await readFrom<BoardHealth>(withPause, '/api/board/health');
    expect(body.inFlightIssues.map((issue) => issue.normalSeconds)).toEqual([36_000, 36_000, 36_000]);
  });

  it('draws 24 bars of twenty minutes across the default eight hours', async () => {
    const { status, body } = await readFrom<BoardHealth>(health, '/api/board/health');
    expect(status).toBe(200);
    expect(body.bars).toHaveLength(24);
    expect(body.barMinutes).toBe(20);
    expect(body.to).toBe(NOW.toISOString());
    // 09:30 falls in the bar that starts at 09:20; 23 bars of twenty minutes before it starts at 01:40.
    expect(body.bars[0].start).toBe('2031-03-14T01:40:00.000Z');
    expect(body.bars[23].start).toBe('2031-03-14T09:20:00.000Z');
    expect(body.bars[23].end).toBe(NOW.toISOString());
  });

  it('counts moves by who made them, and the window before', async () => {
    const { body } = await readFrom<BoardHealth>(health, '/api/board/health');
    const moved = body.bars.map((bar) => [bar.runner, bar.person, bar.board]);
    // 02:30 Ada moved T-5; 06:30 Pipette moved T-2 to review; 07:50 Ada moved T-3; 08:40 the board moved T-2 to done.
    expect(moved[2]).toEqual([0, 1, 0]);
    expect(moved[14]).toEqual([1, 0, 0]);
    expect(moved[18]).toEqual([0, 1, 0]);
    expect(moved[21]).toEqual([0, 0, 1]);
    expect(body.bars.reduce((sum, bar) => sum + bar.moved, 0)).toBe(4);
    expect(body.total).toBe(4);
    // Ten hours ago T-1 moved, and twelve hours ago T-4: the eight hours before 01:40.
    expect(body.previousTotal).toBe(2);
  });

  it('says who waits and for how long, and bands the work in flight against its column', async () => {
    const { body } = await readFrom<BoardHealth>(health, '/api/board/health');
    // 06:40: T-2 has been in review ten minutes; T-4 in doing for 9h10m is aging; T-5 for 4h10m is healthy.
    const early = body.bars[14];
    expect(early).toMatchObject({ inFlight: 4, done: 10, waitingPullRequests: 1, waitingQuestions: 0, waiting: 1, oldestWaitSeconds: 600, oldestInFlightSeconds: 33_000 });
    expect(early.ages).toEqual({ healthy: 1, aging: 1, pastNormal: 0, noNormal: 1 });

    // Now: T-3's question has waited 140 minutes. The doing column's normal is ten hours.
    const last = body.bars[23];
    expect(last).toMatchObject({ inFlight: 4, done: 11, waitingPullRequests: 0, waitingQuestions: 1, waiting: 1, oldestWaitSeconds: 8400, oldestInFlightSeconds: 43_200 });
    expect(last.ages).toEqual({ healthy: 1, aging: 1, pastNormal: 1, noNormal: 0 });

    expect(body.inFlightIssues.map((issue) => [issue.key, issue.seconds, issue.normalSeconds, issue.band])).toEqual([
      ['T-4', 43_200, 36_000, 'pastNormal'],
      ['T-5', 25_200, 36_000, 'aging'],
      ['T-3', 6000, 36_000, 'healthy'],
    ]);
    expect(body.pastNormal).toBe(1);
    expect(body.hasWorkColumn).toBe(true);
    expect(body.lastWaitedAt).toBeNull();
    expect(body.lastWaitedIsFloor).toBe(false);
  });

  it('leaves a paused issue out of the ages, the oldest and the list, and counts the time a resumed one was paused', async () => {
    // T-4 (in doing 12h) is paused from 2h ago and still is. T-5 (in doing 7h) was paused from 6h to 3h ago and resumed.
    const priority = (id: number, agoMs: number, from: string, to: string): IssueEvent => ({
      id, actor: 'Ada Quasar', kind: 'priority_changed', payload: { from, to }, at: before(agoMs),
    });
    const paused: DemoState = {
      ...health,
      issues: health.issues.map((issue) => (issue.key === 'T-4' ? { ...issue, priorityOwn: 'paused' } : issue)),
      events: {
        ...health.events,
        'T-4': newestFirst([move(50, 12 * HOUR, todo, doing, 'Hatch'), priority(60, 2 * HOUR, 'inherit', 'paused')]),
        'T-5': newestFirst([move(51, 7 * HOUR, todo, doing, 'Ada Quasar'), priority(61, 6 * HOUR, 'inherit', 'paused'), priority(62, 3 * HOUR, 'paused', 'inherit')]),
      },
    };

    const { body } = await readFrom<BoardHealth>(paused, '/api/board/health');
    // 06:40, before the pause: T-4 still counts at 9h10m. The cumulative flow counts the paused issue throughout.
    expect(body.bars[14]).toMatchObject({ inFlight: 4, oldestInFlightSeconds: 33_000 });
    const last = body.bars[23];
    // Now: T-4 is left out, T-5 stood 7h less 3h paused, T-3 stood 100 minutes.
    expect(last).toMatchObject({ inFlight: 4, oldestInFlightSeconds: 14_400 });
    expect(last.ages).toEqual({ healthy: 2, aging: 0, pastNormal: 0, noNormal: 0 });
    expect(body.inFlightIssues.map((issue) => [issue.key, issue.seconds, issue.band])).toEqual([
      ['T-5', 14_400, 'healthy'],
      ['T-3', 6000, 'healthy'],
    ]);
    expect(body.inFlightIssues[0].enteredAt).toBe(before(7 * HOUR));
    expect(body.pastNormal).toBe(0);
  });

  it('leaves a parked issue’s card out of what waits now', async () => {
    const waiting: DemoState = {
      ...health,
      issues: [...health.issues, ...issuesOf([{ key: 'T-21', type: 'task', title: 'To review', statusId: review, createdAt: before(2 * DAY) }])],
      events: { ...health.events, 'T-21': newestFirst([move(210, 5 * HOUR, doing, review, 'Ada Quasar')]) },
    };
    const counted = (await readFrom<BoardHealth>(waiting, '/api/board/health')).body.bars;
    const parked = { ...waiting, issues: waiting.issues.map((issue) => (issue.key === 'T-21' ? { ...issue, priorityOwn: 'paused' as const } : issue)) };
    const { body } = await readFrom<BoardHealth>(parked, '/api/board/health');

    expect(counted[23].waitingPullRequests).toBe(1);
    // The card's five hours were the oldest wait; the question left is the oldest once it is parked.
    expect(counted[23].oldestWaitSeconds).toBe(5 * 3600);
    expect(body.bars[23].waitingPullRequests).toBe(0);
    expect(body.bars[23].oldestWaitSeconds).toBeLessThan(5 * 3600);
  });

  it('leaves a paused issue’s question and pull request out of the bars while it was paused, and its wait out of the oldest', async () => {
    const priority = (id: number, agoMs: number, from: string, to: string): IssueEvent => ({
      id, actor: 'Ada Quasar', kind: 'priority_changed', payload: { from, to }, at: before(agoMs),
    });
    // T-2 (in review from 06:30) is paused from 07:00 to 08:10, and T-3 (asked at 07:10) from 08:00 to 08:30.
    const paused: DemoState = {
      ...health,
      events: {
        ...health.events,
        'T-2': newestFirst([...health.events['T-2'], priority(70, 150 * MINUTE, 'inherit', 'paused'), priority(71, 80 * MINUTE, 'paused', 'inherit')]),
        'T-3': newestFirst([...health.events['T-3'], priority(72, 90 * MINUTE, 'inherit', 'paused'), priority(73, 60 * MINUTE, 'paused', 'inherit')]),
      },
    };

    const { body } = await readFrom<BoardHealth>(paused, '/api/board/health');
    const at = (position: number) => [body.bars[position].waitingPullRequests, body.bars[position].waitingQuestions, body.bars[position].oldestWaitSeconds];

    expect(at(14)).toEqual([1, 0, 600]); // 06:40, before either pause
    expect(at(15)).toEqual([0, 0, null]); // 07:00
    expect(at(18)).toEqual([0, 0, null]); // 08:00
    expect(at(19)).toEqual([1, 0, 2400]); // 08:20: in review 110 minutes, 70 of them paused
    expect(at(20)).toEqual([0, 1, 3600]); // 08:40: asked 90 minutes ago, 30 of them paused
    expect(at(23)).toEqual([0, 1, 6600]);
  });

  it('draws a lane for each runner, working where it held a claim', async () => {
    const { body } = await readFrom<BoardHealth>(health, '/api/board/health');
    expect(body.runners).toMatchObject({ up: 1, paused: 0, withLane: 1 });
    const [lane] = body.runners.lanes;
    expect(lane.name).toBe('Pipette');
    // Held from 05:30 to 06:30: the bars from 05:20 to 06:20 start inside it.
    expect(lane.cells.map((cell) => cell.state === 'working')).toEqual(Array.from({ length: 24 }, (_, at) => at >= 11 && at <= 14));
  });

  it('refuses a window it does not know', async () => {
    const { status } = await readFrom<{ error: string }>(health, '/api/board/health?window=3h');
    expect(status).toBe(400);
  });
});

describe('GET /api/reports/activity', () => {
  it('needs an actor', async () => {
    expect((await readFrom<unknown>(base, '/api/reports/activity')).status).toBe(400);
  });

  it('counts an actor by hand, and brackets their events into sessions', async () => {
    const { status, body } = await readFrom<ActivityReport>(base, '/api/reports/activity?actor=Ada%20Quasar&gap=30&lead=15&offsetMinutes=0');
    expect(status).toBe(200);
    // Ada moved T-1 (10h ago), T-2 (5d ago) and T-3 (100m ago).
    expect(body.total).toBe(3);
    expect(body.kinds).toEqual([{ kind: 'status_changed', count: 3 }]);
    expect(body.issues.map((entry) => entry.issue.key)).toEqual(['T-3', 'T-1', 'T-2']);
    expect(body.events.map((event) => event.issueKey)).toEqual(['T-3', 'T-1', 'T-2']);
    expect(body.truncated).toBe(false);
    expect(body.bucket).toBe('day');
    // Three events, each far from the next: three sessions, each worth the lead.
    expect(body.sessions.map((session) => session.estimatedMinutes)).toEqual([15, 15, 15]);
    expect(body.estimate).toEqual({ sessions: 3, minutes: 45, gapMinutes: 30, leadMinutes: 15, windowDays: 7 });
  });

  it('draws a bucket for every day of the range, empty ones too', async () => {
    const { body } = await readFrom<ActivityReport>(base, `/api/reports/activity?actor=Ada%20Quasar&from=${iso(3 * DAY)}&offsetMinutes=0`);
    expect(body.series).toHaveLength(4);
    expect(body.series.reduce((sum, point) => sum + point.events, 0)).toBe(2);
  });
});

describe('GET /api/reports/changelog', () => {
  const closed: DemoState = {
    ...base,
    issues: issuesOf([
      { key: 'T-1', type: 'epic', title: 'E', statusId: done, createdAt: before(10 * DAY), closedAt: before(2 * DAY) },
      { key: 'T-2', type: 'story', title: 'S', statusId: done, parentKey: 'T-1', createdAt: before(10 * DAY), closedAt: before(2 * DAY) },
      { key: 'T-3', type: 'bug', title: 'B', statusId: done, createdAt: before(10 * DAY), closedAt: before(1 * DAY) },
    ]),
  };

  it('groups a closed epic into its bucket, newest bucket first', async () => {
    const { status, body } = await readFrom<ChangelogReport>(closed, '/api/reports/changelog?bucket=day&level=epic&loose=true&offsetMinutes=0');
    expect(status).toBe(200);
    expect(body.buckets.map((bucket) => bucket.groups.map((group) => group.epic.key))).toEqual([[], ['T-1']]);
    expect(body.buckets[0].loose.map((entry) => entry.key)).toEqual(['T-3']);
    expect(body.buckets[1].groups[0]).toMatchObject({ closedHere: true, descendantCount: 1, stories: [] });
  });

  describe('with work tickets', () => {
    const work: DemoState = {
      ...base,
      issues: issuesOf([
        { key: 'T-1', type: 'work', title: 'Tree', statusId: done, createdAt: before(10 * DAY), closedAt: before(2 * DAY) },
        { key: 'T-2', type: 'work', title: 'Inner', statusId: done, parentKey: 'T-1', createdAt: before(10 * DAY), closedAt: before(2 * DAY) },
        { key: 'T-3', type: 'work', title: 'Leaf', statusId: done, parentKey: 'T-2', createdAt: before(10 * DAY), closedAt: before(2 * DAY) },
        { key: 'T-4', type: 'work', title: 'Alone', statusId: done, createdAt: before(10 * DAY), closedAt: before(1 * DAY) },
        { key: 'T-5', type: 'bug', title: 'Bug', statusId: done, parentKey: 'T-1', createdAt: before(10 * DAY), closedAt: before(1 * DAY) },
      ]),
    };

    it('lists a closed top-level work ticket with children as an epic, and one with none under loose', async () => {
      const { body } = await readFrom<ChangelogReport>(work, '/api/reports/changelog?bucket=day&level=epic&loose=true&offsetMinutes=0');
      expect(body.buckets.flatMap((bucket) => bucket.groups.map((group) => group.epic.key))).toEqual(['T-1']);
      expect(body.buckets.flatMap((bucket) => bucket.loose.map((entry) => entry.key)).sort()).toEqual(['T-4', 'T-5']);
    });

    it('groups a closed work ticket with no children under the nearest work ticket above it at the story level', async () => {
      const { body } = await readFrom<ChangelogReport>(work, '/api/reports/changelog?bucket=week&level=story&offsetMinutes=0');
      const groups = body.buckets.flatMap((bucket) => bucket.groups);
      expect(groups.map((group) => [group.epic.key, group.stories.map((story) => story.key)])).toEqual([
        ['T-1', []],
        ['T-2', ['T-3']],
      ]);
    });
  });

  it('lists the stories beneath at the story level, and no loose work', async () => {
    const { body } = await readFrom<ChangelogReport>(closed, '/api/reports/changelog?bucket=week&level=story&loose=true&offsetMinutes=0');
    expect(body.buckets.flatMap((bucket) => bucket.loose)).toEqual([]);
    const groups = body.buckets.flatMap((bucket) => bucket.groups);
    expect(groups.map((group) => [group.epic.key, group.stories.map((story) => story.key)])).toEqual([['T-1', ['T-2']]]);
  });
});

/** `state` with the tickets named given a category, the rest left as filed. */
function categorised(state: DemoState, categories: Record<string, 'feature' | 'bug' | 'none'>): DemoState {
  return { ...state, issues: state.issues.map((issue) => (issue.key in categories ? { ...issue, category: categories[issue.key] } : issue)) };
}

describe('GET /api/reports/consumption', () => {
  const sessions = withSessions(base, [
    ['T-1', sessionOf(1, 5 * DAY, 10)],
    ['T-2', sessionOf(2, 1 * DAY, 30)],
    ['T-3', sessionOf(3, 2 * HOUR, 5)],
  ]);

  it('adds up an epic with the stories beneath it, and leaves out what consumed nothing', async () => {
    const { status, body } = await readFrom<ConsumptionReport>(sessions, '/api/reports/consumption?type=all&limit=10');
    expect(status).toBe(200);
    expect(body.matched).toBe(3);
    expect(body.rows.map((row) => [row.key, row.totals.sessions, row.parentKey])).toEqual([
      ['T-3', 1, null],
      ['T-1', 2, null],
      ['T-2', 1, 'T-1'],
    ]);
    expect(body.totals.sessions).toBe(3);
    expect(body.history.totals.sessions).toBe(3);
  });

  it('lists a work ticket with children under the epic type, one with none only under work, and stories alone under story', async () => {
    const tree = withSessions(
      {
        ...base,
        issues: issuesOf([
          { key: 'T-1', type: 'work', title: 'Tree', statusId: doing, createdAt: before(10 * DAY) },
          { key: 'T-2', type: 'task', title: 'Leaf', statusId: doing, parentKey: 'T-1', createdAt: before(10 * DAY) },
          { key: 'T-3', type: 'work', title: 'Alone', statusId: doing, createdAt: before(10 * DAY) },
          { key: 'T-4', type: 'story', title: 'Story', statusId: doing, createdAt: before(10 * DAY) },
        ]),
      },
      [
        ['T-2', sessionOf(1, 1 * DAY, 10)],
        ['T-3', sessionOf(2, 1 * DAY, 10)],
        ['T-4', sessionOf(3, 1 * DAY, 10)],
      ],
    );
    const keys = async (type: string): Promise<string[]> =>
      (await readFrom<ConsumptionReport>(tree, `/api/reports/consumption?type=${type}`)).body.rows.map((row) => row.key).sort();
    expect(await keys('epic')).toEqual(['T-1']);
    expect(await keys('work')).toEqual(['T-1', 'T-3']);
    expect(await keys('story')).toEqual(['T-4']);
  });

  it('counts only the sessions of tickets in the category: a row keeps its descendants and loses its own', async () => {
    const filed = categorised(sessions, { 'T-1': 'feature', 'T-2': 'bug', 'T-3': 'bug' });
    const { body } = await readFrom<ConsumptionReport>(filed, '/api/reports/consumption?type=all&limit=10&category=bug');

    expect(body.rows.map((row) => [row.key, row.totals.sessions])).toEqual([
      ['T-3', 1],
      ['T-1', 1],
      ['T-2', 1],
    ]);
    expect(body.totals.sessions).toBe(2);
    expect(body.history.totals.sessions).toBe(2);
  });

  it('leaves a row out when none of its sessions are in the category', async () => {
    const filed = categorised(sessions, { 'T-1': 'feature', 'T-2': 'feature', 'T-3': 'bug' });
    const { body } = await readFrom<ConsumptionReport>(filed, '/api/reports/consumption?type=all&limit=10&category=bug');

    expect(body.rows.map((row) => row.key)).toEqual(['T-3']);
  });

  it('reads a bug type set to none as a bug, and a word it does not know as no filter', async () => {
    const withBug = { ...base, issues: [...base.issues, ...issuesOf([{ key: 'T-4', type: 'bug', title: 'B', statusId: doing, createdAt: before(10 * DAY) }])] };
    const filed = withSessions(categorised(withBug, { 'T-1': 'none', 'T-4': 'none' }), [
      ['T-1', sessionOf(1, 5 * DAY, 10)],
      ['T-2', sessionOf(2, 1 * DAY, 30)],
      ['T-3', sessionOf(3, 2 * HOUR, 5)],
      ['T-4', sessionOf(4, 3 * HOUR, 5)],
    ]);

    const bug = await readFrom<ConsumptionReport>(filed, '/api/reports/consumption?type=all&limit=10&category=bug');
    expect(bug.body.rows.map((row) => row.key)).toEqual(['T-4']);
    expect(bug.body.totals.sessions).toBe(1);

    const none = await readFrom<ConsumptionReport>(filed, '/api/reports/consumption?type=all&limit=10&category=none');
    expect(none.body.rows.map((row) => row.key).sort()).toEqual(['T-1', 'T-2', 'T-3']);

    const unknown = await readFrom<ConsumptionReport>(filed, '/api/reports/consumption?type=all&limit=10&category=chore');
    expect(unknown.body.totals.sessions).toBe(4);
  });

  it('ranks by tokens and caps at the limit, counting what matched before the cap', async () => {
    const { body } = await readFrom<ConsumptionReport>(sessions, '/api/reports/consumption?type=all&sort=tokens&limit=1');
    expect(body.rows.map((row) => row.key)).toEqual(['T-1']);
    expect(body.matched).toBe(3);
  });
});

describe('the reports over the sample', () => {
  const state = createDemoState(NOW);
  const day = (ms: number): string => new Date(NOW.getTime() - ms).toISOString();
  const paths = [
    '/api/reports/timeline',
    '/api/reports/cumulative-flow',
    '/api/board/health',
    '/api/reports/activity?actor=Ada%20Quasar&gap=30&lead=15&offsetMinutes=0',
    '/api/reports/changelog?level=story&offsetMinutes=0',
    '/api/reports/consumption?limit=100&offsetMinutes=0',
  ];

  it.each(paths)('%s answers for the default range and for the last 30 days', async (path) => {
    expect((await readFrom<unknown>(state, path)).status).toBe(200);
    const joiner = path.includes('?') ? '&' : '?';
    const last30 = `${path}${path.includes('board/health') ? '' : `${joiner}from=${day(30 * DAY)}&to=${NOW.toISOString()}`}`;
    expect((await readFrom<unknown>(state, last30)).status).toBe(200);
  });

  it('counts no negative flow, and each point holds the issues that existed then', async () => {
    const { body } = await readFrom<CumulativeFlow>(state, `/api/reports/cumulative-flow?from=${day(30 * DAY)}`);
    expect(body.points.length).toBeGreaterThan(1);
    for (const point of body.points) {
      expect(point.counts.every((count) => count >= 0)).toBe(true);
      const existed = state.issues.filter((issue) => Date.parse(issue.createdAt) <= Date.parse(point.at)).length;
      expect(
        point.counts.reduce((sum, count) => sum + count, 0),
        point.at,
      ).toBe(existed);
      expect(point.projectCounts.reduce((sum, count) => sum + count, 0)).toBe(existed);
    }
  });

  it('shows the sample at work: epics on the timeline, something in flight, sessions consumed', async () => {
    const timeline = await readFrom<Timeline>(state, '/api/reports/timeline');
    expect(timeline.body.epics.length).toBeGreaterThan(0);
    const health = await readFrom<BoardHealth>(state, '/api/board/health');
    expect(health.body.bars).toHaveLength(24);
    const consumption = await readFrom<ConsumptionReport>(state, `/api/reports/consumption?from=${day(30 * DAY)}`);
    expect(consumption.body.rows.length).toBeGreaterThan(0);
  });
});

describe('GET /api/reports/rework', () => {
  it('answers a row for the project and one for the board, beside a window of the same length before', async () => {
    const { status, body } = await readFrom<Rework>(createDemoState(NOW), '/api/reports/rework');

    expect(status).toBe(200);
    expect(body.projects).toHaveLength(1);
    expect(body.board.key).toBeNull();
    expect(Date.parse(body.to) - Date.parse(body.from)).toBe(Date.parse(body.previousTo) - Date.parse(body.previousFrom));
    expect(body.previousTo).toBe(body.from);
  });

  it('reads nothing for a project that is not there', async () => {
    const { body } = await readFrom<Rework>(createDemoState(NOW), '/api/reports/rework?projectId=9999');

    expect(body.projects).toEqual([]);
    expect(body.board.current.ticketsDone).toBe(0);
  });
});

describe('GET /api/reports/cumulative-flow by category', () => {
  const total = (points: CumulativeFlow['points']): number => points[points.length - 1].counts.reduce((sum, n) => sum + n, 0);

  it('counts only the tickets in the category', async () => {
    const filed = categorised(base, { 'T-1': 'feature', 'T-2': 'bug', 'T-3': 'bug' });
    const all = await readFrom<CumulativeFlow>(filed, '/api/reports/cumulative-flow');
    const bugs = await readFrom<CumulativeFlow>(filed, '/api/reports/cumulative-flow?category=bug');
    const features = await readFrom<CumulativeFlow>(filed, '/api/reports/cumulative-flow?category=feature');

    expect(total(all.body.points)).toBe(3);
    expect(total(bugs.body.points)).toBe(2);
    expect(total(features.body.points)).toBe(1);
  });

  it('counts a bug type set to none as a bug, and leaves it out of none', async () => {
    const withBug = { ...base, issues: [...base.issues, ...issuesOf([{ key: 'T-4', type: 'bug', title: 'B', statusId: doing, createdAt: before(10 * DAY) }])] };
    const filed = categorised(withBug, { 'T-4': 'none' });
    const bugs = await readFrom<CumulativeFlow>(filed, '/api/reports/cumulative-flow?category=bug');
    const none = await readFrom<CumulativeFlow>(filed, '/api/reports/cumulative-flow?category=none');

    expect(total(bugs.body.points)).toBe(1);
    expect(total(none.body.points)).toBe(3);
  });

  it('has no points where nothing is in the category', async () => {
    const filed = categorised(base, { 'T-1': 'feature', 'T-2': 'feature', 'T-3': 'feature' });
    const { body } = await readFrom<CumulativeFlow>(filed, '/api/reports/cumulative-flow?category=bug');

    expect(body.points).toEqual([]);
  });
});

describe('GET /api/reports/time-split', () => {
  const REASON_ORDER = ['agent', 'person', 'dependency', 'wip', 'build', 'train', 'runner'];
  const wide = `from=${encodeURIComponent(before(60 * DAY))}`;

  it('answers every ticket with seconds that add up to its span, and seven reasons in order on every row', async () => {
    const { status, body } = await readFrom<TimeSplit>(createDemoState(NOW), `/api/reports/time-split?${wide}`);

    expect(status).toBe(200);
    expect(body.tickets.length).toBeGreaterThan(0);
    for (const ticket of body.tickets) {
      const span = (Date.parse(ticket.spanEnd) - Date.parse(ticket.spanStart)) / 1000;
      expect(Object.keys(ticket.seconds)).toEqual(REASON_ORDER);
      expect(Object.values(ticket.seconds).reduce((sum, n) => sum + n, 0)).toBe(Math.round(span));
    }
    for (const row of [...body.projects, body.board]) expect(row.reasons.map((r) => r.reason)).toEqual(REASON_ORDER);
    expect(body.board.key).toBeNull();
    expect(body.board.tickets).toBe(body.tickets.length);
  });

  it('answers the tickets oldest finish first', async () => {
    const { body } = await readFrom<TimeSplit>(createDemoState(NOW), `/api/reports/time-split?${wide}`);
    const ends = body.tickets.map((ticket) => Date.parse(ticket.spanEnd));

    expect(ends).toEqual([...ends].sort((a, b) => a - b));
  });

  it('narrows to the projects asked for', async () => {
    const state = createDemoState(NOW);
    const none = await readFrom<TimeSplit>(state, `/api/reports/time-split?${wide}&projectId=9999`);
    expect(none.body.projects).toEqual([]);
    expect(none.body.tickets).toEqual([]);
    expect(none.body.board.tickets).toBe(0);
    expect(none.body.board.reasons.map((r) => r.medianHours)).toEqual(Array(7).fill(null));

    const mine = await readFrom<TimeSplit>(state, `/api/reports/time-split?${wide}&projectId=${state.project.id}`);
    expect(mine.body.projects).toHaveLength(1);
    expect(mine.body.projects[0].projectId).toBe(state.project.id);
  });

  it('narrows to a category, and the three add up to every ticket', async () => {
    const all = await readFrom<TimeSplit>(createDemoState(NOW), `/api/reports/time-split?${wide}`);
    const counts = await Promise.all(
      ['feature', 'bug', 'none'].map(async (category) => {
        const { body } = await readFrom<TimeSplit>(createDemoState(NOW), `/api/reports/time-split?${wide}&category=${category}`);
        return body.tickets.length;
      }),
    );

    expect(counts.reduce((sum, n) => sum + n, 0)).toBe(all.body.tickets.length);
    expect(Math.max(...counts)).toBeLessThanOrEqual(all.body.tickets.length);
  });

  it('narrows to a type', async () => {
    const all = await readFrom<TimeSplit>(createDemoState(NOW), `/api/reports/time-split?${wide}`);
    const epics = await readFrom<TimeSplit>(createDemoState(NOW), `/api/reports/time-split?${wide}&type=epic`);

    expect(epics.body.tickets.length).toBeLessThan(all.body.tickets.length);
  });

  it('charges the time a finished ticket was parked to no reason, and leaves out one parked the whole way', async () => {
    const priority = (id: number, agoMs: number, from: string, to: string): IssueEvent => ({
      id, actor: 'Ada Quasar', kind: 'priority_changed', payload: { from, to }, at: before(agoMs),
    });
    // The demo's WIP section is the sample's own two columns, so this state stands on the sample's columns. One
    // story, in progress from ten hours ago and done from one hour ago: nine hours.
    const sample = createDemoState(NOW);
    const parked = (events: IssueEvent[]): DemoState => ({
      ...base,
      statuses: sample.statuses,
      issues: issuesOf([{ key: 'T-2', type: 'story', title: 'S', statusId: STATUS.done, createdAt: before(10 * DAY), createdBy: 'Bo Perigee' }]),
      events: {
        'T-2': newestFirst([
          move(1, 10 * HOUR, STATUS.todo, STATUS.inProgress, 'Ada Quasar'),
          move(2, HOUR, STATUS.inProgress, STATUS.done, 'Hatch'),
          ...events,
        ]),
      },
      questions: [],
    });
    const seconds = async (events: IssueEvent[]): Promise<number[]> => {
      const { body } = await readFrom<TimeSplit>(parked(events), `/api/reports/time-split?${wide}`);
      return body.tickets.map((ticket) => Object.values(ticket.seconds).reduce((sum, n) => sum + n, 0));
    };

    expect(await seconds([])).toEqual([(9 * HOUR) / 1000]);

    // Paused from four hours ago to two: two hours out of the nine.
    const resumed = [priority(101, 4 * HOUR, 'inherit', 'paused'), priority(102, 2 * HOUR, 'paused', 'inherit')];
    expect(await seconds(resumed)).toEqual([(7 * HOUR) / 1000]);

    expect(await seconds([priority(101, 6 * DAY, 'inherit', 'paused')])).toEqual([]);
  });
});

describe('GET /api/reports/time-split/weeks', () => {
  it('answers twelve weeks, oldest first, the current one last and unfinished', async () => {
    const { status, body } = await readFrom<WaitWeeks>(createDemoState(NOW), '/api/reports/time-split/weeks');

    expect(status).toBe(200);
    expect(body.weeks).toHaveLength(12);
    expect(body.weeks.map((w) => w.finished)).toEqual([...Array(11).fill(true), false]);
    for (const w of body.weeks) expect(new Date(w.from).getUTCDay()).toBe(1);
    for (let i = 1; i < 12; i++) expect(body.weeks[i].from).toBe(body.weeks[i - 1].to);
  });

  it('counts in a week what the time split asked for that week counts', async () => {
    const state = createDemoState(NOW);
    const { body } = await readFrom<WaitWeeks>(state, '/api/reports/time-split/weeks');

    for (const week of body.weeks.filter((w) => w.finished)) {
      const split = await readFrom<TimeSplit>(state, `/api/reports/time-split?from=${week.from}&to=${week.to}`);
      expect(week.tickets).toBe(split.body.board.tickets);
      expect(week.personHours).toBe(split.body.board.reasons[1].totalHours);
    }
  });
});

describe('GET /api/reports/wip', () => {
  it('answers two slices, each stepped the same as the top-level steps, with load + parked at the end as the board counts today', async () => {
    const state = createDemoState(NOW);
    const { status, body } = await readFrom<WipReport>(state, '/api/reports/wip');

    expect(status).toBe(200);
    expect(body.stepMinutes).toBe(1440);
    expect(body.steps).toHaveLength(7);
    expect(body.slices).toHaveLength(2);
    for (const slice of body.slices) expect(slice.steps).toHaveLength(body.steps.length);

    const wipIds = new Set(state.statuses.filter((status) => status.isWip).map((status) => status.id));
    const countOf = (types: string[]) =>
      state.issues.filter((issue) => types.includes(issue.type) && wipIds.has(issue.statusId)).length;

    const [storiesAndBugs, epics] = body.slices;
    const lastStories = storiesAndBugs.steps[storiesAndBugs.steps.length - 1];
    expect(lastStories.load + lastStories.parked).toBe(countOf(['story', 'bug']));

    const lastEpics = epics.steps[epics.steps.length - 1];
    expect(lastEpics.load + lastEpics.parked).toBe(countOf(['epic']));
    expect(lastEpics.perRunner).toBe(2);
    expect(lastEpics.runners).toBe(state.runners.length);
    expect(lastEpics.limit).toBe(2 * state.runners.length);
  });

  it('is hourly up to forty-eight hours and daily past it', async () => {
    const hourly = await readFrom<WipReport>(createDemoState(NOW), `/api/reports/wip?from=${encodeURIComponent(before(2 * HOUR))}`);
    expect(hourly.body.stepMinutes).toBe(60);

    const daily = await readFrom<WipReport>(createDemoState(NOW), '/api/reports/wip');
    expect(daily.body.stepMinutes).toBe(1440);
  });
});

describe('GET /api/reports/decisions', () => {
  const answered = (id: number, askedAgo: number, answerAfter: number, author: string, authorKind: 'person' | 'key') => ({
    ...questionOf(id, 'D-1', askedAgo),
    answers: [
      {
        id: 900 + id,
        author,
        authorKind,
        body: 'Yes',
        kind: 'answer',
        answersId: id,
        options: null,
        createdAt: before(askedAgo - answerAfter),
        deliveredAt: null,
        answeredAfter: false,
      },
    ],
  });

  const decisionsState = {
    ...blankState(),
    issues: issuesOf([
      { key: 'D-1', type: 'task', title: 'Waiting on a person', statusId: COLUMN.review, pullRequestUrl: 'https://forge.example.com/x/pull/1' },
    ]),
    questions: [
      answered(1, 3 * DAY, 2 * HOUR, 'Ada', 'person'),
      answered(2, 2 * DAY, 4 * HOUR, 'Pipette', 'key'),
      questionOf(3, 'D-1', 1 * DAY),
    ],
  } as unknown as DemoState;

  it('answers a row for the project and one for the board, a bar a day over a week, with no limit the sample has none of', async () => {
    const { status, body } = await readFrom<DecisionsOwed>(createDemoState(NOW), '/api/reports/decisions');

    expect(status).toBe(200);
    expect(body.projects).toHaveLength(1);
    expect(body.board.key).toBeNull();
    expect(body.board.limit).toBeNull();
    expect(body.stepMinutes).toBe(1440);
    expect(body.board.steps).toHaveLength(7);
  });

  it('counts what was asked, answered and waited, and who answered', async () => {
    const { body } = await readFrom<DecisionsOwed>(decisionsState, '/api/reports/decisions');
    const { window } = body.board;

    expect(window.asked).toBe(3);
    expect(window.answered).toBe(2);
    expect(window.medianWaitSeconds).toBe(2 * 3600);
    expect(window.p90WaitSeconds).toBe(4 * 3600);
    expect(window.answeredBy).toEqual([
      { name: 'Ada', kind: 'person', count: 1 },
      { name: 'Pipette', kind: 'key', count: 1 },
    ]);
  });

  it('counts the asked questions by reason, five reasons then none, adding up to asked', async () => {
    const state = {
      ...decisionsState,
      questions: [
        { ...questionOf(1, 'D-1', 3 * DAY), reason: 'money' },
        { ...questionOf(2, 'D-1', 2 * DAY), reason: 'money' },
        { ...questionOf(3, 'D-1', 1 * DAY), reason: 'person-only' },
        questionOf(4, 'D-1', 1 * DAY),
        { ...questionOf(5, 'D-1', 30 * DAY), reason: 'user-sees' },
      ],
    } as unknown as DemoState;

    const { body } = await readFrom<DecisionsOwed>(state, '/api/reports/decisions');

    for (const row of [body.board, body.projects[0]]) {
      expect(row.window.reasons.map((r) => r.reason)).toEqual(['user-sees', 'money', 'privacy-law', 'hard-to-undo', 'person-only', null]);
      expect(row.window.reasons.map((r) => r.count)).toEqual([0, 2, 0, 0, 1, 1]);
      expect(row.window.reasons.reduce((sum, r) => sum + r.count, 0)).toBe(row.window.asked);
    }
  });

  it('counts the sample\u2019s questions by reason, with at least one that gave none', async () => {
    const { body } = await readFrom<DecisionsOwed>(createDemoState(NOW), '/api/reports/decisions');
    const { asked, reasons } = body.board.window;

    expect(reasons).toHaveLength(6);
    expect(reasons.reduce((sum, r) => sum + r.count, 0)).toBe(asked);
    expect(asked).toBeGreaterThan(0);
    expect(reasons[5]).toEqual({ reason: null, count: expect.any(Number) });
    expect(reasons[5].count).toBeGreaterThanOrEqual(1);
  });

  it('counts what was settled in the window, and how many of those were overturned', async () => {
    const settled = (id: number, settledAgo: number, overturnedAgo: number | null) => ({
      ...questionOf(id, 'D-1', settledAgo + HOUR),
      settledAt: before(settledAgo),
      overturnedAt: overturnedAgo === null ? null : before(overturnedAgo),
    });
    const state = {
      ...decisionsState,
      questions: [
        settled(1, 3 * DAY, null),
        settled(2, 2 * DAY, DAY),
        settled(3, DAY, null),
        settled(4, 30 * DAY, DAY),
      ],
    } as unknown as DemoState;

    const { body } = await readFrom<DecisionsOwed>(state, '/api/reports/decisions');

    expect([body.board.window.settled, body.board.window.overturned]).toEqual([3, 1]);
    expect([body.projects[0].window.settled, body.projects[0].window.overturned]).toEqual([3, 1]);
  });

  it('seeds the sample with settled and overturned questions, so the page shows both', async () => {
    const { body } = await readFrom<DecisionsOwed>(createDemoState(NOW), '/api/reports/decisions');

    expect(body.board.window.settled).toBe(2);
    expect(body.board.window.overturned).toBe(1);
  });

  it('reads a wait with nothing behind it as null', async () => {
    const { body } = await readFrom<DecisionsOwed>(blankState(), '/api/reports/decisions');

    expect(body.board.window.medianWaitSeconds).toBeNull();
    expect(body.board.window.p90WaitSeconds).toBeNull();
    expect(body.board.steps.every((step) => step.oldestWaitSeconds === null)).toBe(true);
  });

  it('stacks the open question and the pull request in review on the last step', async () => {
    const { body } = await readFrom<DecisionsOwed>(decisionsState, '/api/reports/decisions');
    const last = body.board.steps[body.board.steps.length - 1];

    expect(last.questions).toBe(1);
    expect(last.pullRequests).toBe(1);
    expect(last.oldestWaitSeconds).not.toBeNull();
  });

  it('leaves a paused issue out of the steps while it was paused, and the paused time out of every wait', async () => {
    const priority = (id: number, agoMs: number, from: string, to: string): IssueEvent => ({
      id, actor: 'Ada', kind: 'priority_changed', payload: { from, to }, at: before(agoMs),
    });
    // Paused for two of the four hours the second question waited, and again from twelve hours ago.
    const paused = {
      ...decisionsState,
      issues: decisionsState.issues.map((issue) => ({ ...issue, createdAt: before(5 * DAY), priorityOwn: 'paused' })),
      events: {
        'D-1': newestFirst([
          priority(80, 2 * DAY - HOUR, 'inherit', 'paused'),
          priority(81, 2 * DAY - 3 * HOUR, 'paused', 'inherit'),
          priority(82, 12 * HOUR, 'inherit', 'paused'),
        ]),
      },
    } as DemoState;

    const { body } = await readFrom<DecisionsOwed>(paused, '/api/reports/decisions');
    const { window, steps } = body.board;
    const [dayBefore, last] = steps.slice(-2);

    expect([window.asked, window.answered]).toEqual([3, 2]);
    expect([window.medianWaitSeconds, window.p90WaitSeconds]).toEqual([2 * 3600, 2 * 3600]);
    expect([dayBefore.questions, dayBefore.pullRequests, dayBefore.oldestWaitSeconds]).toEqual([1, 1, (4 * DAY - 2 * HOUR) / 1000]);
    expect([last.questions, last.pullRequests, last.oldestWaitSeconds]).toEqual([0, 0, null]);
  });

  it('reads nothing for a project that is not there', async () => {
    const { body } = await readFrom<DecisionsOwed>(createDemoState(NOW), '/api/reports/decisions?projectId=9999');

    expect(body.projects).toEqual([]);
    expect(body.board.window.asked).toBe(0);
  });
});
