import { describe, expect, it } from 'vitest';
import { linkWords, peckTodoHref } from './linkedTodos';

describe('linkWords', () => {
  it('says each of the three links in words', () => {
    expect(linkWords('pulled-in')).toBe('Pulled in from this ticket');
    expect(linkWords('filed')).toBe('This ticket was filed from it');
    expect(linkWords('waits')).toBe('Waits on this ticket');
  });
});

describe('peckTodoHref', () => {
  it('is the todo inside its list, in Peck', () => {
    expect(peckTodoHref('TODO', 'TODO-7')).toBe('/peck/lists/TODO/todos/TODO-7');
  });

  it('encodes a key that is not plain', () => {
    expect(peckTodoHref('a b', 'x/y')).toBe('/peck/lists/a%20b/todos/x%2Fy');
  });
});
