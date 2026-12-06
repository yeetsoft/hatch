import { describe, expect, it } from 'vitest';
import { TITLE_MOST, TOO_LONG } from './captureLine';
import { splitOutcome } from './splitOutcome';

describe('splitOutcome', () => {
  it('is nothing until both titles say something', () => {
    expect(splitOutcome('Write it up', 'Write it up', '')).toEqual({ kind: 'none' });
    expect(splitOutcome('Write it up', 'Write it up', '   ')).toEqual({ kind: 'none' });
    expect(splitOutcome('Write it up', '', 'Send it')).toEqual({ kind: 'none' });
  });

  it('leaves the first alone where its title is the same once trimmed', () => {
    expect(splitOutcome('Write it up', '  Write it up ', ' Send it ')).toEqual({ kind: 'split', rename: null, second: 'Send it' });
  });

  it('renames the first where its title changed, trimmed', () => {
    expect(splitOutcome('Write it up', ' Draft it ', 'Send it')).toEqual({ kind: 'split', rename: 'Draft it', second: 'Send it' });
  });

  it('reads a newline as a space, since a title is one line', () => {
    expect(splitOutcome('Write it up', 'Write it up', 'Send\nit')).toEqual({ kind: 'split', rename: null, second: 'Send it' });
  });

  it('takes titles of the most characters and refuses one more', () => {
    expect(splitOutcome('a', 'b'.repeat(TITLE_MOST), 'c'.repeat(TITLE_MOST))).toMatchObject({ kind: 'split' });
    expect(splitOutcome('a', 'b'.repeat(TITLE_MOST + 1), 'c')).toEqual({ kind: 'refused', sentence: TOO_LONG });
    expect(splitOutcome('a', 'b', 'c'.repeat(TITLE_MOST + 1))).toEqual({ kind: 'refused', sentence: TOO_LONG });
  });
});
