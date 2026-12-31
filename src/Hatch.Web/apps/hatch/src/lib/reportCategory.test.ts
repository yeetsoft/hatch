import { describe, expect, it } from 'vitest';
import { CATEGORY, CATEGORY_OPTIONS, resolveCategory, withCategory } from './reportCategory';

describe('resolveCategory', () => {
  it('reads each of the three words', () => {
    expect(resolveCategory(new URLSearchParams('category=feature'))).toBe('feature');
    expect(resolveCategory(new URLSearchParams('category=bug'))).toBe('bug');
    expect(resolveCategory(new URLSearchParams('category=none'))).toBe('none');
  });

  it('reads nothing, a blank, or a word it does not know as Any', () => {
    expect(resolveCategory(new URLSearchParams())).toBeNull();
    expect(resolveCategory(new URLSearchParams('category='))).toBeNull();
    expect(resolveCategory(new URLSearchParams('category=chore'))).toBeNull();
    expect(resolveCategory(new URLSearchParams('category=Bug'))).toBeNull();
  });
});

describe('withCategory', () => {
  it('sets the category and keeps every other param', () => {
    const next = withCategory(new URLSearchParams('type=story&project=HA&project=AER'), 'bug');

    expect(next.get(CATEGORY)).toBe('bug');
    expect(next.get('type')).toBe('story');
    expect(next.getAll('project')).toEqual(['HA', 'AER']);
  });

  it('replaces an earlier choice, and writes nothing for Any', () => {
    expect(withCategory(new URLSearchParams('category=bug'), 'feature').getAll(CATEGORY)).toEqual(['feature']);
    expect(withCategory(new URLSearchParams('category=bug&type=story'), null).toString()).toBe('type=story');
  });

  it('never changes the params it was given', () => {
    const params = new URLSearchParams('category=bug');
    withCategory(params, null);

    expect(params.toString()).toBe('category=bug');
  });
});

describe('CATEGORY_OPTIONS', () => {
  it('offers Any first, then Feature, Bug and None', () => {
    expect(CATEGORY_OPTIONS).toEqual([
      { value: '', text: 'Any' },
      { value: 'feature', text: 'Feature' },
      { value: 'bug', text: 'Bug' },
      { value: 'none', text: 'None' },
    ]);
  });
});
