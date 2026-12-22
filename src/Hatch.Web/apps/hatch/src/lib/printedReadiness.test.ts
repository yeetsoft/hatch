import { afterEach, describe, expect, it, vi } from 'vitest';
import { readInjected } from './printedReadiness';

/* No DOM runner: the window is whatever the case says it is. */
const on = (injected: unknown) => vi.stubGlobal('window', { __hatchReadiness: injected });

afterEach(() => vi.unstubAllGlobals());

describe('the readiness put on the window', () => {
  it('is handed back as it is', () => {
    const injected = { read: { projects: [] }, written: 'client' };
    on(injected);

    expect(readInjected()).toBe(injected);
  });

  it.each([undefined, null, '', 'a read', 7, {}, { read: null }, { read: 'no' }, { read: {} }, { read: { projects: 'no' } }])(
    'is none for %j, so the page reads its own',
    (injected) => {
      on(injected);

      expect(readInjected()).toBeNull();
    },
  );

  it('is none with nothing on the window', () => {
    vi.stubGlobal('window', {});

    expect(readInjected()).toBeNull();
  });

  it('is none where there is no window', () => {
    expect(readInjected()).toBeNull();
  });
});
