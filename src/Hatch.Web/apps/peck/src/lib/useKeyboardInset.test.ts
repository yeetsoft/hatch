import { describe, expect, it, vi } from 'vitest';

/* There is no DOM here to render into, so `useEffect` is stood in for: the
   effect is kept, and run and cleaned up by hand, as useBusy.test.ts does. */
let effect: (() => void | (() => void)) | undefined;
vi.mock('react', () => ({
  useEffect: (run: () => void | (() => void)) => {
    effect = run;
  },
}));

function fakeViewport() {
  const listeners: Record<string, (() => void)[]> = { resize: [], scroll: [] };
  return {
    height: 600,
    offsetTop: 0,
    addEventListener: (type: string, listener: () => void) => listeners[type].push(listener),
    removeEventListener: (type: string, listener: () => void) => {
      listeners[type] = listeners[type].filter((one) => one !== listener);
    },
    fire(type: string) {
      for (const listener of listeners[type]) listener();
    },
  };
}

function fakeRoot() {
  const properties = new Map<string, string>();
  return {
    style: {
      setProperty: (name: string, value: string) => properties.set(name, value),
      removeProperty: (name: string) => properties.delete(name),
    },
    get: (name: string) => properties.get(name),
  };
}

const { useKeyboardInset } = await import('./useKeyboardInset');

describe('useKeyboardInset', () => {
  it('sets the inset from how far the viewport has shrunk, and clears it on cleanup', () => {
    const viewport = fakeViewport();
    const root = fakeRoot();
    vi.stubGlobal('window', { visualViewport: viewport, innerHeight: 844 });
    vi.stubGlobal('document', { documentElement: root });

    useKeyboardInset();
    const cleanup = effect!();

    expect(root.get('--peck-keyboard')).toBe('244px');

    viewport.height = 844;
    viewport.fire('resize');
    expect(root.get('--peck-keyboard')).toBe('0px');

    cleanup?.();
    expect(root.get('--peck-keyboard')).toBeUndefined();

    vi.unstubAllGlobals();
  });

  it('does nothing where the browser has no visualViewport', () => {
    vi.stubGlobal('window', {});

    expect(() => {
      useKeyboardInset();
      effect!();
    }).not.toThrow();

    vi.unstubAllGlobals();
  });
});
