import { describe, expect, it, vi } from 'vitest';
import { watchPrint } from './usePrintLight';

function fakeWindow() {
  let queryListener: ((event: MediaQueryListEvent) => void) | undefined;
  let beforePrint: (() => void) | undefined;
  let afterPrint: (() => void) | undefined;

  const query = {
    addEventListener: (type: string, l: (event: MediaQueryListEvent) => void) => {
      if (type === 'change') queryListener = l;
    },
    removeEventListener: (type: string) => {
      if (type === 'change') queryListener = undefined;
    },
  };

  const win = {
    matchMedia: () => query,
    addEventListener: (type: string, l: () => void) => {
      if (type === 'beforeprint') beforePrint = l;
      if (type === 'afterprint') afterPrint = l;
    },
    removeEventListener: (type: string) => {
      if (type === 'beforeprint') beforePrint = undefined;
      if (type === 'afterprint') afterPrint = undefined;
    },
  };

  return {
    win: win as unknown as Window,
    fireChange(matches: boolean) {
      queryListener?.({ matches } as MediaQueryListEvent);
    },
    fireBeforePrint() {
      beforePrint?.();
    },
    fireAfterPrint() {
      afterPrint?.();
    },
  };
}

describe('watchPrint', () => {
  it('reads true and false from the media query\'s own change', () => {
    const w = fakeWindow();
    const onChange = vi.fn();
    watchPrint(w.win, onChange);

    w.fireChange(true);
    w.fireChange(false);

    expect(onChange.mock.calls).toEqual([[true], [false]]);
  });

  it('reads true from beforeprint and false from afterprint', () => {
    const w = fakeWindow();
    const onChange = vi.fn();
    watchPrint(w.win, onChange);

    w.fireBeforePrint();
    w.fireAfterPrint();

    expect(onChange.mock.calls).toEqual([[true], [false]]);
  });

  it('calls nothing once unsubscribed', () => {
    const w = fakeWindow();
    const onChange = vi.fn();
    const unwatch = watchPrint(w.win, onChange);

    unwatch();
    w.fireBeforePrint();
    w.fireAfterPrint();

    expect(onChange).not.toHaveBeenCalled();
  });
});
