import { describe, expect, it } from 'vitest';
import { byName, listToOpen } from './opening';

const list = (key: string, name: string) => ({ key, full: { name } });

describe('byName', () => {
  it('sorts without regard to case', () => {
    expect(byName([list('B', 'bravo'), list('A', 'Alpha'), list('C', 'Charlie')]).map((l) => l.key)).toEqual(['A', 'B', 'C']);
  });

  it('breaks a tie by key', () => {
    expect(byName([list('Z', 'Same'), list('A', 'same')]).map((l) => l.key)).toEqual(['A', 'Z']);
  });

  it('leaves the list it was given alone', () => {
    const given = [list('B', 'b'), list('A', 'a')];
    byName(given);
    expect(given.map((l) => l.key)).toEqual(['B', 'A']);
  });
});

describe('listToOpen', () => {
  const lists = [list('B', 'Beta'), list('A', 'alpha')];

  it('opens the last list while the phone still holds it', () => {
    expect(listToOpen(lists, 'B')).toBe('B');
  });

  it('opens the first by name where none was used', () => {
    expect(listToOpen(lists, undefined)).toBe('A');
  });

  it('ignores a last list the phone no longer holds', () => {
    expect(listToOpen(lists, 'GONE')).toBe('A');
  });

  it('opens nothing where the phone holds no list', () => {
    expect(listToOpen([], 'B')).toBeUndefined();
  });
});
