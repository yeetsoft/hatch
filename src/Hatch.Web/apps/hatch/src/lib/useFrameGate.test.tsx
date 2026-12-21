import { renderToStaticMarkup } from 'react-dom/server';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { FRAME_CEILING_MS, FrameGateContext, openAfterCeiling, useFrameOpen } from './useFrameGateContext';

function Probe() {
  return <>{String(useFrameOpen())}</>;
}

describe('the frame gate', () => {
  it('is open with no provider, so a surface drawn alone is never held', () => {
    expect(renderToStaticMarkup(<Probe />)).toBe('true');
  });

  it('is shut when a provider says so, and open when it says so', () => {
    const held = { open: false, markDrawn: () => {} };
    expect(
      renderToStaticMarkup(
        <FrameGateContext.Provider value={held}>
          <Probe />
        </FrameGateContext.Provider>,
      ),
    ).toBe('false');
    expect(
      renderToStaticMarkup(
        <FrameGateContext.Provider value={{ ...held, open: true }}>
          <Probe />
        </FrameGateContext.Provider>,
      ),
    ).toBe('true');
  });

  describe('the ceiling', () => {
    beforeEach(() => vi.useFakeTimers());
    afterEach(() => vi.useRealTimers());

    it('is three seconds', () => {
      expect(FRAME_CEILING_MS).toBe(3000);
    });

    it('stays shut just before it and opens at it', () => {
      const open = vi.fn();
      openAfterCeiling(open);
      vi.advanceTimersByTime(FRAME_CEILING_MS - 1);
      expect(open).not.toHaveBeenCalled();
      vi.advanceTimersByTime(1);
      expect(open).toHaveBeenCalledTimes(1);
    });

    it('opens nothing once cancelled', () => {
      const open = vi.fn();
      openAfterCeiling(open)();
      vi.advanceTimersByTime(FRAME_CEILING_MS * 2);
      expect(open).not.toHaveBeenCalled();
    });
  });
});
