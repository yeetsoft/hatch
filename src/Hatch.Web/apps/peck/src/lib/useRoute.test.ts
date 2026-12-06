import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

/** A `History` standing in for the real one: push, replace and back, kept as a plain array. */
function fakeHistory(initial: { path: string; state: unknown }) {
  const entries = [{ ...initial }];
  let at = 0;
  const history = {
    get state() {
      return entries[at].state;
    },
    scrollRestoration: 'auto' as string,
    pushState: (state: unknown, _title: string, path: string) => {
      entries.splice(at + 1);
      entries.push({ path, state });
      at = entries.length - 1;
      location.pathname = path;
    },
    replaceState: (state: unknown, _title: string, path: string) => {
      entries[at] = { path, state };
      location.pathname = path;
    },
    back: () => {
      if (at > 0) {
        at -= 1;
        location.pathname = entries[at].path;
      }
    },
  };
  return { history, entries, at: () => at };
}

const location = { pathname: '/peck/lists/FERN', search: '' };

beforeEach(() => {
  vi.stubGlobal('location', location);
  vi.stubGlobal('window', { addEventListener: vi.fn(), removeEventListener: vi.fn() });
});

afterEach(() => {
  vi.unstubAllGlobals();
  location.pathname = '/peck/lists/FERN';
});

describe('go', () => {
  it('pushes the address, marked as this hook’s own', async () => {
    const { history } = fakeHistory({ path: '/peck/lists/FERN', state: null });
    vi.stubGlobal('history', history);
    const { go } = await import('./useRoute');

    go('/peck/lists/FERN/todos/TODO-1');

    expect(location.pathname).toBe('/peck/lists/FERN/todos/TODO-1');
    expect(history.state).toEqual({ peck: true });
  });
});

describe('replace', () => {
  it('swaps the address without growing the history, and keeps the entry’s state', async () => {
    const { history, entries } = fakeHistory({ path: '/peck/lists/FERN/focus/TODO-1', state: { peck: true, scrollY: 5 } });
    vi.stubGlobal('history', history);
    const { replace } = await import('./useRoute');

    replace('/peck/lists/FERN/focus/TODO-2');

    expect(entries).toHaveLength(1);
    expect(location.pathname).toBe('/peck/lists/FERN/focus/TODO-2');
    expect(history.state).toEqual({ peck: true, scrollY: 5 });
  });

  it('leaves an entry that is not this hook’s as it was, so a back still knows', async () => {
    const { history } = fakeHistory({ path: '/peck/lists/FERN/focus', state: null });
    vi.stubGlobal('history', history);
    const { replace } = await import('./useRoute');

    replace('/peck/lists/FERN/focus/TODO-2');

    expect(history.state).toBeNull();
  });
});

describe('rememberScroll and scrollToRestore', () => {
  it('saves the scroll position on the current entry, without pushing a new one', async () => {
    const { history, entries } = fakeHistory({ path: '/peck/lists/FERN', state: { peck: true } });
    vi.stubGlobal('history', history);
    const { rememberScroll, scrollToRestore } = await import('./useRoute');

    rememberScroll(240);

    expect(entries).toHaveLength(1);
    expect(scrollToRestore()).toBe(240);
  });

  it('marks the entry as its own even where nothing had, so a later back can tell', async () => {
    const { history } = fakeHistory({ path: '/peck/lists/FERN', state: null });
    vi.stubGlobal('history', history);
    const { rememberScroll, scrollToRestore } = await import('./useRoute');

    rememberScroll(10);

    expect(history.state).toEqual({ peck: true, scrollY: 10 });
    expect(scrollToRestore()).toBe(10);
  });

  it('answers undefined where nothing was ever saved', async () => {
    const { history } = fakeHistory({ path: '/peck/lists/FERN', state: { peck: true } });
    vi.stubGlobal('history', history);
    const { scrollToRestore } = await import('./useRoute');

    expect(scrollToRestore()).toBeUndefined();
  });
});

describe('goBack', () => {
  it('uses the browser’s own back where this hook put the current entry there', async () => {
    const { history } = fakeHistory({ path: '/peck/lists/FERN', state: null });
    vi.stubGlobal('history', history);
    const { go, goBack } = await import('./useRoute');
    go('/peck/lists/FERN/todos/TODO-1');
    history.replaceState({ peck: true, scrollY: 99 }, '', '/peck/lists/FERN');
    history.pushState({ peck: true }, '', '/peck/lists/FERN/todos/TODO-1');

    goBack('/peck/lists/FERN');

    expect(location.pathname).toBe('/peck/lists/FERN');
    expect(history.state).toEqual({ peck: true, scrollY: 99 });
  });

  it('pushes the list fresh where the todo’s address was not reached through this hook', async () => {
    const { history } = fakeHistory({ path: '/peck/lists/FERN/todos/TODO-1', state: null });
    vi.stubGlobal('history', history);
    const { goBack } = await import('./useRoute');

    goBack('/peck/lists/FERN');

    expect(location.pathname).toBe('/peck/lists/FERN');
    expect(history.state).toEqual({ peck: true });
  });
});
