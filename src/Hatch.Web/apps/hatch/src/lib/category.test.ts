import { describe, expect, it } from 'vitest';
import { categoryAtFiling, categoryStep, categoryWord, CATEGORIES } from './category';

describe('CATEGORIES', () => {
  it('are in the band order', () => {
    expect(CATEGORIES.map((category) => category.name)).toEqual(['feature', 'bug', 'none']);
    expect(CATEGORIES.map((category) => category.word)).toEqual(['Feature', 'Bug', 'None']);
  });

  it('gives each category a glyph of its own, so colour never carries the category alone', () => {
    const glyphs = CATEGORIES.map((category) => category.glyph);
    expect(glyphs.every((glyph) => glyph !== '')).toBe(true);
    expect(new Set(glyphs).size).toBe(3);
  });

  it('says a sentence for each', () => {
    expect(CATEGORIES.every((category) => category.says.endsWith('.'))).toBe(true);
  });
});

describe('categoryStep', () => {
  it('reads none for a missing category or one it does not know', () => {
    expect(categoryStep(undefined).name).toBe('none');
    expect(categoryStep(null).name).toBe('none');
    expect(categoryStep('nonsense').name).toBe('none');
    expect(categoryStep('bug').name).toBe('bug');
  });
});

describe('categoryWord', () => {
  it('names a category by its word', () => {
    expect(categoryWord('feature')).toBe('Feature');
    expect(categoryWord('none')).toBe('None');
  });

  it('falls back to the raw name, or none', () => {
    expect(categoryWord('odd')).toBe('odd');
    expect(categoryWord(undefined)).toBe('none');
  });
});

describe('categoryAtFiling', () => {
  it("is the server's rule: the one named, else Bug for a bug, else the parent's, else None", () => {
    expect(categoryAtFiling('feature', 'bug', 'none')).toBe('feature');
    expect(categoryAtFiling('none', 'bug', 'feature')).toBe('none');
    expect(categoryAtFiling(null, 'bug', 'feature')).toBe('bug');
    expect(categoryAtFiling(null, 'task', 'feature')).toBe('feature');
    expect(categoryAtFiling(null, 'task', null)).toBe('none');
    expect(categoryAtFiling(undefined, 'story', undefined)).toBe('none');
  });
});
