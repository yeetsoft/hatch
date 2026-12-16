import { describe, expect, it, vi } from 'vitest';
import { flushOnPageLeave, type LeavePage } from './flushOnPageLeave';

function fakePage() {
  const page = new EventTarget();
  const doc = new EventTarget();
  const state = { visibilityState: 'visible' };
  const wrap = (target: EventTarget) => {
    const listeners = new Map<() => void, EventListener>();
    return {
      add: (type: string, fn: () => void) => {
        const wrapped: EventListener = () => fn();
        listeners.set(fn, wrapped);
        target.addEventListener(type, wrapped);
      },
      remove: (type: string, fn: () => void) => {
        const wrapped = listeners.get(fn);
        if (wrapped) target.removeEventListener(type, wrapped);
      },
    };
  };
  const p = wrap(page);
  const d = wrap(doc);
  const leave: LeavePage = {
    document: {
      get visibilityState() {
        return state.visibilityState as DocumentVisibilityState;
      },
      addEventListener: d.add,
      removeEventListener: d.remove,
    } as LeavePage['document'],
    addEventListener: p.add,
    removeEventListener: p.remove,
  };
  return { leave, state, pagehide: () => page.dispatchEvent(new Event('pagehide')), visibility: () => doc.dispatchEvent(new Event('visibilitychange')) };
}

describe('flushOnPageLeave', () => {
  it('flushes on pagehide', () => {
    const { leave, pagehide } = fakePage();
    const flush = vi.fn();
    flushOnPageLeave(leave, flush);
    pagehide();
    expect(flush).toHaveBeenCalledTimes(1);
  });

  it('flushes when the tab goes hidden, and not when it comes back', () => {
    const { leave, state, visibility } = fakePage();
    const flush = vi.fn();
    flushOnPageLeave(leave, flush);
    state.visibilityState = 'hidden';
    visibility();
    expect(flush).toHaveBeenCalledTimes(1);
    state.visibilityState = 'visible';
    visibility();
    expect(flush).toHaveBeenCalledTimes(1);
  });

  it('stops listening once the screen is left', () => {
    const { leave, state, pagehide, visibility } = fakePage();
    const flush = vi.fn();
    const stop = flushOnPageLeave(leave, flush);
    stop();
    state.visibilityState = 'hidden';
    pagehide();
    visibility();
    expect(flush).not.toHaveBeenCalled();
  });
});
