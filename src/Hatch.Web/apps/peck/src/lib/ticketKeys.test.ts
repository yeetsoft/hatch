import { describe, expect, it } from 'vitest';
import { insertAtCaret, keyPattern, keysIn } from './ticketKeys';

describe('keyPattern', () => {
  const matches = (text: string) => [...text.matchAll(keyPattern())].map((match) => match[0]);

  it('finds a key in any case, with two to six characters before the dash', () => {
    expect(matches('did HA-12 and ha-13, then AB-1 and ABCDEF-9')).toEqual(['HA-12', 'ha-13', 'AB-1', 'ABCDEF-9']);
  });

  it('does not find what is not a key: a leading zero, a digit or underscore before it, a long prefix, a trailing word character', () => {
    expect(matches('HA-0 HA-012 1HA-12 _HA-12 HA-12x HA-12_ ABCDEFG-1 A-1 1A-2')).toEqual([]);
  });

  it('finds a key beside punctuation', () => {
    expect(matches('(HA-12), "HA-13". HA-14!')).toEqual(['HA-12', 'HA-13', 'HA-14']);
  });
});

describe('keysIn', () => {
  it('lists each key once, upper-cased, in order of first appearance', () => {
    expect(keysIn('ha-2 then HA-1, ha-2 again, HA-1')).toEqual(['HA-2', 'HA-1']);
  });
});

describe('insertAtCaret', () => {
  it('writes the key in an empty box, with no spaces', () => {
    expect(insertAtCaret('', 0, 0, 'HA-12')).toEqual({ text: 'HA-12', caret: 5 });
  });

  it('puts a space before the key where a word comes before it, and after it where a word follows', () => {
    expect(insertAtCaret('fixed the door', 14, 14, 'HA-12')).toEqual({ text: 'fixed the door HA-12', caret: 20 });
    expect(insertAtCaret('door', 0, 0, 'HA-12')).toEqual({ text: 'HA-12 door', caret: 5 });
    expect(insertAtCaret('fixeddoor', 5, 5, 'HA-12')).toEqual({ text: 'fixed HA-12 door', caret: 11 });
  });

  it('adds no space beside whitespace', () => {
    expect(insertAtCaret('fixed  door', 6, 6, 'HA-12')).toEqual({ text: 'fixed HA-12 door', caret: 11 });
    expect(insertAtCaret('fixed\n', 6, 6, 'HA-12')).toEqual({ text: 'fixed\nHA-12', caret: 11 });
  });

  it('replaces what is selected', () => {
    expect(insertAtCaret('fix the door', 4, 7, 'HA-12')).toEqual({ text: 'fix HA-12 door', caret: 9 });
  });

  it('reads a selection past the ends, or backwards, as the nearest sensible one', () => {
    expect(insertAtCaret('abc', 10, 20, 'HA-1')).toEqual({ text: 'abc HA-1', caret: 8 });
    expect(insertAtCaret('abc', 2, 1, 'HA-1')).toEqual({ text: 'ab HA-1 c', caret: 7 });
  });

  it('answers null where the result would pass the limit, and fits one exactly at it', () => {
    expect(insertAtCaret('1234567', 7, 7, 'HA-12', 12)).toBeNull();
    expect(insertAtCaret('123456', 6, 6, 'HA-12', 12)).toEqual({ text: '123456 HA-12', caret: 12 });
  });
});
