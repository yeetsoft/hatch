/* Which holiday look is on, with no React in it.
   ---------------------------------------------------------------------------
   `currentLook` answers from the day and from what the person has stored;
   `applyLook` writes the answer to `<html data-holiday>`, which is what
   holiday.css keys on. Every read and write is guarded the way `readChoice`
   is in themeStore.ts: a locked-down store or a missing `matchMedia` must
   never stop the page rendering, and the answer is then "no look". */
import { dateIn, defaultOn, HOLIDAYS, holidayOn, type Holiday } from './calendar';
import { hasLook } from './looks';
import { dressTab } from './tabIcon';

/** `off` here turns every holiday look off. */
export const HOLIDAYS_STORAGE_KEY = 'hatch.holidays';

/** The installation's answer, as `GET /api/holidays` gave it: `{"enabled":true,"choices":{"halloween":false}}`.
    Absent or unreadable, an old array of ids included, means no look until the next answer arrives. */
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
  localStorage: Pick<Storage, 'getItem' | 'setItem' | 'removeItem'> | null;
  sessionStorage: Pick<Storage, 'getItem' | 'setItem' | 'removeItem'> | null;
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

/** What `GET /api/holidays` answers. `choices` holds only what an admin switched; every other holiday takes its kind's default. */
export interface HolidayAnswer {
  enabled: boolean;
  choices: Record<string, boolean>;
}

/** The answer a store that refused the write was given, held for this page so it can still dress. */
let heldAnswer: HolidayAnswer | null = null;

/** The answer as it can be trusted, or null for anything that is not one. An entry that is not a true or a false is dropped. */
function asAnswer(value: unknown): HolidayAnswer | null {
  if (typeof value !== 'object' || value === null || Array.isArray(value)) return null;
  const { enabled, choices } = value as { enabled?: unknown; choices?: unknown };
  if (typeof enabled !== 'boolean') return null;
  if (typeof choices !== 'object' || choices === null || Array.isArray(choices)) return null;

  const kept: Record<string, boolean> = {};
  for (const [id, choice] of Object.entries(choices)) {
    if (typeof choice === 'boolean') kept[id] = choice;
  }
  return { enabled, choices: kept };
}

/** The answer this browser last heard, or null where there is none to read. */
function keptAnswer(env: HolidayEnv): HolidayAnswer | null {
  if (heldAnswer) return heldAnswer;

  const stored = read(env.localStorage, HOLIDAYS_KEPT_STORAGE_KEY);
  if (stored === null) return null;
  try {
    return asAnswer(JSON.parse(stored));
  } catch {
    return null;
  }
}

/**
 * The look to put on the page today, or null for the house look.
 *
 * With no window there is no env, and none. In order: forced colours gives none (the person asked for their own colours);
 * a look being tried this tab wins; the stored `off` gives none; the installation's answer must be there and
 * have looks on (a browser that has heard nothing is plain); today's holiday must be on (the answer's choice,
 * else its kind's default); and it must have a look.
 */
export function currentLook(now: Date, env: HolidayEnv | null = defaultEnv()): string | null {
  if (env === null || forcedColours(env)) return null;

  const trying = read(env.sessionStorage, HOLIDAY_TRYING_STORAGE_KEY);
  if (trying !== null && hasLook(trying)) return trying;

  if (read(env.localStorage, HOLIDAYS_STORAGE_KEY) === 'off') return null;

  const holiday = holidayOn(now);
  return holiday && isKept(holiday, env) ? holiday.id : null;
}

/**
 * Whether this holiday is one the installation keeps: looks are on, and the answer's choice for it, else its kind's
 * default, and it must have a look. A browser that has heard no answer keeps nothing.
 * `currentLook` and `holidayLine` both ask here, so the gear's line and the page's look cannot drift apart.
 */
function isKept(holiday: Holiday, env: HolidayEnv): boolean {
  const answer = keptAnswer(env);
  if (!answer?.enabled) return false;

  const on = Object.hasOwn(answer.choices, holiday.id) ? answer.choices[holiday.id] : defaultOn(holiday.kind);
  return on && hasLook(holiday.id);
}

/** The answer this browser last heard from the installation, or null where it has heard none. */
export function heardHolidays(env: HolidayEnv | null = defaultEnv()): HolidayAnswer | null {
  return env === null ? null : keptAnswer(env);
}

/**
 * Whether the installation keeps this holiday's look, by the very rule `currentLook` and the gear's line use:
 * looks are on, the answer's choice for it or its kind's default, and it has a look. Says nothing of the gear's
 * own switch or of a look being tried.
 */
export function holidayKept(holiday: Holiday, env: HolidayEnv | null = defaultEnv()): boolean {
  return env !== null && isKept(holiday, env);
}

/** The look being tried this tab, or null. */
export function tryingLook(env: HolidayEnv | null = defaultEnv()): string | null {
  if (env === null) return null;
  const trying = read(env.sessionStorage, HOLIDAY_TRYING_STORAGE_KEY);
  return trying !== null && hasLook(trying) ? trying : null;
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

/** Called on every write the gear's Holidays line makes. `off` on an ordinary day moves no look, so `watchers` stays silent for it. */
const lineWatchers = new Set<() => void>();

/** The look the page should be wearing: none while anything holds it off, else the day's answer. */
export function shownLook(now: Date = new Date()): string | null {
  return holds > 0 ? null : currentLook(now);
}

/** Writes the look the page should now wear, and tells whoever is watching. */
function lookChanged(): void {
  applyLook(shownLook());
  for (const watcher of [...watchers]) watcher();
}

/**
 * Keeps what `GET /api/holidays` answered, so this load repaints and the next one starts right. Anything that is
 * not an answer is ignored. Where the store refuses the write the answer is held for this page instead.
 */
export function keepHolidays(answer: unknown, env: HolidayEnv | null = defaultEnv()): void {
  const kept = asAnswer(answer);
  if (kept === null) return;

  try {
    if (!env?.localStorage) throw new Error('no store');
    env.localStorage.setItem(HOLIDAYS_KEPT_STORAGE_KEY, JSON.stringify(kept));
    heldAnswer = null;
  } catch {
    heldAnswer = kept;
  }
  lookChanged();
}

/** Forgets the answer held for this page. For a test; nothing in the app calls it. */
export function forgetHeldHolidays(): void {
  heldAnswer = null;
}

/** Takes the look off the page until the returned release is called. Releasing twice releases once. */
export function holdLookOff(): () => void {
  holds += 1;
  lookChanged();
  let released = false;
  return () => {
    if (released) return;
    released = true;
    holds -= 1;
    lookChanged();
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
 * Runs `check` at each of the moves a page left open sees without anyone writing: local midnight, a tab coming
 * back, forced colours turning on or off. Returns the unsubscribe.
 */
function watchClock(check: () => void): () => void {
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
    clearTimeout(timer);
    page?.removeEventListener?.('visibilitychange', onVisibility);
    forced?.removeEventListener?.('change', check);
  };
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
  const stopClock = watchClock(check);

  return () => {
    watchers.delete(check);
    stopClock();
  };
}

const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'] as const;

/** One run of the note's words; `strong` is the holiday's name. */
export interface HolidayLinePart {
  text: string;
  strong?: boolean;
}

/** The gear's Holidays line, every word of it, once: the React bar and the standalone bar both draw from this. */
export interface HolidayLine {
  /** False with no window, and where no holiday with a look is kept and none is being tried: the line is not drawn. */
  drawn: boolean;
  /** The switch: anything but a stored `off`. */
  on: boolean;
  /** A look is being tried this tab, so the note offers to end it. */
  trying: boolean;
  parts: HolidayLinePart[];
  /** The parts joined, for a test and for a screen reader's one string. */
  text: string;
}

const NOT_DRAWN: HolidayLine = { drawn: false, on: true, trying: false, parts: [], text: '' };

/** The name a look's holiday goes by. A look with no calendar entry falls back to its id. */
function nameOf(id: string): string {
  return HOLIDAYS.find((holiday) => holiday.id === id)?.name ?? id;
}

/** The soonest kept holiday with a look strictly after `now`'s day, looking this year and the next. */
function nextKept(now: Date, env: HolidayEnv): { holiday: Holiday; date: Date } | null {
  const today = new Date(now.getFullYear(), now.getMonth(), now.getDate());
  let best: { holiday: Holiday; date: Date } | null = null;
  for (const holiday of HOLIDAYS) {
    if (!isKept(holiday, env)) continue;
    for (const year of [today.getFullYear(), today.getFullYear() + 1]) {
      const date = dateIn(year, holiday.rule);
      if (date.getTime() > today.getTime() && (best === null || date.getTime() < best.date.getTime())) best = { holiday, date };
    }
  }
  return best;
}

function lineOf(parts: HolidayLinePart[], on: boolean, trying: boolean): HolidayLine {
  return { drawn: true, on, trying, parts, text: parts.map((part) => part.text).join('') };
}

/**
 * What the gear says about holidays. The note, in order: a look being tried (`Trying on <b>Name</b>`), the switch
 * off, a kept look today (`<b>Name</b> today`), else the next one kept. Dates print from a fixed English month
 * list, so what a test reads does not depend on the machine's locale.
 */
export function holidayLine(now: Date, env: HolidayEnv | null = defaultEnv()): HolidayLine {
  if (env === null) return NOT_DRAWN;
  const on = read(env.localStorage, HOLIDAYS_STORAGE_KEY) !== 'off';

  const trying = read(env.sessionStorage, HOLIDAY_TRYING_STORAGE_KEY);
  if (trying !== null && hasLook(trying)) {
    return lineOf([{ text: 'Trying on ' }, { text: nameOf(trying), strong: true }], on, true);
  }

  const next = nextKept(now, env);
  const today = holidayOn(now);
  const keptToday = today !== null && isKept(today, env);
  if (next === null && !keptToday) return { ...NOT_DRAWN, on };

  if (!on) return lineOf([{ text: 'Off in this browser' }], on, false);
  if (today !== null && keptToday) return lineOf([{ text: today.name, strong: true }, { text: ' today' }], on, false);
  return lineOf([{ text: `Next: ${next!.holiday.name}, ${MONTHS[next!.date.getMonth()]} ${next!.date.getDate()}` }], on, false);
}

/** Turns holiday looks on or off for this browser. A store that throws leaves the answer as it was. */
export function setHolidaysOn(on: boolean, env: HolidayEnv | null = defaultEnv()): void {
  try {
    if (on) env?.localStorage?.removeItem(HOLIDAYS_STORAGE_KEY);
    else env?.localStorage?.setItem(HOLIDAYS_STORAGE_KEY, 'off');
  } catch {
    /* A store that cannot be written: the switch stays where it was, and nothing breaks. */
  }
  written();
}

/** Tries a look for this tab and dresses the page in it at once, telling whatever watches the gear's line. */
export function tryOn(id: string, env: HolidayEnv | null = defaultEnv()): void {
  tryLook(id, env);
  written();
}

/** Ends a look being tried this tab, so the page shows what today really is. */
export function endTrying(env: HolidayEnv | null = defaultEnv()): void {
  try {
    env?.sessionStorage?.removeItem(HOLIDAY_TRYING_STORAGE_KEY);
  } catch {
    /* As above. */
  }
  written();
}

function written(): void {
  lookChanged();
  for (const watcher of [...lineWatchers]) watcher();
}

/**
 * Calls back when the line may read differently: after `setHolidaysOn` or `endTrying`, and wherever `watchLook`
 * would (a hold, midnight, forced colours). It has its own set for the writes because `off` on an ordinary day moves
 * no look, and `watchLook` alone would stay silent. Returns the unsubscribe.
 */
export function watchHolidayLine(onChange: () => void): () => void {
  let last = signature();
  const check = () => {
    const next = signature();
    if (next === last) return;
    last = next;
    onChange();
  };
  const onWrite = () => {
    last = signature();
    onChange();
  };
  watchers.add(check);
  lineWatchers.add(onWrite);
  const stopClock = watchClock(check);

  return () => {
    watchers.delete(check);
    lineWatchers.delete(onWrite);
    stopClock();
  };
}

/** Everything a redraw of the line depends on, as one string. */
function signature(): string {
  const line = holidayLine(new Date());
  return `${line.drawn}|${line.on}|${line.trying}|${line.text}|${shownLook()}`;
}
