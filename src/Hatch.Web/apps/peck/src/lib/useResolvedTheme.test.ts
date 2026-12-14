import { describe, expect, it } from 'vitest';
import { schemeOf } from './useResolvedTheme';

describe('schemeOf', () => {
  it('is dark when the query matches', () => {
    expect(schemeOf(true)).toBe('dark');
  });

  it('is light otherwise, with no third answer', () => {
    expect(schemeOf(false)).toBe('light');
  });
});
