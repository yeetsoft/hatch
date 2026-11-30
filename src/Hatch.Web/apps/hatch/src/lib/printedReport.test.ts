import { afterEach, describe, expect, it, vi } from 'vitest';
import { readInjected } from './printedReport';

/* No DOM runner: the window is whatever the case says it is. */
const on = (injected: unknown) => vi.stubGlobal('window', { __hatchReport: injected });

afterEach(() => vi.unstubAllGlobals());

describe('the report put on the window', () => {
  it('is handed back as it is', () => {
    const injected = { report: { ambitions: [] }, reader: 'client' };
    on(injected);

    expect(readInjected()).toBe(injected);
  });

  it.each([undefined, null, '', 'a report', 7, {}, { report: null }, { report: 'no' }])(
    'is none for %j, so the page reads its own',
    (injected) => {
      on(injected);

      expect(readInjected()).toBeNull();
    },
  );

  it('is none where there is no window', () => {
    expect(readInjected()).toBeNull();
  });
});
