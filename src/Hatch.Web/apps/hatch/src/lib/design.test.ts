import { describe, expect, it } from 'vitest';
import { designMarkTitle } from './design';

const now = new Date('2026-12-15T12:00:00Z');

describe('designMarkTitle', () => {
  it('says what the mark asks for while the design waits', () => {
    const said = 'Design - a design session runs before this is broken down, and asks before it chooses';

    expect(designMarkTitle(null, now)).toBe(said);
    expect(designMarkTitle(undefined, now)).toBe(said);
  });

  it('says how long ago the design was done', () => {
    expect(designMarkTitle('2026-12-15T09:00:00Z', now)).toBe('Designed 3 hours ago');
    expect(designMarkTitle('2026-12-13T12:00:00Z', now)).toBe('Designed 2 days ago');
  });

  it('says only Designed for a date it cannot read', () => {
    expect(designMarkTitle('not a date', now)).toBe('Designed');
  });
});
