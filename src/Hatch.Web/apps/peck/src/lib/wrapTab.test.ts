import { describe, expect, it } from 'vitest';
import { wrapTab } from './wrapTab';

const a = { name: 'a' } as unknown as Element;
const b = { name: 'b' } as unknown as Element;
const c = { name: 'c' } as unknown as Element;

describe('wrapTab', () => {
  it('sends Tab from the last control to the first', () => {
    expect(wrapTab([a, b, c], c, false)).toBe(a);
  });

  it('sends Shift+Tab from the first control to the last', () => {
    expect(wrapTab([a, b, c], a, true)).toBe(c);
  });

  it('leaves the move in between to the browser', () => {
    expect(wrapTab([a, b, c], b, false)).toBeNull();
    expect(wrapTab([a, b, c], b, true)).toBeNull();
    expect(wrapTab([a, b, c], a, false)).toBeNull();
    expect(wrapTab([a, b, c], c, true)).toBeNull();
  });

  it('brings the focus in from outside the sheet, at either end', () => {
    expect(wrapTab([a, b], null, false)).toBe(a);
    expect(wrapTab([a, b], null, true)).toBe(b);
    expect(wrapTab([a, b], c, false)).toBe(a);
  });

  it('has nothing to do for a sheet with nothing to focus', () => {
    expect(wrapTab([], null, false)).toBeNull();
  });
});
