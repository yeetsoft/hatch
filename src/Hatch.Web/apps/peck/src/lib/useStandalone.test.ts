import { afterEach, describe, expect, it, vi } from 'vitest';
import { isStandalone, readStandalone } from './useStandalone';

describe('isStandalone', () => {
  it('is true when either signal is', () => {
    expect(isStandalone(false, false)).toBe(false);
    expect(isStandalone(true, false)).toBe(true);
    expect(isStandalone(false, true)).toBe(true);
    expect(isStandalone(true, true)).toBe(true);
  });
});

const readSnapshot = readStandalone;

const matchMediaOf = (matches: boolean) =>
  vi.fn((query: string) => ({ matches: matches && query.includes('display-mode: standalone') }));

describe('readStandalone', () => {
  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it('is true from the display mode alone', () => {
    vi.stubGlobal('matchMedia', matchMediaOf(true));
    vi.stubGlobal('navigator', {});
    expect(readSnapshot()).toBe(true);
  });

  it('is true from the iOS flag alone', () => {
    vi.stubGlobal('matchMedia', matchMediaOf(false));
    vi.stubGlobal('navigator', { standalone: true });
    expect(readSnapshot()).toBe(true);
  });

  it('is false with neither signal', () => {
    vi.stubGlobal('matchMedia', matchMediaOf(false));
    vi.stubGlobal('navigator', { standalone: false });
    expect(readSnapshot()).toBe(false);
  });

  it('is false where there is no matchMedia at all', () => {
    vi.stubGlobal('matchMedia', undefined);
    vi.stubGlobal('navigator', {});
    expect(readSnapshot()).toBe(false);
  });
});
