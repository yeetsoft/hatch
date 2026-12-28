import { describe, expect, it, vi } from 'vitest';
import {
  actionsFor,
  applyGoal,
  applyShape,
  applyVerdict,
  applyWait,
  emptyForm,
  isEmptyForm,
  keptAfter,
  outcomeWords,
  overCapWords,
  previewWords,
  projectIdOf,
} from './areaBulk';
import type { BulkForm } from './areaBulk';
import { rowKey } from './areaSelection';
import { HttpError } from './errors';
import type { Area, ReadinessAreaProject, ReadinessAreaRow } from '../types';

const row = (over: Partial<ReadinessAreaRow> = {}): ReadinessAreaRow => ({
  kind: 'area',
  id: 1,
  projectKey: 'AER',
  name: 'Alerts',
  level: 3,
  ...over,
});

const waiting = { state: 'waiting', open: false, level: 5, issueKey: null, workKeys: null, place: 1, reason: null, leftOpen: null } as const;

const byKey = (...rows: ReadinessAreaRow[]) => new Map(rows.map((r) => [rowKey(r), r] as const));

describe('which presses a selection allows', () => {
  it('offers goal, wait and shape for areas, decide for proposals and nothing otherwise', () => {
    expect(actionsFor('area')).toEqual(['goal', 'wait', 'shape']);
    expect(actionsFor('proposal')).toEqual(['decide']);
    expect(actionsFor('mixed')).toEqual([]);
    expect(actionsFor('none')).toEqual([]);
  });

  it('holds a form that picks nothing until it picks something', () => {
    expect(isEmptyForm(emptyForm('goal'))).toBe(true);
    expect(isEmptyForm({ action: 'goal', level: 'clear', by: '' })).toBe(false);
    expect(isEmptyForm({ action: 'goal', level: 6, by: '' })).toBe(false);
    expect(isEmptyForm(emptyForm('decide'))).toBe(true);
    expect(isEmptyForm({ action: 'decide', call: 'no' })).toBe(false);
    expect(isEmptyForm(emptyForm('wait'))).toBe(false);
    expect(isEmptyForm(emptyForm('shape'))).toBe(false);
  });

  it('says why a write is over the cap', () => {
    expect(overCapWords(501, 500)).toBe('501 are ticked and this takes at most 500 at once. Untick some, or narrow the list first.');
  });
});

describe('the preview', () => {
  const goal = (level: number, by = ''): BulkForm => ({ action: 'goal', level, by });
  const ladder: ReadinessAreaProject = {
    id: 1,
    key: 'AER',
    areasClimbingAtOnce: 3,
    areasClimbing: 1,
    levelCosts: [{ level: 6, medianUsd: 420, areas: 5 }],
    levelCostDays: 90,
  };
  const many = (n: number, over: Partial<ReadinessAreaRow> = {}) =>
    Array.from({ length: n }, (_, i) => row({ id: i + 1, name: `Area ${i + 1}`, ...over }));

  const lines = (rows: ReadinessAreaRow[], projects: ReadinessAreaProject[], form: BulkForm) => {
    const map = byKey(...rows);
    return previewWords(map.keys(), map, projects, form, (key) => (key === 'AER' ? 'Aerial' : key));
  };

  it('counts the areas and those already at that level, with no ladder to say more', () => {
    const rows = [row({ id: 1, goal: { level: 6, met: false, pastDate: false, levelName: '' } }), row({ id: 2 }), row({ id: 3 })];

    expect(lines(rows, [{ id: 1, key: 'AER' }], goal(6))).toEqual(['3 areas, 1 already at that level']);
  });

  it('says how many would wait for the climbing limit and what a level has cost, as rough', () => {
    const out = lines(many(4), [ladder], goal(6));

    expect(out[0]).toBe('4 areas, 0 already at that level');
    expect(out).toContain('2 would wait for Aerial\u2019s climbing limit (2 of 3 free now)');
    expect(out).toContain('Aerial\u2019s Level 6 has cost a median $420 over 5 areas lately');
    expect(out[out.length - 1]).toBe('These are rough guides, not promises.');
  });

  it('writes the possessive of a name that ends in an s with no second s', () => {
    const out = previewWords(byKey(...many(3)).keys(), byKey(...many(3)), [ladder], goal(6), () => 'Forty areas');
    expect(out).toContain('1 would wait for Forty areas\u2019 climbing limit (2 of 3 free now)');
  });

  it('says none would wait where the room is enough', () => {
    expect(lines(many(2), [ladder], goal(6))).toContain('None would wait for Aerial\u2019s climbing limit (2 of 3 free now)');
  });

  it('never reads a negative room where more climb than the limit allows', () => {
    const full = { ...ladder, areasClimbing: 5 };
    expect(lines(many(2), [full], goal(6))).toContain('2 would wait for Aerial\u2019s climbing limit (0 of 3 free now)');
  });

  it('says a level has not been reached where the project has no cost for it', () => {
    expect(lines(many(1), [ladder], goal(7))).toContain('Aerial\u2019s Level 7 has not been reached there yet');
  });

  it('leaves out areas the goal would not raise from the wait', () => {
    const out = lines(many(3, { level: 7 }), [ladder], goal(6));
    expect(out.some((l) => l.includes('climbing limit'))).toBe(false);
  });

  it('speaks for each project with a ladder and not for one without', () => {
    const other: ReadinessAreaProject = { id: 2, key: 'BIL', areasClimbingAtOnce: 1, areasClimbing: 1 };
    const rows = [...many(2), row({ id: 10, projectKey: 'BIL', name: 'Bills' }), row({ id: 11, projectKey: 'XYZ', name: 'No ladder' })];
    const out = lines(rows, [ladder, other, { id: 3, key: 'XYZ' }], goal(6));

    expect(out.filter((l) => l.includes('climbing limit'))).toHaveLength(2);
    expect(out.some((l) => l.includes('XYZ'))).toBe(false);
    expect(out).toContain('1 would wait for BIL\u2019s climbing limit (0 of 1 free now)');
    expect(out).toContain('BIL\u2019s Level 6 has not been reached there yet');
  });

  it('counts the goals a clear takes away', () => {
    const rows = [row({ id: 1, goal: { level: 6, met: false, pastDate: false, levelName: '' } }), row({ id: 2 })];
    expect(lines(rows, [], { action: 'goal', level: 'clear', by: '' })).toEqual(['2 areas, 1 with no goal to clear']);
  });

  it('counts the waiting areas the wait would move, and those left out', () => {
    const rows = [row({ id: 1, climb: { ...waiting } }), row({ id: 2 }), row({ id: 3 })];
    expect(lines(rows, [], { action: 'wait' })).toEqual(['1 area to move to the front of the wait, 2 left out as not waiting']);
    expect(lines([rows[0]], [], { action: 'wait' })).toEqual(['1 area to move to the front of the wait']);
  });

  it('counts the areas to shape and the proposals to decide', () => {
    expect(lines(many(3), [], { action: 'shape' })).toEqual(['3 areas asked for their next levels']);
    expect(lines([row({ kind: 'proposal', id: 9 })], [], { action: 'decide', call: 'yes' })).toEqual(['1 proposal to decide']);
  });
});

describe('writing a goal', () => {
  it('sends one level and one day for every area and maps the answer to row keys', async () => {
    const call = vi.fn().mockResolvedValue({ changed: [1, 2], unchanged: [3], failures: [{ areaId: 4, reason: 'Alerts stands at 7 already' }] });
    const result = await applyGoal([1, 2, 3, 4], 6, '2027-03-01', call);

    expect(call).toHaveBeenCalledWith({ areaIds: [1, 2, 3, 4], level: 6, by: '2027-03-01' });
    expect(result).toEqual({
      changed: ['area:1', 'area:2'],
      unchanged: ['area:3'],
      failures: [{ key: 'area:4', sentence: 'Alerts stands at 7 already' }],
      wholeFailure: null,
    });
  });

  it('clears with a null level, and sends no day with it', async () => {
    const call = vi.fn().mockResolvedValue({ changed: [1], unchanged: [], failures: [] });
    await applyGoal([1], null, '2027-03-01', call);

    expect(call).toHaveBeenCalledWith({ areaIds: [1], level: null, by: null });
  });

  it('reads a refusal of the whole call as one line', async () => {
    const result = await applyGoal([1], 6, null, vi.fn().mockRejectedValue(new HttpError('setting a goal is a person\u2019s call', 403)));
    expect(result.wholeFailure).toBe('setting a goal is a person\u2019s call');
    expect(result.changed).toEqual([]);
  });
});

describe('moving areas to the front of the wait', () => {
  const area = (id: number, position: number, parentId: number | null = null) => ({ id, position, parentId }) as Area;
  const idOf = projectIdOf([
    { id: 1, key: 'AER' },
    { id: 2, key: 'BIL' },
  ]);

  it('puts the ticked first in their order and the rest after in theirs, one call for each project and parent', async () => {
    const getProjectAreas = vi.fn().mockResolvedValue([area(10, 1), area(11, 2), area(12, 3), area(13, 4), area(20, 1, 10)]);
    const orderAreas = vi.fn().mockResolvedValue([]);
    const ticked = [row({ id: 13, climb: waiting }), row({ id: 11, climb: waiting })];

    const result = await applyWait(ticked, idOf, { getProjectAreas, orderAreas });

    expect(orderAreas).toHaveBeenCalledTimes(1);
    expect(orderAreas).toHaveBeenCalledWith(1, { parentId: null, ids: [11, 13, 10, 12] });
    expect(result.changed.sort()).toEqual(['area:11', 'area:13']);
    expect(result.failures).toEqual([]);
  });

  it('keeps its reordering to the ticked area\u2019s own siblings', async () => {
    const getProjectAreas = vi.fn().mockResolvedValue([area(10, 1), area(11, 2), area(20, 1, 10), area(21, 2, 10), area(22, 3, 10)]);
    const orderAreas = vi.fn().mockResolvedValue([]);
    const ticked = [row({ id: 22, parentId: 10, climb: waiting })];

    await applyWait(ticked, idOf, { getProjectAreas, orderAreas });

    expect(orderAreas).toHaveBeenCalledWith(1, { parentId: 10, ids: [22, 20, 21] });
  });

  it('asks once for each project and parent group', async () => {
    const getProjectAreas = vi.fn(async (id: number) => (id === 1 ? [area(10, 1), area(11, 2)] : [area(30, 1), area(31, 2)]));
    const orderAreas = vi.fn().mockResolvedValue([]);
    const ticked = [row({ id: 11, climb: waiting }), row({ id: 31, projectKey: 'BIL', climb: waiting })];

    await applyWait(ticked, idOf, { getProjectAreas, orderAreas });

    expect(orderAreas.mock.calls.map((c) => c[0])).toEqual([1, 2]);
  });

  it('writes nothing for areas already in front, and calls them unchanged', async () => {
    const getProjectAreas = vi.fn().mockResolvedValue([area(10, 1), area(11, 2)]);
    const orderAreas = vi.fn();
    const result = await applyWait([row({ id: 10, climb: waiting })], idOf, { getProjectAreas, orderAreas });

    expect(orderAreas).not.toHaveBeenCalled();
    expect(result.unchanged).toEqual(['area:10']);
  });

  it('refuses an area with no waiting climb in a sentence of its own and leaves it out of the call', async () => {
    const getProjectAreas = vi.fn().mockResolvedValue([area(10, 1), area(11, 2)]);
    const orderAreas = vi.fn().mockResolvedValue([]);
    const ticked = [row({ id: 11, climb: waiting }), row({ id: 10, name: 'Billing' })];

    const result = await applyWait(ticked, idOf, { getProjectAreas, orderAreas });

    expect(orderAreas).toHaveBeenCalledWith(1, { parentId: null, ids: [11, 10] });
    expect(result.failures).toEqual([{ key: 'area:10', sentence: 'Billing is not waiting to climb, so it has no place in the wait.' }]);
  });

  it('refuses the group a write failed for, in the server\u2019s words, and goes on to the next', async () => {
    const getProjectAreas = vi.fn(async (id: number) => (id === 1 ? [area(10, 1), area(11, 2)] : [area(30, 1), area(31, 2)]));
    const orderAreas = vi.fn(async (id: number) => {
      if (id === 1) throw new HttpError('the siblings changed', 409);
      return [];
    });
    const ticked = [row({ id: 11, climb: waiting }), row({ id: 31, projectKey: 'BIL', climb: waiting })];

    const result = await applyWait(ticked, idOf, { getProjectAreas, orderAreas });

    expect(result.failures).toEqual([{ key: 'area:11', sentence: 'the siblings changed' }]);
    expect(result.changed).toEqual(['area:31']);
  });

  it('refuses an area of a project the page has not read', async () => {
    const result = await applyWait([row({ id: 5, projectKey: 'ZZZ', climb: waiting })], idOf, {
      getProjectAreas: vi.fn(),
      orderAreas: vi.fn(),
    });
    expect(result.failures).toHaveLength(1);
  });
});

describe('asking for the next levels', () => {
  const idOf = projectIdOf([
    { id: 1, key: 'AER' },
    { id: 2, key: 'BIL' },
  ]);

  it('asks once for each project and maps each outcome', async () => {
    const postAreaShape = vi.fn(async (id: number) =>
      id === 1
        ? [
            { areaId: 1, outcome: 'filed' as const, issueKey: 'AER-9' },
            { areaId: 2, outcome: 'waiting' as const, sentence: 'waits for the daily limit' },
            { areaId: 3, outcome: 'already' as const, sentence: 'has one' },
            { areaId: 4, outcome: 'refused' as const, sentence: 'Alerts stands or aims at TRL 9' },
          ]
        : [{ areaId: 7, outcome: 'filed' as const, issueKey: 'BIL-2' }],
    );
    const ticked = [1, 2, 3, 4].map((id) => row({ id })).concat(row({ id: 7, projectKey: 'BIL' }));

    const result = await applyShape(ticked, idOf, { postAreaShape });

    expect(postAreaShape).toHaveBeenCalledWith(1, [1, 2, 3, 4]);
    expect(postAreaShape).toHaveBeenCalledWith(2, [7]);
    expect(result).toEqual({
      changed: ['area:1', 'area:2', 'area:7'],
      unchanged: ['area:3'],
      failures: [{ key: 'area:4', sentence: 'Alerts stands or aims at TRL 9' }],
      wholeFailure: null,
    });
  });

  it('refuses each area of a project whose call was refused whole', async () => {
    const postAreaShape = vi.fn().mockRejectedValue(new HttpError('AER has no shaping playbook row', 400));
    const result = await applyShape([row({ id: 1 }), row({ id: 2 })], idOf, { postAreaShape });

    expect(result.failures.map((f) => f.sentence)).toEqual(['AER has no shaping playbook row', 'AER has no shaping playbook row']);
  });

  it('refuses an area the answer left out', async () => {
    const result = await applyShape([row({ id: 1 })], idOf, { postAreaShape: vi.fn().mockResolvedValue([]) });
    expect(result.failures).toHaveLength(1);
  });
});

describe('deciding proposals', () => {
  const proposals = [row({ kind: 'proposal', id: 9 }), row({ kind: 'proposal', id: 12 })];

  it('sends every proposal\u2019s pitch id with one call, and every one changed', async () => {
    const send = vi.fn().mockResolvedValue({ pitches: [], filed: 2, turnedDown: 0, recorded: 0 });
    const result = await applyVerdict(proposals, 'yes_design', send);

    expect(send).toHaveBeenCalledWith([
      { pitchId: 9, call: 'yes_design' },
      { pitchId: 12, call: 'yes_design' },
    ]);
    expect(result).toEqual({ changed: ['proposal:9', 'proposal:12'], unchanged: [], failures: [], wholeFailure: null });
  });

  it('is all or nothing: a refusal is one line for the batch and no row changed', async () => {
    const result = await applyVerdict(proposals, 'yes', vi.fn().mockRejectedValue(new HttpError('verdict 2: the column is full', 409)));

    expect(result).toEqual({ changed: [], unchanged: [], failures: [], wholeFailure: 'verdict 2: the column is full' });
  });
});

describe('what the outcome says and what stays ticked', () => {
  const selected = new Set(['area:1', 'area:2', 'area:3']);

  it('says the counts, or the one refusal', () => {
    expect(outcomeWords({ changed: ['area:1'], unchanged: ['area:2'], failures: [{ key: 'area:3', sentence: 'no' }], wholeFailure: null })).toBe(
      '1 changed, 1 already so, 1 refused',
    );
    expect(outcomeWords({ changed: [], unchanged: [], failures: [], wholeFailure: 'a full column' })).toBe('Nothing was written: a full column');
    expect(outcomeWords({ changed: [], unchanged: [], failures: [], wholeFailure: null })).toBe('Nothing to write.');
  });

  it('keeps the refused rows ticked and unticks the rest', () => {
    const kept = keptAfter(selected, { changed: ['area:1'], unchanged: ['area:2'], failures: [{ key: 'area:3', sentence: 'no' }], wholeFailure: null });
    expect([...kept]).toEqual(['area:3']);
  });

  it('keeps every row ticked where the whole call was refused', () => {
    expect(keptAfter(selected, { changed: [], unchanged: [], failures: [], wholeFailure: 'no' }).size).toBe(3);
  });
});
