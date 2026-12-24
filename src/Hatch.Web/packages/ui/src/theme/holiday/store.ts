/* Which holiday look is on, with no React in it.
   ---------------------------------------------------------------------------
   `currentLook` answers from the day and from what the person has stored;
   `applyLook` writes the answer to `<html data-holiday>`, which is what
   holiday.css keys on. Every read and write is guarded the way `readChoice`
   is in themeStore.ts: a locked-down store or a missing `matchMedia` must
   never stop the page rendering, and the answer is then "no look". */
import { defaultOn, holidayOn } from './calendar';
import { hasLook } from './looks';
import { dressTab } from './tabIcon';

/** `off` here turns every holiday look off. */
export const HOLIDAYS_STORAGE_KEY = 'hatch.holidays';

/** A JSON array of the holiday ids that are on. Absent or unreadable means each holiday's default. */
export const HOLIDAYS_KEPT_STORAGE_KEY = 'hatch.holidays.kept';

/** The look being tried this tab, in sessionStorage. */
export const HOLIDAY_TRYING_STORAGE_KEY = 'hatch.holiday.trying';

export const FORCED_COLOURS_QUERY = '(forced-colors: active)';

/** `?holiday=<id>` tries a look for this tab, whatever the day and the switch say. */
export const HOLIDAY_PARAM = 'holiday';

const ATTRIBUTE = 'data-holiday';

/** The three things the store reads, so a test can pass fakes. */
export interface HolidayEnv {
  matchMedia: ((query: string) => { matches: boolean }) | null;
  localStorage: Pick<Storage, 'getItem'> | null;
  sessionStorage: Pick<Storage, 'getItem' | 'setItem'> | null;
}

/**
 * The window's own, or null where there is no `window` (which gives no look).
 * Reading `window.localStorage` can itself throw (a partitioned frame), so each
 * is read inside its own guard.
 */
export function defaultEnv(): HolidayEnv | null {
  return typeof window === 'undefined' ? null : envOf(window);
}

function envOf(win: Window): HolidayEnv {
  const pick = <T>(read: () => T): T | null => {
    try {
      return read() ?? null;
    } catch {
      return null;
    }
  };
  return {
    matchMedia: pick(() => (typeof win.matchMedia === 'function' ? win.matchMedia.bind(win) : null)),
    localStorage: pick(() => win.localStorage),
    sessionStorage: pick(() => win.sessionStorage),
  };
}

function read(storage: Pick<Storage, 'getItem'> | null, key: string): string | null {
  try {
    return storage?.getItem(key) ?? null;
  } catch {
    return null;
  }
}

function forcedColours(env: HolidayEnv): boolean {
  try {
    return env.matchMedia?.(FORCED_COLOURS_QUERY).matches === true;
  } catch {
    return false;
  }
}

/** The ids stored as on, or null where nothing readable is stored. */
function keptIds(env: HolidayEnv): readonly string[] | null {
  const stored = read(env.localStorage, HOLIDAYS_KEPT_STORAGE_KEY);
  if (stored === null) return null;
  try {
    const parsed: unknown = JSON.parse(stored);
    return Array.isArray(parsed) ? parsed.filter((id): id is string => typeof id === 'string') : null;
  } catch {
    return null;
  }
}

/**
 * The look to put on the page today, or null for the house look.
 *
 * With no window there is no env, and none. In order: forced colours gives none (the person asked for their own colours);
 * a look being tried this tab wins; the stored `off` gives none; today's
 * holiday must be on (stored, else its kind's default); and it must have a look.
 */
export function currentLook(now: Date, env: HolidayEnv | null = defaultEnv()): string | null {
  if (env === null || forcedColours(env)) return null;

  const trying = read(env.sessionStorage, HOLIDAY_TRYING_STORAGE_KEY);
  if (trying !== null && hasLook(trying)) return trying;

  if (read(env.localStorage, HOLIDAYS_STORAGE_KEY) === 'off') return null;

  const holiday = holidayOn(now);
  if (!holiday) return null;

  const kept = keptIds(env);
  const on = kept ? kept.includes(holiday.id) : defaultOn(holiday.kind);
  return on && hasLook(holiday.id) ? holiday.id : null;
}

/** Sets or removes `data-holiday` on `<html>`, and dresses the tab to match. Nothing to do without a document. */
export function applyLook(id: string | null): void {
  if (typeof document === 'undefined') return;
  const root = document.documentElement;
  if (id === null) root.removeAttribute(ATTRIBUTE);
  else root.setAttribute(ATTRIBUTE, id);
  dressTab(id);
}

/** Tries a look for this tab. An id with no look is warned about and stores nothing. */
export function tryLook(id: string, env: HolidayEnv | null = defaultEnv()): void {
  if (!hasLook(id)) {
    console.warn(`holiday: no look named "${id}"`);
    return;
  }
  try {
    env?.sessionStorage?.setItem(HOLIDAY_TRYING_STORAGE_KEY, id);
  } catch {
    /* A store that cannot be written: the look is not tried, and nothing breaks. */
  }
}

/** How many pages are holding the look off right now: a print page, the theme configurator, the public demo. */
let holds = 0;

const watchers = new Set<() => void>();

/** The look the page should be wearing: none while anything holds it off, else the day's answer. */
export function shownLook(now: Date = new Date()): string | null {
  return holds > 0 ? null : currentLook(now);
}

function holdsChanged(): void {
  applyLook(shownLook());
  for (const watcher of [...watchers]) watcher();
}

/** Takes the look off the page until the returned release is called. Releasing twice releases once. */
export function holdLookOff(): () => void {
  holds += 1;
  holdsChanged();
  let released = false;
  return () => {
    if (released) return;
    released = true;
    holds -= 1;
    holdsChanged();
  };
}

/**
 * Tries the look a link named, then takes `holiday` off the address: other parameters, the hash and
 * `history.state` stay. Called once at boot, before anything reads the look, as `applySharedSeed` is.
 */
export function applySharedHoliday(win: Window = window): void {
  const url = new URL(win.location.href);
  const id = url.searchParams.get(HOLIDAY_PARAM);
  if (id === null) return;

  tryLook(id, envOf(win));
  url.searchParams.delete(HOLIDAY_PARAM);
  const search = url.searchParams.toString();
  try {
    win.history.replaceState(win.history.state, '', url.pathname + (search ? `?${search}` : '') + url.hash);
  } catch {
    /* A sandboxed frame throws on history access. */
  }
}

/**
 * Calls back when `shownLook()` changes, with the page left open: a hold taken or released, local midnight,
 * or forced colours turning on or off. It writes nothing; the caller does. Returns the unsubscribe.
 */
export function watchLook(onChange: () => void): () => void {
  let last = shownLook();
  const check = () => {
    const next = shownLook();
    if (next === last) return;
    last = next;
    onChange();
  };
  watchers.add(check);

  let timer: ReturnType<typeof setTimeout> | undefined;
  const arm = () => {
    clearTimeout(timer);
    const now = new Date();
    const midnight = new Date(now.getFullYear(), now.getMonth(), now.getDate() + 1);
    timer = setTimeout(() => {
      check();
      arm();
    }, midnight.getTime() - now.getTime());
  };
  arm();

  /* A sleeping machine runs the timer late, so a tab coming back asks again and re-arms. */
  const page = typeof document === 'undefined' ? null : document;
  const onVisibility = () => {
    if (page?.visibilityState !== 'visible') return;
    check();
    arm();
  };
  page?.addEventListener?.('visibilitychange', onVisibility);

  const forced =
    typeof window !== 'undefined' && typeof window.matchMedia === 'function' ? window.matchMedia(FORCED_COLOURS_QUERY) : null;
  forced?.addEventListener?.('change', check);

  return () => {
    watchers.delete(check);
    clearTimeout(timer);
    page?.removeEventListener?.('visibilitychange', onVisibility);
    forced?.removeEventListener?.('change', check);
  };
}
