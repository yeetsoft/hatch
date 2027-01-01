import { describe, expect, it } from 'vitest';
import type { Attention, Ballot, IssueEvent, IssueRollup, Plan, Rollup } from '../../../types';
import { createDemoState } from '../state';
import { before, blankState, COLUMN, HOUR, issuesOf, NOW, questionOf, readFrom } from './smallState';

/* An ambition holds epic E1. E1 holds a story S1 (a done task T1 and an open
   task T2), a story S2 in review, and an epic E2 with one open task T3. A story
   L1 with two done tasks hangs under nothing. */
const state = {
  ...blankState(),
  issues: issuesOf([
    { key: 'T-1', type: 'ambition', title: 'Ambition', statusId: COLUMN.doing },
    { key: 'T-2', type: 'epic', title: 'E1', statusId: COLUMN.doing, parentKey: 'T-1' },
    { key: 'T-3', type: 'story', title: 'S1', statusId: COLUMN.doing, parentKey: 'T-2', description: 'one\ntwo\nthree\nfour' },
    { key: 'T-4', type: 'task', title: 'T1', statusId: COLUMN.done, parentKey: 'T-3' },
    { key: 'T-5', type: 'task', title: 'T2', statusId: COLUMN.todo, parentKey: 'T-3' },
    { key: 'T-6', type: 'story', title: 'S2', statusId: COLUMN.review, parentKey: 'T-2' },
    { key: 'T-7', type: 'epic', title: 'E2', statusId: COLUMN.todo, parentKey: 'T-2' },
    { key: 'T-8', type: 'task', title: 'T3', statusId: COLUMN.todo, parentKey: 'T-7' },
    { key: 'T-9', type: 'story', title: 'L1', statusId: COLUMN.doing },
    { key: 'T-10', type: 'task', title: 'L1a', statusId: COLUMN.done, parentKey: 'T-9' },
    { key: 'T-11', type: 'task', title: 'L1b', statusId: COLUMN.done, parentKey: 'T-9' },
  ]),
  questions: [questionOf(1, 'T-6', 1 * HOUR), questionOf(2, 'T-3', 5 * HOUR)],
};

describe('GET /api/plan', () => {
  it('counts an epic by hand: its leaves, what is done, what waits and where each stands', async () => {
    const { body } = await readFrom<Plan>(state, '/api/plan');
    expect(body.epics.map((entry) => entry.issue.key)).toEqual(['T-2']);
    const [top] = body.epics;
    // Leaves: T1, T2, S2 (no children) and T3 under E2.
    expect(top.rollup).toEqual({
      leaves: 4,
      done: 1,
      waiting: 2,
      slices: [
        { statusId: COLUMN.todo, count: 2 },
        { statusId: COLUMN.review, count: 1 },
        { statusId: COLUMN.done, count: 1 },
      ],
    });
    expect(top.isLeaf).toBe(false);
  });

  it('draws an epic under another once, beneath it, and not again at the top', async () => {
    const { body } = await readFrom<Plan>(state, '/api/plan');
    expect(body.epics[0].children.map((entry) => entry.issue.key)).toEqual(['T-7']);
    expect(body.epics[0].children[0].rollup).toEqual({ leaves: 1, done: 0, waiting: 0, slices: [{ statusId: COLUMN.todo, count: 1 }] });
    expect(body.epics[0].children[0].isLeaf).toBe(false);
  });

  it('counts what hangs under no epic as loose, and nothing under an epic or an ambition', async () => {
    const { body } = await readFrom<Plan>(state, '/api/plan');
    expect(body.loose).toEqual({ leaves: 2, done: 2, waiting: 0, slices: [{ statusId: COLUMN.done, count: 2 }] });
  });

  it('narrows to a project, and has nothing for one that holds none', async () => {
    const { body } = await readFrom<Plan>(state, '/api/plan?projectId=99');
    expect(body.epics).toEqual([]);
    expect(body.loose.leaves).toBe(0);
  });

  it('sees a change to the state in the next read', async () => {
    const moved = { ...state, issues: state.issues.map((issue) => (issue.key === 'T-5' ? { ...issue, statusId: COLUMN.done } : issue)) };
    const { body } = await readFrom<Plan>(moved, '/api/plan');
    expect(body.epics[0].rollup.done).toBe(2);
  });
});

describe('GET /api/plan and work tickets', () => {
  /* Work W1 holds work W2, which holds work W3, and a childless work W4. Epic
     E1 holds a childless work W5. A parentless story S holds epic E2 and work
     W6, each with one task. A childless work W7 hangs under nothing. */
  const trees = {
    ...blankState(),
    issues: issuesOf([
      { key: 'T-1', type: 'work', title: 'W1', statusId: COLUMN.doing },
      { key: 'T-2', type: 'work', title: 'W2', statusId: COLUMN.doing, parentKey: 'T-1' },
      { key: 'T-3', type: 'work', title: 'W3', statusId: COLUMN.done, parentKey: 'T-2' },
      { key: 'T-4', type: 'epic', title: 'E1', statusId: COLUMN.doing },
      { key: 'T-5', type: 'work', title: 'W5', statusId: COLUMN.todo, parentKey: 'T-4' },
      { key: 'T-6', type: 'story', title: 'S', statusId: COLUMN.doing },
      { key: 'T-7', type: 'epic', title: 'E2', statusId: COLUMN.todo, parentKey: 'T-6' },
      { key: 'T-8', type: 'task', title: 'E2a', statusId: COLUMN.todo, parentKey: 'T-7' },
      { key: 'T-9', type: 'work', title: 'W6', statusId: COLUMN.todo, parentKey: 'T-6' },
      { key: 'T-10', type: 'task', title: 'W6a', statusId: COLUMN.todo, parentKey: 'T-9' },
      { key: 'T-11', type: 'work', title: 'W7', statusId: COLUMN.review },
    ]),
  };
  type Drawn = [string, Drawn[]];
  const drawn = (entries: Plan['epics']): Drawn[] => entries.map((entry) => [entry.issue.key, drawn(entry.children)]);

  it('draws a work ticket with children once, nested, and a childless one never', async () => {
    const { body } = await readFrom<Plan>(trees, '/api/plan');
    expect(drawn(body.epics)).toEqual([
      ['T-1', [['T-2', []]]],
      ['T-4', []],
    ]);
  });

  it('counts every leaf once, a row under a parentless story with the loose work', async () => {
    const { body } = await readFrom<Plan>(trees, '/api/plan');
    expect(body.epics.map((entry) => entry.rollup.leaves)).toEqual([1, 1]);
    // E2's task, W6's task and W7.
    expect(body.loose.leaves).toBe(3);
  });
});

describe('GET /api/ballot and parked issues', () => {
  const paused = (id: number, agoMs: number, from: string, to: string): IssueEvent => ({
    id, actor: 'Ada Quasar', kind: 'priority_changed', payload: { from, to }, at: before(agoMs),
  });

  it('leaves out a parked issue’s question', async () => {
    const parked = { ...state, issues: state.issues.map((issue) => (issue.key === 'T-6' ? { ...issue, priorityOwn: 'paused' as const } : issue)) };
    const { body } = await readFrom<Ballot>(parked, '/api/ballot');
    expect(body.questions.map((entry) => entry.question.id)).toEqual([2]);
  });

  it('brings a parked question back once its day has come, after the open ones, and counts it on the Ballot’s row', async () => {
    const parked = {
      ...state,
      issues: state.issues.map((issue) => (issue.key === 'T-6' ? { ...issue, priorityOwn: 'paused' as const } : issue)),
      comments: { 'T-6': [{ id: 1, kind: 'question' as const, author: 'Pipette', body: '?', createdAt: before(HOUR), answersId: null }] },
      lookAgain: { 'T-6': before(24 * HOUR).slice(0, 10) },
    } as unknown as typeof state;

    const { body } = await readFrom<Ballot>(parked, '/api/ballot');

    expect(body.questions.map((entry) => [entry.question.id, entry.lookAgain?.key ?? null, entry.lookAgain?.under ?? null])).toEqual([
      [2, null, null],
      [1, 'T-6', 0],
    ]);
    expect((await readFrom<Attention>(parked, '/api/attention')).body.parkedOnBallot).toBe(1);

    const later = { ...parked, lookAgain: { 'T-6': '2999-01-01' } };
    expect((await readFrom<Ballot>(later, '/api/ballot')).body.questions.map((entry) => entry.question.id)).toEqual([2]);
    expect((await readFrom<Attention>(later, '/api/attention')).body.parkedOnBallot).toBe(0);
  });

  it('sends the time a question’s issue was paused since it was asked', async () => {
    // T-3's question was asked 5h ago; it was paused from 4h ago to 1h ago.
    const resumed = { ...state, events: { 'T-3': [paused(1, 4 * HOUR, 'inherit', 'paused'), paused(2, 1 * HOUR, 'paused', 'inherit')] } };
    const { body } = await readFrom<Ballot>(resumed, '/api/ballot');
    expect(body.questions.map((entry) => [entry.question.id, entry.question.parkedSeconds])).toEqual([
      [2, 3 * 3600],
      [1, 0],
    ]);
  });
});

describe('GET /api/plan/:key', () => {
  it('answers the issue and each direct child in board order', async () => {
    const { status, body } = await readFrom<IssueRollup>(state, '/api/plan/T-2');
    expect(status).toBe(200);
    expect(body.key).toBe('T-2');
    expect(body.rollup.leaves).toBe(4);
    // Column by column: To Do's E2, then Doing's S1, then Review's S2.
    expect(body.children.map((child) => child.issue.key)).toEqual(['T-7', 'T-3', 'T-6']);
    const byKey = Object.fromEntries(body.children.map((child) => [child.issue.key, child]));
    expect(byKey['T-6'].isLeaf).toBe(true);
    expect(byKey['T-3'].isLeaf).toBe(false);
    expect(byKey['T-3'].rollup.leaves).toBe(2);
  });

  it('is a 404 for an issue that is not there', async () => {
    expect((await readFrom<unknown>(state, '/api/plan/T-404')).status).toBe(404);
  });
});

describe('GET /api/ballot', () => {
  it('holds one question each, oldest first, with what each holds up', async () => {
    const { body } = await readFrom<Ballot>(state, '/api/ballot');
    expect(body.questions.map((entry) => entry.question.id)).toEqual([2, 1]);
    // S1 and its open task; its done task is not held. S2 holds only itself.
    expect(body.questions.map((entry) => entry.holds)).toEqual([2, 1]);
    for (const entry of body.questions) {
      expect([entry.wentAheadOn, entry.issueStatus, entry.closedAt, entry.merged, entry.landings]).toEqual([null, null, null, null, null]);
    }
  });

  it('roots each chain at its topmost issue, and keeps only the issues on a chain', async () => {
    const { body } = await readFrom<Ballot>(state, '/api/ballot');
    expect(body.roots.map((node) => node.key)).toEqual(['T-1']);
    const epic = body.roots[0].children[0];
    expect(epic.key).toBe('T-2');
    expect(epic.children.map((node) => node.key)).toEqual(['T-3', 'T-6']);
    expect(epic.children[0].questions.map((question) => question.id)).toEqual([2]);
    expect(epic.children[0].excerpt).toBe('one\ntwo\nthree');
    expect(epic.children[0].children).toEqual([]);
  });

  it('is empty when nothing waits', async () => {
    const { body } = await readFrom<Ballot>({ ...state, questions: [] }, '/api/ballot');
    expect(body).toEqual({ roots: [], questions: [] });
  });
});

describe('the real sample', () => {
  const sample = createDemoState(NOW);
  const check = (rollup: Rollup, where: string): void => {
    expect(rollup.done, where).toBeLessThanOrEqual(rollup.leaves);
    expect(rollup.slices.reduce((sum, slice) => sum + slice.count, 0), where).toBe(rollup.leaves);
    expect(rollup.slices.every((slice) => slice.count > 0), where).toBe(true);
  };

  it('adds up in every rollup: done is no more than the leaves, and the slices make the leaves', async () => {
    const plan = (await readFrom<Plan>(sample, '/api/plan')).body;
    check(plan.loose, 'loose');
    const walk = (entries: Plan['epics']): void => {
      for (const entry of entries) {
        check(entry.rollup, entry.issue.key);
        walk(entry.children);
      }
    };
    walk(plan.epics);

    for (const issue of sample.issues) {
      const { body } = await readFrom<IssueRollup>(sample, `/api/plan/${issue.key}`);
      check(body.rollup, issue.key);
      for (const child of body.children) check(child.rollup, `${issue.key} > ${child.issue.key}`);
    }
  });
});
