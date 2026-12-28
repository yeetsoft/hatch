import { describe, expect, it } from 'vitest';
import { labelOf, labelOfLevels, levelsOf, renamedCount, stageNameOf, stagesOf } from './readinessLadder';
import type { ReadinessLadder, ReadinessLevel, ReadinessStage } from '../types';

const HOUSE = ['Not yet at level 1', 'Basic principles', 'Concept', 'Proof of concept', 'Works in the lab', 'Works in a relevant setting', 'Shown in a relevant setting', 'Shown in operation', 'Complete and qualified', 'Proven in operation'];
const STAGE = ['Concept', 'Concept', 'Concept', 'Concept', 'Prototype', 'Prototype', 'Beta', 'Live', 'Live', 'Live'];

const levels: ReadinessLevel[] = HOUSE.map((name, level) => ({
  level,
  name,
  stage: STAGE[level],
  meaning: level === 0 ? '' : `House meaning ${level}.`,
  proof: level === 0 ? '' : `House proof ${level}.`,
}));

const stages: ReadinessStage[] = [
  { name: 'Concept', from: 1, to: 3, summary: 'House concept summary.' },
  { name: 'Prototype', from: 4, to: 5, summary: 'House prototype summary.' },
  { name: 'Beta', from: 6, to: 6, summary: 'House beta summary.' },
  { name: 'Live', from: 7, to: 9, summary: 'House live summary.' },
];

/** A ladder that names level 3 and its meaning, names level 4 only, and renames the Concept stage. */
const ladder: ReadinessLadder = {
  version: 2,
  stages: [
    { stage: 'Concept', name: 'Ideas' },
    { stage: 'Prototype', name: 'Prototype' },
    { stage: 'Beta', name: 'Beta' },
    { stage: 'Live', name: 'Live' },
  ],
  levels: Array.from({ length: 9 }, (_, i) => {
    const level = i + 1;
    return {
      level,
      name: level === 3 ? 'Sketched' : level === 4 ? 'Clickable' : HOUSE[level],
      meaning: level === 3 ? 'Drawn on paper.' : `House meaning ${level}.`,
      nameFromLadder: level === 3 || level === 4,
      meaningFromLadder: level === 3,
      files: 'none',
      design: false,
      preApproved: false,
    };
  }),
};

describe('the label a level goes by', () => {
  it('is TRL with no ladder, and Level with any ladder', () => {
    expect(labelOf(null)).toBe('TRL');
    expect(labelOf(undefined)).toBe('TRL');
    expect(labelOf(ladder)).toBe('Level');
  });

  it('is Level even for a ladder that renames nothing', () => {
    const plain = { ...ladder, levels: ladder.levels.map((l) => ({ ...l, nameFromLadder: false, meaningFromLadder: false })) };
    expect(labelOf(plain)).toBe('Level');
    expect(renamedCount(plain)).toBe(0);
  });

  it('is read back from a scale of levels', () => {
    expect(labelOfLevels(levelsOf(levels, ladder))).toBe('Level');
    expect(labelOfLevels(levelsOf(levels, null))).toBe('TRL');
  });
});

describe('levelsOf', () => {
  it('hands back the house levels, unchanged, with no ladder', () => {
    expect(levelsOf(levels, null)).toEqual(levels);
    expect(levelsOf(levels, undefined)).toEqual(levels);
  });

  it('takes name and meaning from the ladder, and drops the proof where the meaning is the ladder\'s', () => {
    const scale = levelsOf(levels, ladder);
    const three = scale[3];

    expect(three.name).toBe('Sketched');
    expect(three.meaning).toBe('Drawn on paper.');
    expect(three.proof).toBe('');
  });

  it('keeps the proof for a level with only its name changed', () => {
    const four = levelsOf(levels, ladder)[4];

    expect(four.name).toBe('Clickable');
    expect(four.meaning).toBe('House meaning 4.');
    expect(four.proof).toBe('House proof 4.');
  });

  it('keeps the house stage word, which keys the colours, and carries the ladder\'s stage name beside it', () => {
    const one = levelsOf(levels, ladder)[1];

    expect(one.stage).toBe('Concept');
    expect(one.stageName).toBe('Ideas');
    expect(levelsOf(levels, ladder)[5].stageName).toBe('Prototype');
  });

  it('labels every level Level, and keeps level 0 as the house has it', () => {
    const scale = levelsOf(levels, ladder);

    expect(scale.every((l) => l.label === 'Level')).toBe(true);
    expect(scale[0].name).toBe('Not yet at level 1');
    expect(scale[0].stageName).toBe('Ideas');
  });
});

describe('stagesOf', () => {
  it('hands back the house stages with no ladder', () => {
    expect(stagesOf(stages, null)).toEqual(stages);
  });

  it('names a renamed stage and empties its house summary', () => {
    const [concept, prototype] = stagesOf(stages, ladder);

    expect(concept).toMatchObject({ name: 'Ideas', from: 1, to: 3, summary: '' });
    expect(prototype.summary).toBe('House prototype summary.');
  });

  it('names a stage by its house word', () => {
    expect(stageNameOf('Concept', ladder)).toBe('Ideas');
    expect(stageNameOf('Concept', null)).toBe('Concept');
    expect(stageNameOf('Unknown', ladder)).toBe('Unknown');
  });
});

describe('renamedCount', () => {
  it('counts the levels that carry a name of the ladder\'s own', () => {
    expect(renamedCount(ladder)).toBe(2);
    expect(renamedCount(null)).toBe(0);
  });
});
