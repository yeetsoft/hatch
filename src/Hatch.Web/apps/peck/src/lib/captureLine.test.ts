import { describe, expect, it } from 'vitest';
import { captureOutcome, TITLE_MOST, TOO_LONG } from './captureLine';

describe('captureOutcome', () => {
  it('makes a todo of the line, trimmed', () => {
    expect(captureOutcome('  Buy seed  ')).toEqual({ kind: 'make', title: 'Buy seed' });
  });

  it.each(['', ' ', '   \t  '])('makes nothing of %j, and says nothing', (typed) => {
    expect(captureOutcome(typed)).toEqual({ kind: 'nothing' });
  });

  it('takes a line of exactly the most', () => {
    const title = 'a'.repeat(TITLE_MOST);
    expect(captureOutcome(title)).toEqual({ kind: 'make', title });
  });

  it('refuses a line over the most with a sentence', () => {
    expect(captureOutcome('a'.repeat(TITLE_MOST + 1))).toEqual({ kind: 'refused', sentence: TOO_LONG });
  });

  it('counts the trimmed line, not the spaces around it', () => {
    expect(captureOutcome(`  ${'a'.repeat(TITLE_MOST)}  `).kind).toBe('make');
  });
});
