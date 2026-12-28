import { renderToStaticMarkup } from 'react-dom/server';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

/* No DOM test environment exists, and a server render runs no effects, so `useEffect` alone is made to run
   at once. Everything else in `react` is real. */
const cleanups: Array<() => void> = [];
vi.mock('react', async (original) => ({
  ...(await original<typeof import('react')>()),
  useEffect: (fn: () => void | (() => void)) => {
    const cleanup = fn();
    if (cleanup) cleanups.push(cleanup);
  },
}));

const getUnseenCount = vi.fn();
vi.mock('../api/client', () => ({ getUnseenCount: () => getUnseenCount() }));

import { UnseenRepliesProvider } from './useUnseenReplies';
import { FrameGateContext } from './useFrameGateContext';

function render(open: boolean) {
  renderToStaticMarkup(
    <MemoryRouter>
      <FrameGateContext.Provider value={{ open, markDrawn: () => {} }}>
        <UnseenRepliesProvider>{null}</UnseenRepliesProvider>
      </FrameGateContext.Provider>
    </MemoryRouter>,
  );
}

describe('UnseenRepliesProvider and the frame gate', () => {
  beforeEach(() => {
    getUnseenCount.mockReset();
    getUnseenCount.mockResolvedValue({ count: 0 });
    vi.stubGlobal('document', {
      visibilityState: 'visible',
      addEventListener: () => {},
      removeEventListener: () => {},
    });
    vi.stubGlobal('window', { addEventListener: () => {}, removeEventListener: () => {} });
  });
  afterEach(() => {
    cleanups.splice(0).forEach((c) => c());
    vi.unstubAllGlobals();
  });

  it('reads nothing while the gate is shut', () => {
    render(false);
    expect(getUnseenCount).not.toHaveBeenCalled();
  });

  it('reads once the gate is open', () => {
    render(true);
    expect(getUnseenCount).toHaveBeenCalledTimes(1);
  });
});
