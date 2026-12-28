import { beforeEach, describe, expect, it, vi } from 'vitest';
import { addProjectCapability, editCapabilityById, removeCapabilityById } from '../api/client';
import type { Capability, ReadinessLevel } from '../types';
import {
  levelChoices,
  levelLabel,
  meansOf,
  unplaced,
  writeAddHere,
  writeEditHere,
  writePlace,
  writeRemoveHere,
  writeTakeOut,
} from './readinessCapabilities';

vi.mock('../api/client', () => ({
  addProjectCapability: vi.fn(),
  editCapabilityById: vi.fn(),
  removeCapabilityById: vi.fn(),
}));

const level = (n: number): ReadinessLevel => ({
  level: n,
  name: `Name ${n}`,
  stage: n === 6 ? 'Beta' : 'Concept',
  meaning: `Meaning ${n}.`,
  proof: `Proof ${n}.`,
});

const capability = (over: Partial<Capability>): Capability => ({
  id: 1,
  position: 1,
  statement: 'statement',
  howToTell: 'how to tell',
  name: null,
  shortName: 'statement',
  createdBy: 'someone',
  createdAt: '2026-01-01T00:00:00Z',
  updatedAt: '2026-01-01T00:00:00Z',
  state: 'not_checked',
  newestVerdict: null,
  servedBy: [],
  ...over,
});

beforeEach(() => vi.resetAllMocks());

describe('the level select', () => {
  it('offers every level but 0, each by number and name', () => {
    const choices = levelChoices([0, 1, 2].map(level));
    expect(choices.map(levelLabel)).toEqual(['1 · Name 1', '2 · Name 2']);
  });

  it('says what the chosen level is, means and is proved by', () => {
    expect(meansOf(level(6))).toEqual({ head: 'TRL 6, Beta.', meaning: 'Meaning 6.', proof: 'Proof 6.' });
  });
});

describe('unplaced', () => {
  it('keeps the capabilities in no area, whether the area is null or left out', () => {
    const rows = [capability({ id: 1 }), capability({ id: 2, areaId: null }), capability({ id: 3, areaId: 7 })];
    expect(unplaced(rows).map((c) => c.id)).toEqual([1, 2]);
  });
});

describe('the writes', () => {
  it('adds to an area with no position, the words trimmed', async () => {
    expect(await writeAddHere(4, 7, 3, ' It works ', ' Try it ', ' Short ')).toBeNull();
    expect(addProjectCapability).toHaveBeenCalledWith(4, {
      statement: 'It works',
      howToTell: 'Try it',
      name: 'Short',
      areaId: 7,
      level: 3,
    });
  });

  it('writes the words, the name, the area and the level on an edit, a blank name clearing it', async () => {
    expect(await writeEditHere(9, 7, 5, 'It works', 'Try it', '  ')).toBeNull();
    expect(editCapabilityById).toHaveBeenCalledWith(9, {
      statement: 'It works',
      howToTell: 'Try it',
      name: '',
      areaId: 7,
      level: 5,
    });
  });

  it('places with the area and level alone', async () => {
    await writePlace(9, 7, 6);
    expect(editCapabilityById).toHaveBeenCalledWith(9, { areaId: 7, level: 6 });
  });

  it('takes out by sending both as null', async () => {
    await writeTakeOut(9);
    expect(editCapabilityById).toHaveBeenCalledWith(9, { areaId: null, level: null });
  });

  it('removes by id', async () => {
    expect(await writeRemoveHere(9)).toBeNull();
    expect(removeCapabilityById).toHaveBeenCalledWith(9);
  });

  it('answers the refusal in the server\'s words, never throwing', async () => {
    vi.mocked(addProjectCapability).mockRejectedValue(new Error('too long'));
    vi.mocked(editCapabilityById).mockRejectedValue(new Error('not there'));
    vi.mocked(removeCapabilityById).mockRejectedValue(new Error('gone'));

    expect(await writeAddHere(4, 7, 3, 'a', 'b', '')).toBe('too long');
    expect(await writeEditHere(9, 7, 3, 'a', 'b', '')).toBe('not there');
    expect(await writePlace(9, 7, 3)).toBe('not there');
    expect(await writeTakeOut(9)).toBe('not there');
    expect(await writeRemoveHere(9)).toBe('gone');
  });
});

describe('meansOf for a project with a ladder', () => {
  it('heads the means with Level and the ladder\'s stage name', () => {
    expect(meansOf({ ...level(3), label: 'Level', stageName: 'Ideas' }).head).toBe('Level 3, Ideas.');
  });

  it('carries an empty proof as it is, for the form to leave out', () => {
    expect(meansOf({ ...level(3), label: 'Level', proof: '' }).proof).toBe('');
  });

  it('heads a house level with TRL and its stage word', () => {
    expect(meansOf(level(6)).head).toBe('TRL 6, Beta.');
  });
});
