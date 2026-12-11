import { describe, expect, it, vi } from 'vitest';
import { DEMO_PATH_PARAM, restoreDemoPath } from './deepLink';

const BASE = '/hatch/demo/';

function restored(search: string, base = BASE): string | undefined {
  const replaceState = vi.fn();
  restoreDemoPath({ search }, { replaceState }, base);
  return replaceState.mock.calls[0]?.[2];
}

describe('restoreDemoPath', () => {
  it('puts back an address under the base, with its query and fragment', () => {
    const typed = `${BASE}issues/HA-1?tab=x#c2`;
    expect(restored(`?${DEMO_PATH_PARAM}=${encodeURIComponent(typed)}`)).toBe(typed);
  });

  it('does nothing without the parameter', () => {
    expect(restored('')).toBeUndefined();
    expect(restored('?other=1')).toBeUndefined();
  });

  it('keeps the state null, so the router sees an ordinary entry', () => {
    const replaceState = vi.fn();
    restoreDemoPath({ search: `?${DEMO_PATH_PARAM}=${encodeURIComponent(`${BASE}docs/x`)}` }, { replaceState }, BASE);
    expect(replaceState).toHaveBeenCalledWith(null, '', `${BASE}docs/x`);
  });

  it('drops a value that is protocol-relative, keeping the base', () => {
    expect(restored(`?${DEMO_PATH_PARAM}=${encodeURIComponent('//evil.invalid/x')}`, '/')).toBe('/');
    expect(restored(`?${DEMO_PATH_PARAM}=${encodeURIComponent('/\\evil.invalid/x')}`, '/')).toBe('/');
  });

  it('drops a value outside the base, keeping the base', () => {
    for (const value of ['/elsewhere/', 'https://evil.invalid/', '/hatch/demox/', '/hatch/', 'issues/HA-1']) {
      expect(restored(`?${DEMO_PATH_PARAM}=${encodeURIComponent(value)}`), value).toBe(BASE);
    }
  });
});
