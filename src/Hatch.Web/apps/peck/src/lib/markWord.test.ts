import { describe, expect, it } from 'vitest';
import { markWord, replaceWord } from './markWord';

describe('markWord', () => {
  it.each(['@', '>', '→'] as const)('reads a word that starts with %s, with nothing typed after it', (mark) => {
    expect(markWord(`Call ${mark}`, 6)).toEqual({ mark, typed: '', from: 5, to: 6 });
  });

  it('reads the letters typed after the mark', () => {
    expect(markWord('Call @ma', 8)).toEqual({ mark: '@', typed: 'ma', from: 5, to: 8 });
    expect(markWord('→Théo', 5)).toEqual({ mark: '→', typed: 'Théo', from: 0, to: 5 });
  });

  it('reads only up to the caret, and ends the word where the spaces begin', () => {
    expect(markWord('Call @mary now', 8)).toEqual({ mark: '@', typed: 'ma', from: 5, to: 10 });
  });

  it('is nothing where the word does not begin with a mark', () => {
    expect(markWord('a@b', 3)).toBeNull();
    expect(markWord('mail me@home', 12)).toBeNull();
    expect(markWord('plain words', 5)).toBeNull();
    expect(markWord('', 0)).toBeNull();
  });

  it('is nothing with the caret in front of the mark, or on a space after the word', () => {
    expect(markWord('Call @ma', 5)).toBeNull();
    expect(markWord('Call @ma ', 9)).toBeNull();
  });

  it('is the word of its own, not an earlier one', () => {
    expect(markWord('@mary buy seed', 14)).toBeNull();
  });
});

describe('replaceWord', () => {
  it('puts the whole name and one space in place of the word, and the caret after the space', () => {
    const line = 'Call @ma';
    const word = markWord(line, line.length)!;

    expect(replaceWord(line, word, 'Mary Hale')).toEqual({ text: 'Call Mary Hale ', caret: 15 });
  });

  it('replaces a word in the middle of the line, and does not double the space after it', () => {
    const line = 'Call @ma now';
    const word = markWord(line, 8)!;

    expect(replaceWord(line, word, 'Mary')).toEqual({ text: 'Call Mary now', caret: 10 });
  });

  it('replaces the whole word even where the caret is inside it', () => {
    const line = '@mary';
    const word = markWord(line, 3)!;

    expect(replaceWord(line, word, 'Maria')).toEqual({ text: 'Maria ', caret: 6 });
  });
});
