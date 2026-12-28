import { describe, expect, it, vi } from 'vitest';
import { addArea, clearAreaNote, editArea, orderAreas, removeArea, setAreaNote } from '../api/client';
import type { Me, ReadinessArea, ReadinessProject } from '../types';
import {
  AREA_NOTE_MAX,
  areaDraftOk,
  childCount,
  mayShape,
  noteDraft,
  orderAfterMove,
  siblingsOf,
  thisAreaLine,
  underChoices,
  underLabel,
  writeAddArea,
  writeEditArea,
  writeMoveArea,
  writeOrderAreas,
  writeClearNote,
  writeRemoveArea,
  writeSetNote,
} from './readinessShaping';

vi.mock('../api/client', () => ({
  addArea: vi.fn(),
  editArea: vi.fn(),
  orderAreas: vi.fn(),
  removeArea: vi.fn(),
  setAreaNote: vi.fn(),
  clearAreaNote: vi.fn(),
}));

const area = (id: number, name: string, over: Partial<ReadinessArea> = {}): ReadinessArea => ({
  id,
  projectId: 1,
  parentId: null,
  name,
  summary: null,
  level: 3,
  levelName: null,
  levelStage: null,
  stops: null,
  capabilities: [],
  levelThen: null,
  movedAt: null,
  note: null,
  noteBy: null,
  noteAt: null,
  noteStale: false,
  ...over,
});

const held = { id: 900 } as ReadinessArea['capabilities'][number];

/* Public dashboard, Alerts (with three under it), Billing; the read lists each top-level area, then those under it. */
const project: ReadinessProject = {
  id: 1,
  key: 'AER',
  name: 'Aerial',
  areas: [
    area(1, 'Public dashboard'),
    area(2, 'Alerts'),
    area(21, 'Email alerts', { parentId: 2 }),
    area(22, 'SMS alerts', { parentId: 2 }),
    area(23, 'Push alerts', { parentId: 2, capabilities: [held, held] }),
    area(3, 'Billing', { capabilities: [held] }),
  ],
};

const byId = (id: number) => project.areas.find((a) => a.id === id)!;

describe('who may shape the areas', () => {
  const me = (kind: Me['kind']) => ({ kind }) as Me;

  it('is a person or the local one, never a key, nobody or an unanswered read', () => {
    expect(mayShape(me('person'))).toBe(true);
    expect(mayShape(me('local'))).toBe(true);
    expect(mayShape(me('key'))).toBe(false);
    expect(mayShape(me('none'))).toBe(false);
    expect(mayShape(null)).toBe(false);
  });
});

describe('where an area may go', () => {
  it('offers No area first, then the top-level areas with how many sit under each', () => {
    expect(underChoices(project)).toEqual([
      { id: null, name: 'No area', under: 0 },
      { id: 1, name: 'Public dashboard', under: 0 },
      { id: 2, name: 'Alerts', under: 3 },
      { id: 3, name: 'Billing', under: 0 },
    ]);
  });

  it('never offers an area that is under another', () => {
    expect(underChoices(project).map((c) => c.id)).not.toContain(21);
  });

  it('leaves out the area itself', () => {
    expect(underChoices(project, 3).map((c) => c.id)).toEqual([null, 1, 2]);
  });

  it('counts the areas under one', () => {
    expect(childCount(project, 2)).toBe(3);
    expect(childCount(project, 1)).toBe(0);
  });

  it('reads each choice in words, the count only where there is one', () => {
    expect(underLabel({ id: null, name: 'No area', under: 0 })).toBe('No area (the top level)');
    expect(underLabel({ id: 2, name: 'Alerts', under: 3 })).toBe('Alerts · 3 under it');
    expect(underLabel({ id: 1, name: 'Public dashboard', under: 0 })).toBe('Public dashboard');
  });
});

describe('the order of an area among its siblings', () => {
  it('takes the areas that share a parent, in the order the read lists them', () => {
    expect(siblingsOf(project, byId(1)).map((a) => a.id)).toEqual([1, 2, 3]);
    expect(siblingsOf(project, byId(22)).map((a) => a.id)).toEqual([21, 22, 23]);
  });

  it('sends every sibling, swapped with its neighbour', () => {
    expect(orderAfterMove(project, byId(2), 'up')).toEqual({ parentId: null, ids: [2, 1, 3] });
    expect(orderAfterMove(project, byId(2), 'down')).toEqual({ parentId: null, ids: [1, 3, 2] });
    expect(orderAfterMove(project, byId(22), 'down')).toEqual({ parentId: 2, ids: [21, 23, 22] });
  });

  it('has no move up for the first sibling and no move down for the last', () => {
    expect(orderAfterMove(project, byId(1), 'up')).toBeNull();
    expect(orderAfterMove(project, byId(3), 'down')).toBeNull();
    expect(orderAfterMove(project, byId(21), 'up')).toBeNull();
    expect(orderAfterMove(project, byId(23), 'down')).toBeNull();
  });
});

describe('the line at the foot of an area', () => {
  it('offers every press to a middle area that holds nothing and has nothing under it', () => {
    const middle = { ...project, areas: [area(1, 'One'), area(2, 'Two'), area(3, 'Three')] };

    expect(thisAreaLine(middle.areas[1], middle)).toEqual({
      sentences: [],
      moveUp: true,
      moveDown: true,
      moveUnder: true,
      remove: true,
    });
  });

  it('takes Move up from the first sibling and Move down from the last', () => {
    expect(thisAreaLine(byId(1), project)).toMatchObject({ moveUp: false, moveDown: true });
    expect(thisAreaLine(byId(3), project)).toMatchObject({ moveUp: true, moveDown: false });
  });

  it('says an area with areas under it stays at the top level, and offers neither Move under nor Remove', () => {
    const line = thisAreaLine(byId(2), project);

    expect(line.sentences).toEqual([
      'Alerts has 3 areas under it, so it stays at the top level and cannot be removed while they are there.',
    ]);
    expect(line).toMatchObject({ moveUnder: false, remove: false, moveUp: true, moveDown: true });
  });

  it('says one area under it in the singular', () => {
    const one = { ...project, areas: [area(1, 'Alerts'), area(2, 'Email', { parentId: 1 })] };

    expect(thisAreaLine(one.areas[0], one).sentences).toEqual([
      'Alerts has 1 area under it, so it stays at the top level and cannot be removed while it is there.',
    ]);
  });

  it('says how many capabilities an area holds and offers no Remove, but still a Move under', () => {
    const line = thisAreaLine(byId(3), project);

    expect(line.sentences).toEqual(['Billing holds 1 capability, so it cannot be removed while it is written on it.']);
    expect(line).toMatchObject({ remove: false, moveUnder: true });
  });

  it('says both limits, the areas under it first', () => {
    const both = {
      ...project,
      areas: [area(1, 'Alerts', { capabilities: [held, held] }), area(2, 'Email', { parentId: 1 })],
    };

    expect(thisAreaLine(both.areas[0], both).sentences).toEqual([
      'Alerts has 1 area under it, so it stays at the top level and cannot be removed while it is there.',
      'Alerts holds 2 capabilities, so it cannot be removed while they are written on it.',
    ]);
  });

  it('offers no Move under to the only area at the top level, which has nowhere else to go', () => {
    const alone = { ...project, areas: [area(1, 'Only')] };

    expect(thisAreaLine(alone.areas[0], alone)).toMatchObject({ moveUnder: false, remove: true });
  });

  it('offers an area under another a Move under, since the top level is somewhere to go', () => {
    const solo = { ...project, areas: [area(1, 'Alerts'), area(2, 'Email', { parentId: 1 })] };

    expect(thisAreaLine(solo.areas[1], solo)).toMatchObject({ moveUnder: true, moveUp: false, moveDown: false });
  });
});

describe('a draft of an area', () => {
  it('needs a name of one to 60 characters, and a summary of at most 300', () => {
    expect(areaDraftOk('Alerts', '')).toBe(true);
    expect(areaDraftOk('   ', '')).toBe(false);
    expect(areaDraftOk('a'.repeat(60), '')).toBe(true);
    expect(areaDraftOk('a'.repeat(61), '')).toBe(false);
    expect(areaDraftOk('Alerts', 'b'.repeat(300))).toBe(true);
    expect(areaDraftOk('Alerts', 'b'.repeat(301))).toBe(false);
  });
});

describe('writing an area', () => {
  it('adds one at the top level with the name and summary trimmed, sending no parent', async () => {
    vi.mocked(addArea).mockResolvedValueOnce({} as never);

    expect(await writeAddArea(1, '  Alerts ', ' Warnings ', null)).toBeNull();
    expect(addArea).toHaveBeenLastCalledWith(1, { name: 'Alerts', summary: 'Warnings' });
  });

  it('adds one under another, and leaves a blank summary out', async () => {
    vi.mocked(addArea).mockResolvedValueOnce({} as never);

    expect(await writeAddArea(1, 'Email', '  ', 2)).toBeNull();
    expect(addArea).toHaveBeenLastCalledWith(1, { name: 'Email', parentId: 2 });
  });

  it('answers the refusal and does not throw', async () => {
    vi.mocked(addArea).mockRejectedValueOnce(new Error('an area goes one level deep'));

    expect(await writeAddArea(1, 'Email', '', 21)).toBe('an area goes one level deep');
  });

  it('renames one, a blank summary sent so it clears', async () => {
    vi.mocked(editArea).mockResolvedValueOnce({} as never);

    expect(await writeEditArea(5, ' New name ', ' ')).toBeNull();
    expect(editArea).toHaveBeenLastCalledWith(5, { name: 'New name', summary: '' });
  });

  it('answers the refusal of a rename', async () => {
    vi.mocked(editArea).mockRejectedValueOnce(new Error('an area of that name is already there'));

    expect(await writeEditArea(5, 'Alerts', '')).toBe('an area of that name is already there');
  });

  it('moves one under another', async () => {
    vi.mocked(editArea).mockResolvedValueOnce({} as never);

    expect(await writeMoveArea(5, 2)).toBeNull();
    expect(editArea).toHaveBeenLastCalledWith(5, { parentId: 2 });
  });

  it('moves one to the top level with a parent sent as an explicit null', async () => {
    vi.mocked(editArea).mockResolvedValueOnce({} as never);

    await writeMoveArea(5, null);

    const sent = vi.mocked(editArea).mock.calls.at(-1)![1];
    expect(Object.prototype.hasOwnProperty.call(sent, 'parentId')).toBe(true);
    expect(JSON.stringify(sent)).toBe('{"parentId":null}');
  });

  it('answers the refusal of a move', async () => {
    vi.mocked(editArea).mockRejectedValueOnce(new Error('an area cannot go under itself'));

    expect(await writeMoveArea(5, 5)).toBe('an area cannot go under itself');
  });

  it('puts the areas in the order given', async () => {
    vi.mocked(orderAreas).mockResolvedValueOnce([] as never);

    expect(await writeOrderAreas(1, { parentId: null, ids: [2, 1, 3] })).toBeNull();
    expect(orderAreas).toHaveBeenLastCalledWith(1, { parentId: null, ids: [2, 1, 3] });
  });

  it('answers the refusal of an order', async () => {
    vi.mocked(orderAreas).mockRejectedValueOnce(new Error('the order must name every area once'));

    expect(await writeOrderAreas(1, { parentId: null, ids: [2] })).toBe('the order must name every area once');
  });

  it('removes one', async () => {
    vi.mocked(removeArea).mockResolvedValueOnce(undefined);

    expect(await writeRemoveArea(5)).toBeNull();
    expect(removeArea).toHaveBeenLastCalledWith(5);
  });

  it('answers the refusal of a remove', async () => {
    vi.mocked(removeArea).mockRejectedValueOnce(new Error('Alerts still holds 2 capabilities'));

    expect(await writeRemoveArea(5)).toBe('Alerts still holds 2 capabilities');
  });
});

describe('a note on an area', () => {
  it('may be saved from 1 to 300 characters, counted trimmed, and says why where it is too long', () => {
    expect(noteDraft('')).toEqual({ ok: false, sentence: null });
    expect(noteDraft('   ')).toEqual({ ok: false, sentence: null });
    expect(noteDraft('Invite-only for now.')).toEqual({ ok: true, sentence: null });
    expect(noteDraft(` ${'n'.repeat(AREA_NOTE_MAX)} `)).toEqual({ ok: true, sentence: null });

    const long = noteDraft('n'.repeat(AREA_NOTE_MAX + 1));
    expect(long.ok).toBe(false);
    expect(long.sentence).toBe('A note is at most 300 characters; this one is 301.');
  });

  it('sets one, and answers null', async () => {
    vi.mocked(setAreaNote).mockResolvedValueOnce({} as never);

    expect(await writeSetNote(5, 'Invite-only for now.')).toBeNull();
    expect(setAreaNote).toHaveBeenLastCalledWith(5, 'Invite-only for now.');
  });

  it('answers the refusal of a set, for the page to show beside the field', async () => {
    vi.mocked(setAreaNote).mockRejectedValueOnce(new Error('a note is 1 to 300 characters'));

    expect(await writeSetNote(5, 'x')).toBe('a note is 1 to 300 characters');
  });

  it('clears one, and answers the refusal of that too', async () => {
    vi.mocked(clearAreaNote).mockResolvedValueOnce(undefined);
    expect(await writeClearNote(5)).toBeNull();
    expect(clearAreaNote).toHaveBeenLastCalledWith(5);

    vi.mocked(clearAreaNote).mockRejectedValueOnce(new Error('writing an area is a person\'s call'));
    expect(await writeClearNote(5)).toBe('writing an area is a person\'s call');
  });
});
