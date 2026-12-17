import { describe, expect, it, vi } from 'vitest';
import { RELOAD_AT_KEY, RELOAD_GUARD_MS, decidePreloadFailure, installPreloadRecovery } from './deployReload';

describe('decidePreloadFailure', () => {
  it('reloads a tab that has not reloaded and holds nothing unsaved', () => {
    expect(decidePreloadFailure({ holdsUnsaved: false, lastReloadAt: undefined, now: 1_000_000 })).toBe('reload');
  });

  it('offers rather than reloads where the page holds unsaved text', () => {
    expect(decidePreloadFailure({ holdsUnsaved: true, lastReloadAt: undefined, now: 1_000_000 })).toBe('offer');
  });

  it('lets the failure surface when the tab reloaded a moment ago', () => {
    expect(decidePreloadFailure({ holdsUnsaved: false, lastReloadAt: 1_000_000, now: 1_000_000 + RELOAD_GUARD_MS - 1 })).toBe('fail');
    expect(decidePreloadFailure({ holdsUnsaved: true, lastReloadAt: 1_000_000, now: 1_000_001 })).toBe('fail');
  });

  it('reloads again once the guard has passed', () => {
    expect(decidePreloadFailure({ holdsUnsaved: false, lastReloadAt: 1_000_000, now: 1_000_000 + RELOAD_GUARD_MS })).toBe('reload');
  });
});

function fakeWindow() {
  let listener: ((event: Event) => void) | undefined;
  const reload = vi.fn();
  return {
    win: {
      addEventListener: (type: string, l: (event: Event) => void) => {
        if (type === 'vite:preloadError') listener = l;
      },
      location: { reload },
    },
    reload,
    fire() {
      const event = { preventDefault: vi.fn() };
      listener!(event as unknown as Event);
      return event;
    },
  };
}

function memoryStorage(initial: Record<string, string> = {}) {
  const data = new Map(Object.entries(initial));
  return {
    getItem: vi.fn((k: string) => data.get(k) ?? null),
    setItem: vi.fn((k: string, v: string) => {
      data.set(k, v);
    }),
  };
}

describe('installPreloadRecovery', () => {
  it('reloads once, writing when it did', () => {
    const w = fakeWindow();
    const storage = memoryStorage();
    installPreloadRecovery(w.win, storage, () => false, () => 5_000);

    const event = w.fire();

    expect(w.reload).toHaveBeenCalledTimes(1);
    expect(storage.setItem).toHaveBeenCalledTimes(1);
    expect(storage.setItem).toHaveBeenCalledWith(RELOAD_AT_KEY, '5000');
    expect(event.preventDefault).not.toHaveBeenCalled();
  });

  it('does not reload a second time within the guard', () => {
    const w = fakeWindow();
    const storage = memoryStorage();
    let now = 5_000;
    installPreloadRecovery(w.win, storage, () => false, () => now);

    w.fire();
    now = 5_000 + 30_000;
    const second = w.fire();

    expect(w.reload).toHaveBeenCalledTimes(1);
    expect(storage.setItem).toHaveBeenCalledTimes(1);
    expect(second.preventDefault).not.toHaveBeenCalled();
  });

  it('does not reload where text is held, and offers instead', async () => {
    const { newerHatchOffered } = await import('./deployReload');
    const w = fakeWindow();
    const storage = memoryStorage();
    installPreloadRecovery(w.win, storage, () => true, () => 5_000);

    w.fire();

    expect(w.reload).not.toHaveBeenCalled();
    expect(storage.setItem).not.toHaveBeenCalled();
    expect(newerHatchOffered()).toBe(true);
  });

  it('offers rather than reloads when the tab cannot remember it reloaded', async () => {
    vi.resetModules();
    const fresh = await import('./deployReload');
    const w = fakeWindow();
    const storage = {
      getItem: vi.fn(() => {
        throw new Error('denied');
      }),
      setItem: vi.fn(() => {
        throw new Error('denied');
      }),
    };
    fresh.installPreloadRecovery(w.win, storage, () => false, () => 5_000);

    w.fire();

    expect(w.reload).not.toHaveBeenCalled();
    expect(fresh.newerHatchOffered()).toBe(true);
  });

  it('offers when there is no storage at all', async () => {
    vi.resetModules();
    const fresh = await import('./deployReload');
    const w = fakeWindow();
    fresh.installPreloadRecovery(w.win, null, () => false, () => 5_000);

    w.fire();

    expect(w.reload).not.toHaveBeenCalled();
    expect(fresh.newerHatchOffered()).toBe(true);
  });
});
