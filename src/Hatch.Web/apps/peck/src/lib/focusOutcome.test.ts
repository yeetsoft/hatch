import { afterEach, describe, expect, it } from 'vitest';
import { clearOutcome, outcomeWords, peekOutcome, setOutcome } from './focusOutcome';

afterEach(() => clearOutcome());

describe('the outcome left for the list', () => {
  it('is there to be read, as often as it is read, until it is cleared', () => {
    setOutcome({ list: 'FERN', done: 2 });

    expect(peekOutcome('FERN')).toEqual({ list: 'FERN', done: 2 });
    expect(peekOutcome('FERN')).toEqual({ list: 'FERN', done: 2 });
    clearOutcome();
    expect(peekOutcome('FERN')).toBeNull();
  });

  it('is for the list it was left for, and no other', () => {
    setOutcome({ list: 'FERN', done: 2 });

    expect(peekOutcome('OAK')).toBeNull();
  });

  it('is replaced by the next one left', () => {
    setOutcome({ list: 'FERN', done: 2 });
    setOutcome({ list: 'FERN', done: 5 });

    expect(peekOutcome('FERN')?.done).toBe(5);
  });
});

describe('outcomeWords', () => {
  it('says how many were done in focus and how many are left above the line', () => {
    expect(outcomeWords(3, 2)).toBe('3 done in focus · 2 left above the line');
  });

  it('says none and nothing where there are none', () => {
    expect(outcomeWords(0, 2)).toBe('none done in focus · 2 left above the line');
    expect(outcomeWords(3, 0)).toBe('3 done in focus · nothing left above the line');
  });
});
