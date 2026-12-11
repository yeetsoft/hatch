import { describe, expect, it } from 'vitest';
import type { AmbitionChanges, AmbitionProgress, AmbitionReport, AmbitionRow, Capability } from '../../../types';
import { blankState, before, COLUMN, DAY, HOUR, issuesOf, NOW, questionOf, readFrom } from './smallState';

function capability(id: number, state: Capability['state'], servedBy: string[], holdsAgo = 3 * DAY): Capability {
  return {
    id,
    position: id,
    statement: `Capability ${id} is true.`,
    howToTell: 'Look.',
    name: null,
    shortName: `Capability ${id}`,
    createdBy: 'Ada',
    createdAt: before(30 * DAY),
    updatedAt: before(30 * DAY),
    state,
    newestVerdict:
      state === 'not_checked'
        ? null
        : { id, capabilityId: id, verdict: state === 'holds' ? 'holds' : 'does_not_hold', lookedAt: before(holdsAgo), sha: 'abc', author: 'Pipette', at: before(holdsAgo) },
    servedBy,
  };
}

/* Five capabilities: 1 holds, 2 is served by an epic that waits on a person, 3
   by one that does not, 4 by no open epic, and 5 holds. */
const base = {
  ...blankState(),
  issues: issuesOf([
    { key: 'A-1', type: 'ambition', title: 'The ambition', statusId: COLUMN.doing, description: 'It is a plain thing, said once. Then more words follow.' },
    { key: 'A-2', type: 'epic', title: 'Waiting epic', statusId: COLUMN.doing, parentKey: 'A-1' },
    { key: 'A-3', type: 'epic', title: 'Running epic', statusId: COLUMN.todo, parentKey: 'A-1' },
    { key: 'A-4', type: 'epic', title: 'Finished epic', statusId: COLUMN.done, parentKey: 'A-1', closedAt: before(2 * DAY) },
    { key: 'A-5', type: 'ambition', title: 'Not started', statusId: COLUMN.doing },
  ]),
  capabilities: {
    'A-1': [
      capability(1, 'holds', ['A-4']),
      capability(2, 'does_not_hold', ['A-2']),
      capability(3, 'does_not_hold', ['A-3']),
      capability(4, 'not_checked', ['A-4']),
      capability(5, 'holds', ['A-4'], 20 * DAY),
    ],
    'A-5': [capability(6, 'not_checked', [])],
  },
  questions: [questionOf(1, 'A-2', HOUR), questionOf(2, 'A-2', 2 * HOUR, 'build')],
};

describe('GET /api/ambitions', () => {
  it('counts each capability once, in order: holds, waits on a person, in flight, not started', async () => {
    const { body } = await readFrom<AmbitionRow[]>(base, '/api/ambitions?key=A-1');
    expect(body).toHaveLength(1);
    const [row] = body;
    expect([row.capabilities, row.holds, row.waitsOnPerson, row.inFlight, row.notStarted]).toEqual([5, 2, 1, 1, 1]);
    expect(row.holds + row.waitsOnPerson + row.inFlight + row.notStarted).toBe(row.capabilities);
    expect(row.newlyHolding).toBe(1);
  });

  it('lists the open epics that serve a capability, and who they wait on', async () => {
    const [row] = (await readFrom<AmbitionRow[]>(base, '/api/ambitions?key=A-1')).body;
    expect(row.open.map((epic) => [epic.key, epic.serves, epic.waitsOnPerson])).toEqual([
      ['A-2', [2], true],
      ['A-3', [3], false],
    ]);
    expect(row.open[1].why).toBeNull();
  });

  it('says its stage in a sentence, and its first sentence of summary', async () => {
    const [row] = (await readFrom<AmbitionRow[]>(base, '/api/ambitions?key=A-1')).body;
    expect(row.stage).toBe('running');
    expect(row.stageWhy).toBe('2 epics are open under it and the work is moving.');
    expect(row.summary).toBe('It is a plain thing, said once.');
    expect(row.limit).toBe(1);
    expect(row.decisions).toBe(1);
    expect(row.statusName).toBe('Doing');
    expect(row.startStatusName).toBe('Doing');
  });

  it('is ready with capabilities and no open epic, and complete when all hold', async () => {
    const ready = (await readFrom<AmbitionRow[]>(base, '/api/ambitions?key=A-5')).body[0];
    expect(ready.stage).toBe('ready');
    const caps = { ...base.capabilities, 'A-5': [capability(6, 'holds', [])] };
    const done = (await readFrom<AmbitionRow[]>({ ...base, capabilities: caps }, '/api/ambitions?key=A-5')).body[0];
    expect(done.stage).toBe('complete');
    const draft = { ...base, issues: base.issues.map((issue) => (issue.key === 'A-5' ? { ...issue, statusId: COLUMN.todo } : issue)) };
    expect((await readFrom<AmbitionRow[]>(draft, '/api/ambitions?key=A-5')).body[0].stage).toBe('draft');
  });

  it('is empty for a key that names no ambition, and lists every ambition without one', async () => {
    expect((await readFrom<AmbitionRow[]>(base, '/api/ambitions?key=A-2')).body).toEqual([]);
    expect((await readFrom<AmbitionRow[]>(base, '/api/ambitions')).body.map((row) => row.key)).toEqual(['A-1', 'A-5']);
  });
});

describe('GET /api/ambitions/progress', () => {
  it('states scope and delivered, a pace of none, and why', async () => {
    const [progress] = (await readFrom<AmbitionProgress[]>(base, '/api/ambitions/progress?key=A-1')).body;
    expect(progress.now).toMatchObject({ scope: 5, delivered: 2, remaining: 3, paceSinceStart: null, likely: null, reason: 'no-pace' });
    expect(progress.moved).toBeNull();
    expect(progress.scopeSteps).toEqual([]);
  });

  it('keeps to the period: the verdict three days ago is in, the one twenty days ago is not', async () => {
    const [progress] = (await readFrom<AmbitionProgress[]>(base, '/api/ambitions/progress?key=A-1')).body;
    expect(progress.period.delivered.map((one) => one.id)).toEqual([1]);
    expect(progress.period.epics.map((epic) => epic.key)).toEqual(['A-4']);
    const wide = (await readFrom<AmbitionProgress[]>(base, `/api/ambitions/progress?key=A-1&from=${before(30 * DAY)}`)).body[0];
    expect(wide.period.delivered.map((one) => one.id)).toEqual([1, 5]);
  });

  it('is complete once every capability holds', async () => {
    const caps = { ...base.capabilities, 'A-5': [capability(6, 'holds', [])] };
    const [progress] = (await readFrom<AmbitionProgress[]>({ ...base, capabilities: caps }, '/api/ambitions/progress?key=A-5')).body;
    expect(progress.now.reason).toBe('complete');
  });
});

describe('GET /api/ambitions/report', () => {
  it('has a row for the ambition under way and lists the one not started as coming up', async () => {
    const { body } = await readFrom<AmbitionReport>(base, '/api/ambitions/report?from=start');
    expect(body.ambitions.map((row) => row.progress.key)).toEqual(['A-1']);
    expect(body.comingUp.map((one) => [one.key, one.stage, one.capabilities])).toEqual([['A-5', 'ready', 1]]);
    expect(body.totals.capabilities).toEqual({ total: 5, holds: 2, inFlight: 1, waitsOnPerson: 1, notStarted: 1 });
    expect(body.totals.withoutBudget).toBe(1);
    expect(body.summary).toBeNull();
  });
});

describe('GET /api/ambitions/changes', () => {
  it('tells what held and what was asked since a week ago, newest first', async () => {
    const { body } = await readFrom<AmbitionChanges>(base, '/api/ambitions/changes');
    expect(body.basis).toBe('week');
    expect(body.omitted).toBe(0);
    expect(body.lines.map((line) => [line.kind, line.issueKey])).toEqual([
      ['asked', 'A-2'],
      ['holds', 'A-1'],
    ]);
    expect(body.lines[0].count).toBe(1);
  });

  it('reads from the moment given', async () => {
    const since = before(5 * HOUR);
    const { body } = await readFrom<AmbitionChanges>(base, `/api/ambitions/changes?since=${since}`);
    expect(body.basis).toBe('given');
    expect(body.since).toBe(since);
    expect(body.lines.map((line) => line.kind)).toEqual(['asked']);
    expect(NOW.getTime() - Date.parse(body.since)).toBe(5 * HOUR);
  });
});
