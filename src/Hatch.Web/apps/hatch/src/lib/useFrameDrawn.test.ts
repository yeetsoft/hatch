import { beforeEach, describe, expect, it, vi } from 'vitest';

/* No DOM test environment exists, so `react` is stubbed just far enough to run the hook as a function:
   the context answers what a test sets, and an effect runs at once. */
let held = { open: false, markDrawn: vi.fn() };
vi.mock('react', () => ({
  createContext: () => ({}),
  useContext: () => held,
  useEffect: (fn: () => void) => void fn(),
}));

import { useFrameDrawn } from './useFrameGateContext';

describe('useFrameDrawn', () => {
  beforeEach(() => {
    held = { open: false, markDrawn: vi.fn() };
  });

  it('says nothing while the page has not drawn', () => {
    useFrameDrawn(false);
    expect(held.markDrawn).not.toHaveBeenCalled();
  });

  it('opens the gate once the page has drawn', () => {
    useFrameDrawn(true);
    expect(held.markDrawn).toHaveBeenCalledTimes(1);
  });
});
