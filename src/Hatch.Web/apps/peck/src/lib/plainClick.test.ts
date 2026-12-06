import { describe, expect, it } from 'vitest';
import { isPlainClick } from './plainClick';

describe('isPlainClick', () => {
  it('is a plain left click with nothing held', () => {
    expect(isPlainClick({})).toBe(true);
    expect(isPlainClick({ button: 0 })).toBe(true);
  });

  it('leaves a modified click to the browser', () => {
    expect(isPlainClick({ metaKey: true })).toBe(false);
    expect(isPlainClick({ ctrlKey: true })).toBe(false);
    expect(isPlainClick({ shiftKey: true })).toBe(false);
    expect(isPlainClick({ altKey: true })).toBe(false);
  });

  it('leaves the middle button alone', () => {
    expect(isPlainClick({ button: 1 })).toBe(false);
  });
});
