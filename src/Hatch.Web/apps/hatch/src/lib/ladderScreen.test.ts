import { describe, expect, it } from 'vitest';
import {
  bodyFor,
  changesOf,
  draftOf,
  filesLine,
  levelDirty,
  levelOf,
  routeFaults,
  stageDraftOf,
  stagesBodyFor,
} from './ladderScreen';
import type { LadderDocument, ProjectLadder } from '../types';

const ladder = (over: Partial<ProjectLadder> = {}): ProjectLadder => ({
  version: 2,
  stages: { beta: 'Public' },
  levels: {
    3: { name: 'Shipped', files: 'epic', design: true },
    5: { name: 'Steady', brief: 'Keep it up.' },
  },
  yaml: 'x',
  updatedAt: null,
  updatedBy: null,
  ...over,
});

describe('routeFaults', () => {
  it('puts two faults on their two levels', () => {
    const routed = routeFaults([
      "level 3's name is more than 40 characters",
      'level 7 files an epic, and no playbook row in HA covers an epic',
      "level 3's meaning is more than 300 characters",
    ]);
    expect(routed.byLevel[3]).toHaveLength(2);
    expect(routed.byLevel[7]).toEqual(['level 7 files an epic, and no playbook row in HA covers an epic']);
    expect(routed.other).toEqual([]);
  });

  it('puts a stage fault on its stage', () => {
    const routed = routeFaults(['the stage beta is more than 40 characters']);
    expect(routed.byStage.beta).toEqual(['the stage beta is more than 40 characters']);
    expect(routed.other).toEqual([]);
  });

  it('keeps what names neither in other', () => {
    const routed = routeFaults(['"10" is not a level - levels are numbered 1 to 9', '"x" is not a stage - the stages are concept, prototype, beta and live', 'offline']);
    expect(routed.other).toHaveLength(3);
    expect(routed.byLevel).toEqual({});
    expect(routeFaults([])).toEqual({ byLevel: {}, byStage: {}, other: [] });
  });
});

describe('bodyFor', () => {
  it('swaps one level and keeps every other level and every stage name', () => {
    const l = ladder();
    const draft = { ...draftOf(l.levels['3']), name: 'Featured' };
    const body = bodyFor(l, 3, draft);
    expect(body.levels['3']).toEqual({ name: 'Featured', files: 'epic', design: true });
    expect(body.levels['5']).toEqual(l.levels['5']);
    expect(body.stages).toEqual({ beta: 'Public' });
  });

  it('drops blanks, and drops a level left saying nothing', () => {
    const l = ladder();
    const blank = { ...draftOf(undefined), name: '  ', brief: '\n', capabilities: [{ name: '', statement: ' ', howToTell: '' }] };
    expect(levelOf(blank)).toBeNull();
    const body = bodyFor(l, 5, blank);
    expect('5' in body.levels).toBe(false);
    expect(body.levels['3']).toBeDefined();
  });

  it('writes a first level into a ladder with none', () => {
    const none = ladder({ version: 0, stages: {}, levels: {}, yaml: '' });
    const body = bodyFor(none, 2, { ...draftOf(undefined), name: 'Sketch' });
    expect(body).toEqual({ stages: {}, levels: { 2: { name: 'Sketch' } } });
  });

  it('sends a capability with no statement so the server can refuse it where it was typed', () => {
    const out = levelOf({ ...draftOf(undefined), capabilities: [{ name: 'Login', statement: '', howToTell: '' }] });
    expect(out?.capabilities).toEqual([{ name: 'Login', statement: '' }]);
  });
});

describe('stagesBodyFor', () => {
  it('sends the four names with blanks dropped and the levels as they are', () => {
    const l = ladder();
    const names = { ...stageDraftOf(l), concept: ' Idea ', beta: '' };
    expect(stagesBodyFor(l, names)).toEqual({ stages: { concept: 'Idea' }, levels: l.levels });
  });
});

describe('levelDirty', () => {
  it('is clean for the ladder as read and dirty once a box changes', () => {
    const l = ladder();
    expect(levelDirty(l, 3, draftOf(l.levels['3']))).toBe(false);
    expect(levelDirty(l, 3, { ...draftOf(l.levels['3']), name: 'Other' })).toBe(true);
    expect(levelDirty(l, 1, draftOf(undefined))).toBe(false);
  });
});

describe('filesLine', () => {
  it('says what a level files', () => {
    expect(filesLine({ files: 'epic', design: true, preApproved: true })).toBe('Files an epic, with design, pre-approved');
    expect(filesLine({ files: 'ambition' })).toBe('Files an ambition');
    expect(filesLine(undefined)).toBe('Files nothing');
    expect(filesLine({ design: true })).toBe('Files nothing, with design');
  });
});

describe('changesOf', () => {
  const doc = (levels: LadderDocument['levels'], stages: LadderDocument['stages'] = {}): LadderDocument => ({ stages, levels });

  it('lists a name, a brief and added capabilities on one line for the level', () => {
    const before = doc({ 3: { name: 'Shipped', brief: 'a' } });
    const proposed = doc({
      3: {
        name: 'Featured',
        brief: 'b',
        capabilities: [
          { name: 'One', statement: 'x' },
          { name: 'Two', statement: 'y' },
        ],
      },
    });
    expect(changesOf({ before, proposed })).toEqual(['Level 3: name Shipped to Featured, brief changed, 2 capabilities added']);
  });

  it('reads a ladder with none before it as all new', () => {
    const lines = changesOf({ before: null, proposed: doc({ 2: { name: 'Sketch', files: 'epic', design: true } }, { beta: 'Public' }) });
    expect(lines).toEqual(['Stage beta: named Public', 'Level 2: name set to Sketch, files none to epic, design on']);
  });

  it('says removed and changed capabilities, and cleared names', () => {
    const before = doc({ 4: { name: 'Lab', capabilities: [{ name: 'A', statement: 's' }, { name: 'B', statement: 't' }] } });
    const proposed = doc({ 4: { capabilities: [{ name: 'A', statement: 'changed' }] } });
    expect(changesOf({ before, proposed })).toEqual(['Level 4: name cleared, 1 capability removed, 1 capability changed']);
  });

  it('lists nothing for a proposal that changes nothing, and levels in order', () => {
    const same = doc({ 1: { name: 'x' } });
    expect(changesOf({ before: same, proposed: same })).toEqual([]);
    const lines = changesOf({ before: null, proposed: doc({ 9: { name: 'z' }, 1: { name: 'a' } }) });
    expect(lines.map((l) => l.slice(0, 7))).toEqual(['Level 1', 'Level 9']);
  });
});
