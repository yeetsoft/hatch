/* What drives the look on a live page: the holds, the `?holiday=` link and the watch that carries it over
   midnight. Plain Node, with `window` and `document` stubbed. */
import { applySharedHoliday, holdLookOff, shownLook, watchLook } from '@hatch/ui/holiday';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import demoMain from '../demo/main.tsx?raw';

const EVE_LATE = new Date(2026, 11, 24, 23, 59);
const CHRISTMAS = new Date(2026, 11, 25, 9);
const ORDINARY = new Date(2026, 2, 3, 9);

function stubPage(href = 'https://hatch.example/board', { forced = false, throwOnReplace = false } = {}) {
  /* The answer a page has already heard: looks on, nothing switched. Without one a page is plain. */
  const local = new Map<string, string>([['hatch.holidays.kept', JSON.stringify({ enabled: true, choices: {} })]]);
  const session = new Map<string, string>();
  const attrs = new Map<string, string>();
  const state = { key: 'router-state' };
  const colours = { matches: forced };
  const colourListeners = new Set<() => void>();
  const visibilityListeners = new Set<() => void>();
  const store = (map: Map<string, string>) => ({
    getItem: (key: string) => map.get(key) ?? null,
    setItem: (key: string, value: string) => void map.set(key, value),
  });
  const replaceState = vi.fn((_state: unknown, _title: string, url: string) => {
    if (throwOnReplace) throw new Error('blocked');
    href = new URL(url, href).toString();
  });
  const win = {
    location: {
      get href() {
        return href;
      },
    },
    history: { state, replaceState },
    localStorage: store(local),
    sessionStorage: store(session),
    matchMedia: () => ({
      get matches() {
        return colours.matches;
      },
      addEventListener: (_: string, run: () => void) => void colourListeners.add(run),
      removeEventListener: (_: string, run: () => void) => void colourListeners.delete(run),
    }),
  };
  const page = {
    visibilityState: 'visible',
    documentElement: {
      setAttribute: (key: string, value: string) => void attrs.set(key, value),
      removeAttribute: (key: string) => void attrs.delete(key),
    },
    addEventListener: (_: string, run: () => void) => void visibilityListeners.add(run),
    removeEventListener: (_: string, run: () => void) => void visibilityListeners.delete(run),
  };
  vi.stubGlobal('window', win);
  vi.stubGlobal('document', page);
  return {
    win: win as unknown as Window,
    state,
    session,
    attrs,
    replaceState,
    page,
    href: () => href,
    forceColours(on: boolean) {
      colours.matches = on;
      for (const run of colourListeners) run();
    },
    becomeVisible() {
      for (const run of visibilityListeners) run();
    },
    listeners: () => colourListeners.size + visibilityListeners.size,
  };
}

beforeEach(() => {
  vi.useFakeTimers();
  vi.setSystemTime(CHRISTMAS);
});

afterEach(() => {
  vi.useRealTimers();
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
});

describe('holdLookOff', () => {
  it('takes the look off while held and gives it back on release', () => {
    const { attrs } = stubPage();
    const release = holdLookOff();
    expect(shownLook()).toBeNull();
    expect(attrs.has('data-holiday')).toBe(false);
    release();
    expect(shownLook()).toBe('christmas-day');
    expect(attrs.get('data-holiday')).toBe('christmas-day');
  });

  it('counts holds, and a release run twice lets go of one only', () => {
    stubPage();
    const first = holdLookOff();
    const second = holdLookOff();
    first();
    first();
    expect(shownLook()).toBeNull();
    second();
    expect(shownLook()).toBe('christmas-day');
  });

  it('tells the watchers', () => {
    stubPage();
    const seen: (string | null)[] = [];
    const unwatch = watchLook(() => seen.push(shownLook()));
    holdLookOff()();
    unwatch();
    holdLookOff()();
    expect(seen).toEqual([null, 'christmas-day']);
  });
});

describe('applySharedHoliday', () => {
  it('tries the look and takes only `holiday` off the address', () => {
    vi.setSystemTime(ORDINARY);
    const page = stubPage('https://hatch.example/board?foo=1&holiday=new-years-eve&bar=2#panel');
    applySharedHoliday(page.win);
    expect(shownLook()).toBe('new-years-eve');
    expect(page.replaceState).toHaveBeenCalledWith(page.state, '', '/board?foo=1&bar=2#panel');
  });

  it('warns and sets nothing for an unknown id, and still cleans the address', () => {
    vi.setSystemTime(ORDINARY);
    const warn = vi.spyOn(console, 'warn').mockImplementation(() => {});
    const page = stubPage('https://hatch.example/?holiday=nonsense');
    applySharedHoliday(page.win);
    expect(page.session.size).toBe(0);
    expect(shownLook()).toBeNull();
    expect(warn).toHaveBeenCalledTimes(1);
    expect(page.href()).toBe('https://hatch.example/');
  });

  it('leaves an address with no `holiday` alone', () => {
    const page = stubPage('https://hatch.example/board?foo=1');
    applySharedHoliday(page.win);
    expect(page.replaceState).not.toHaveBeenCalled();
  });

  it('keeps the look when the frame refuses history access', () => {
    vi.setSystemTime(ORDINARY);
    const page = stubPage('https://hatch.example/?holiday=christmas-eve', { throwOnReplace: true });
    expect(() => applySharedHoliday(page.win)).not.toThrow();
    expect(shownLook()).toBe('christmas-eve');
  });
});

describe('watchLook', () => {
  it('calls back at local midnight, and again the next one', () => {
    vi.setSystemTime(EVE_LATE);
    stubPage();
    const seen: (string | null)[] = [];
    const unwatch = watchLook(() => seen.push(shownLook()));
    vi.advanceTimersByTime(30_000);
    expect(seen).toEqual([]);
    vi.advanceTimersByTime(30_000);
    expect(seen).toEqual(['christmas-day']);
    vi.advanceTimersByTime(24 * 60 * 60 * 1000);
    expect(seen).toEqual(['christmas-day', null]);
    unwatch();
    expect(vi.getTimerCount()).toBe(0);
  });

  it('asks again when a tab that slept past midnight comes back', () => {
    vi.setSystemTime(EVE_LATE);
    const page = stubPage();
    const changed = vi.fn();
    const unwatch = watchLook(changed);
    vi.setSystemTime(CHRISTMAS); // the clock moves; the timer does not fire
    page.page.visibilityState = 'hidden';
    page.becomeVisible();
    expect(changed).not.toHaveBeenCalled();
    page.page.visibilityState = 'visible';
    page.becomeVisible();
    expect(changed).toHaveBeenCalledTimes(1);
    unwatch();
  });

  it('follows forced colours on and off, and lets go of its listeners', () => {
    const page = stubPage();
    const seen: (string | null)[] = [];
    const unwatch = watchLook(() => seen.push(shownLook()));
    page.forceColours(true);
    page.forceColours(false);
    expect(seen).toEqual([null, 'christmas-day']);
    unwatch();
    expect(page.listeners()).toBe(0);
  });

  it('works with no document and no matchMedia', () => {
    const seen = vi.fn();
    const unwatch = watchLook(seen);
    expect(() => unwatch()).not.toThrow();
  });
});

describe('the public demo', () => {
  it('holds the look off before the app is imported', () => {
    const held = demoMain.indexOf('holdLookOff();');
    const imported = demoMain.indexOf("import('../main')");
    expect(held).toBeGreaterThan(-1);
    expect(imported).toBeGreaterThan(held);
  });
});
