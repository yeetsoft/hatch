import { describe, expect, it } from 'vitest';
import { STAND_IN_WORDS, TITLE_LEVELS, titleLevelStep, titleLevelWord } from './titleLevel';

describe('TITLE_LEVELS', () => {
  it('are in the band order', () => {
    expect(TITLE_LEVELS.map((level) => level.name)).toEqual(['rewrite', 'tidy', 'locked']);
    expect(TITLE_LEVELS.map((level) => level.word)).toEqual(['Rewrite', 'Tidy', 'Locked']);
  });

  it('gives each level a glyph of its own, so colour never carries the level alone', () => {
    const glyphs = TITLE_LEVELS.map((level) => level.glyph);
    expect(glyphs.every((glyph) => glyph !== '')).toBe(true);
    expect(new Set(glyphs).size).toBe(3);
  });

  it('says what a session may do at each level', () => {
    expect(TITLE_LEVELS.map((level) => level.allows)).toEqual([
      'A session may give it a new title.',
      'A session may fix its spelling, grammar and length, and it stays recognisably as written.',
      'A session may not change it.',
    ]);
  });
});

describe('titleLevelStep', () => {
  it('reads tidy for a missing level or one it does not know', () => {
    expect(titleLevelStep(undefined).name).toBe('tidy');
    expect(titleLevelStep(null).name).toBe('tidy');
    expect(titleLevelStep('nonsense').name).toBe('tidy');
    expect(titleLevelStep('locked').name).toBe('locked');
  });
});

describe('titleLevelWord', () => {
  it('names a level by its word', () => {
    expect(titleLevelWord('tidy')).toBe('Tidy');
    expect(titleLevelWord('locked')).toBe('Locked');
  });

  it('falls back to the raw name, or none', () => {
    expect(titleLevelWord('odd')).toBe('odd');
    expect(titleLevelWord(undefined)).toBe('none');
  });
});

describe('STAND_IN_WORDS', () => {
  it('says the board made the title up and a session may replace it', () => {
    expect(STAND_IN_WORDS).toBe('The board made this title up, so a session may still replace it.');
  });
});
