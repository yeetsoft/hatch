import { describe, expect, it } from 'vitest';
import { designMarkTitle, designStateFact } from './design';

const now = new Date('2026-12-15T12:00:00Z');

describe('designMarkTitle', () => {
  it('says how long ago the mark was turned on while the design waits', () => {
    expect(designMarkTitle('2026-12-12T12:00:00Z', null, now)).toBe('Marked for design 3 days ago');
    expect(designMarkTitle('2026-12-15T09:00:00Z', undefined, now)).toBe('Marked for design 3 hours ago');
  });

  it('says only Marked for design when the mark has no readable time', () => {
    expect(designMarkTitle(null, null, now)).toBe('Marked for design');
    expect(designMarkTitle(undefined, undefined, now)).toBe('Marked for design');
    expect(designMarkTitle('not a date', null, now)).toBe('Marked for design');
  });

  it('says how long ago the design was done once it is', () => {
    expect(designMarkTitle('2026-12-01T00:00:00Z', '2026-12-15T09:00:00Z', now)).toBe('Designed 3 hours ago');
    expect(designMarkTitle(null, '2026-12-13T12:00:00Z', now)).toBe('Designed 2 days ago');
  });

  it('says only Designed for a done date it cannot read', () => {
    expect(designMarkTitle('2026-12-12T12:00:00Z', 'not a date', now)).toBe('Designed');
  });
});

describe('designStateFact', () => {
  it('says the issue waits while the design is not done', () => {
    expect(designStateFact(null, now)).toBe('Waiting for design');
    expect(designStateFact(undefined, now)).toBe('Waiting for design');
  });

  it('says how long ago the design was done', () => {
    expect(designStateFact('2026-12-13T12:00:00Z', now)).toBe('Designed 2 days ago');
  });

  it('says only Designed for a date it cannot read', () => {
    expect(designStateFact('not a date', now)).toBe('Designed');
  });
});
