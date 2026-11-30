import { describe, expect, it } from 'vitest';
import { epicBar, epicChip, epicSentence, epicServes, epicStand } from './ambitionEpics';
import { laneAxis, LEGEND } from './ambitionLanes';
import type { AmbitionProgressEpic, AmbitionReportRow, Status } from '../types';

/* Instants are written in UTC and read at an offset given by hand, so the
   figures are the same wherever the tests run. */

const NOW = new Date('2026-11-29T12:00:00Z');

const status = (id: number, name: string, opts: Partial<Status> = {}): Status => ({
  id,
  name,
  sortOrder: id,
  isTerminal: false,
  isDeferred: false,
  isWip: false,
  expressSkips: false,
  parentPulls: false,
  agentFiles: false,
  isImplementation: false,
  isProtected: false,
  mergesPullRequest: false,
  runnerTags: [],
  color: '#6b7280',
  ...opts,
});

/* Names that say nothing about order, so a rule that read them would fail. */
const INBOX = status(1, 'Zeta');
const TODO = status(2, 'Alpha');
const DOING = status(3, 'Mu', { isImplementation: true });
const REVIEW = status(4, 'Beta');
const DONE = status(5, 'Omega', { isTerminal: true });
const SHELF = status(6, 'Parked', { isDeferred: true });
const BOARD = [INBOX, TODO, DOING, REVIEW, DONE, SHELF];

const epic = (over: Partial<AmbitionProgressEpic> = {}): AmbitionProgressEpic => ({
  key: 'HA-10',
  title: 'Pay by card',
  filedOn: '2026-11-12',
  statusId: DOING.id,
  statusName: DOING.name,
  waitsOnPerson: false,
  why: null,
  serves: [],
  ...over,
});

const inColumn = (s: Status, over: Partial<AmbitionProgressEpic> = {}) =>
  epic({ statusId: s.id, statusName: s.name, ...over });

describe('where an epic stands', () => {
  it('is up next in a column before implementation', () => {
    expect(epicStand(inColumn(INBOX), BOARD)).toBe('next');
    expect(epicStand(inColumn(TODO), BOARD)).toBe('next');
  });

  it('is building in the implementation column', () => {
    expect(epicStand(inColumn(DOING), BOARD)).toBe('building');
  });

  it('is in review in a column after implementation', () => {
    expect(epicStand(inColumn(REVIEW), BOARD)).toBe('review');
  });

  it('is waiting on a person in each of those, first', () => {
    for (const column of [TODO, DOING, REVIEW]) {
      expect(epicStand(inColumn(column, { waitsOnPerson: true }), BOARD)).toBe('waiting');
    }
  });

  it('reads the flag and the order, never a name', () => {
    const renamed = [INBOX, TODO, { ...DOING, name: 'In Review' }, { ...REVIEW, name: 'To Do' }, DONE];

    expect(epicStand(inColumn(DOING), renamed)).toBe('building');
    expect(epicStand(inColumn(REVIEW), renamed)).toBe('review');
    expect(epicStand(inColumn(TODO), renamed)).toBe('next');
  });

  it('falls back to the column before review on a board with none ticked', () => {
    const unticked = [INBOX, TODO, { ...DOING, isImplementation: false }, REVIEW, DONE];

    expect(epicStand(inColumn(DOING), unticked)).toBe('building');
    expect(epicStand(inColumn(TODO), unticked)).toBe('next');
    expect(epicStand(inColumn(REVIEW), unticked)).toBe('review');
  });

  it('is up next on a board with no implementation column, and for a column not on the board', () => {
    expect(epicStand(inColumn(TODO), [INBOX])).toBe('next');
    expect(epicStand(inColumn(INBOX), [])).toBe('next');
    expect(epicStand(inColumn(SHELF), BOARD)).toBe('next');
    expect(epicStand(epic({ statusId: 99 }), BOARD)).toBe('next');
  });

  it('still says waiting where the board has no implementation column', () => {
    expect(epicStand(epic({ waitsOnPerson: true }), [])).toBe('waiting');
  });
});

describe('the chip words', () => {
  it('are the client four', () => {
    expect(epicChip(epic(), 'waiting', 'client')).toBe('Waiting on a decision');
    expect(epicChip(epic(), 'building', 'client')).toBe('Building');
    expect(epicChip(epic(), 'review', 'client')).toBe('In review');
    expect(epicChip(epic(), 'next', 'client')).toBe('Up next');
  });

  it('are the column own name for the team, or that it waits on a person', () => {
    expect(epicChip(inColumn(TODO), 'next', 'team')).toBe('Alpha');
    expect(epicChip(inColumn(DOING), 'building', 'team')).toBe('Mu');
    expect(epicChip(inColumn(REVIEW), 'review', 'team')).toBe('Beta');
    expect(epicChip(inColumn(REVIEW), 'waiting', 'team')).toBe('Waiting on a person');
  });
});

describe('what an epic serves', () => {
  it('lists the capabilities in order, with their number', () => {
    expect(epicServes(epic({ serves: [4, 1] }), 'client')).toBe('serves #1, #4');
    expect(epicServes(epic({ serves: [2] }), 'team')).toBe('serves #2');
  });

  it('says nothing for the client and that none is served for the team', () => {
    expect(epicServes(epic(), 'client')).toBeNull();
    expect(epicServes(epic(), 'team')).toBe('serves no capability yet');
  });
});

describe('the bar', () => {
  const row = {
    progress: { startedAt: '2026-11-03T09:00:00Z', now: { likely: null }, atStart: { likely: null } },
    finishedOn: null,
  } as unknown as AmbitionReportRow;
  const scale = laneAxis([row], NOW, 0);

  it('runs from the day it was filed to today, and says so', () => {
    const bar = epicBar(epic(), 'building', 'client', scale, NOW, 0);

    expect(bar.cut).toBe(false);
    expect(bar.x).toBeGreaterThan(0);
    expect(bar.x + bar.width).toBeCloseTo(((NOW.getTime() - scale.from) / (scale.to - scale.from)) * 100, 5);
    expect(bar.words).toBe('Building · filed 12 Nov');
  });

  it('uses the team words in the tooltip', () => {
    expect(epicBar(inColumn(REVIEW, { waitsOnPerson: true }), 'waiting', 'team', scale, NOW, 0).words).toBe(
      'Waiting on a person · filed 12 Nov',
    );
  });

  it('is cut at the left edge where it was filed before the axis starts', () => {
    const bar = epicBar(epic({ filedOn: '2025-01-05' }), 'next', 'client', scale, NOW, 0);

    expect(bar.x).toBe(0);
    expect(bar.cut).toBe(true);
    expect(bar.width).toBeGreaterThan(0);
    expect(bar.words).toBe('Up next · filed 5 Jan 2025');
  });

  it('is not cut where it was filed on the first day of the axis', () => {
    const first = new Date(scale.from).toISOString().slice(0, 10);

    expect(epicBar(epic({ filedOn: first }), 'next', 'client', scale, NOW, 0).cut).toBe(false);
  });

  it('is never a negative width for an epic filed today', () => {
    const bar = epicBar(epic({ filedOn: '2026-11-29' }), 'next', 'client', scale, NOW, 0);

    expect(bar.width).toBeGreaterThanOrEqual(0);
    expect(bar.words).toBe('Up next · filed 29 Nov');
  });
});

describe('the sentence', () => {
  it('names the title, the state, what it serves and the day it was filed', () => {
    expect(epicSentence(epic({ serves: [1, 4] }), 'building', 'client', NOW, 0)).toBe(
      'Open epic: Pay by card. Building. Serves #1, #4. Filed 12 Nov.',
    );
  });

  it('adds the key for the team, and says where it serves nothing', () => {
    expect(epicSentence(inColumn(TODO), 'next', 'team', NOW, 0)).toBe(
      'Open epic: Pay by card (HA-10). Alpha. Serves no capability yet. Filed 12 Nov.',
    );
  });
});

describe('the legend', () => {
  it('names an open epic after the run', () => {
    const marks = LEGEND.map((entry) => entry.mark);

    expect(marks.indexOf('epic')).toBe(marks.indexOf('run') + 1);
    expect(LEGEND.find((entry) => entry.mark === 'epic')?.words).toBe('An open epic');
  });
});
