/* The store: which look is on, in what order the guards decide it, and the
   write to <html>. Fakes stand in for the window; the DOM half stubs a document. */
import { afterEach, describe, expect, it, vi } from 'vitest';
import {
  applyLook,
  currentLook,
  endTrying,
  heardHolidays,
  HOLIDAYS,
  holidayKept,
  tryingLook,
  tryOn,
  forgetHeldHolidays,
  holidayLine,
  keepHolidays,
  setHolidaysOn,
  shownLook,
  tryLook,
  watchLook,
  type HolidayEnv,
} from '@hatch/ui/holiday';

const CHRISTMAS = new Date(2026, 11, 25, 9);
const NEW_YEARS_EVE = new Date(2026, 11, 31, 9);
const MEMORIAL = new Date(2026, 4, 25, 9); // an observance
const ORDINARY = new Date(2026, 2, 3, 9);
const THANKSGIVING_2026 = new Date(2026, 10, 26, 9);
const THANKSGIVING_2027 = new Date(2027, 10, 25, 9);

function storage(initial: Record<string, string> = {}) {
  const data = new Map(Object.entries(initial));
  return {
    getItem: (key: string) => data.get(key) ?? null,
    setItem: (key: string, value: string) => void data.set(key, value),
    removeItem: (key: string) => void data.delete(key),
    data,
  };
}

/** What the installation answered, as this browser stores it. */
const answer = (enabled: boolean, choices: Record<string, boolean> = {}) => ({
  'hatch.holidays.kept': JSON.stringify({ enabled, choices }),
});
const ON = answer(true);

function env(parts: { local?: Record<string, string>; session?: Record<string, string>; forced?: boolean } = {}): HolidayEnv & {
  session: ReturnType<typeof storage>;
  local: ReturnType<typeof storage>;
} {
  const session = storage(parts.session);
  const local = storage(parts.local);
  return {
    matchMedia: (query) => ({ matches: parts.forced === true && query === '(forced-colors: active)' }),
    localStorage: local,
    sessionStorage: session,
    session,
    local,
  };
}

const throwing = () => {
  throw new Error('denied');
};

afterEach(() => {
  forgetHeldHolidays();
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
});

describe('currentLook', () => {
  it('gives the look of a celebration that has one, once the installation has answered', () => {
    expect(currentLook(CHRISTMAS, env({ local: ON }))).toBe('christmas-day');
    expect(currentLook(NEW_YEARS_EVE, env({ local: ON }))).toBe('new-years-eve');
  });

  it('gives none while nothing is stored: a browser that has heard nothing is plain', () => {
    expect(currentLook(CHRISTMAS, env())).toBeNull();
    expect(currentLook(NEW_YEARS_EVE, env())).toBeNull();
  });

  it("gives each of Valentine's Day, St. Patrick's Day and Easter its look on its own day, and Easter none the day before or after", () => {
    expect(currentLook(new Date(2027, 1, 14, 12), env({ local: ON }))).toBe('valentines-day');
    expect(currentLook(new Date(2027, 2, 17, 12), env({ local: ON }))).toBe('st-patricks-day');
    for (const easter of [new Date(2027, 2, 28, 12), new Date(2038, 3, 25, 12)]) {
      expect(currentLook(easter, env({ local: ON }))).toBe('easter');
      expect(currentLook(new Date(easter.getFullYear(), easter.getMonth(), easter.getDate() - 1, 12), env({ local: ON }))).toBeNull();
      expect(currentLook(new Date(easter.getFullYear(), easter.getMonth(), easter.getDate() + 1, 12), env({ local: ON }))).toBeNull();
    }
  });

  it('dresses July 4, Halloween and Thanksgiving, once the installation has answered', () => {
    expect(currentLook(new Date(2027, 6, 4, 9), env({ local: ON }))).toBe('independence-day');
    expect(currentLook(new Date(2027, 9, 31, 9), env({ local: ON }))).toBe('halloween');
    expect(currentLook(THANKSGIVING_2026, env({ local: ON }))).toBe('thanksgiving');
  });

  it('dresses Thanksgiving on the fourth Thursday of each year, and not the day before or after', () => {
    for (const [year, day] of [[2026, 26], [2027, 25]]) {
      expect(currentLook(new Date(year, 10, day, 9), env({ local: ON })), `${year}-11-${day}`).toBe('thanksgiving');
      expect(currentLook(new Date(year, 10, day - 1, 9), env({ local: ON })), `${year}-11-${day - 1}`).toBeNull();
      expect(currentLook(new Date(year, 10, day + 1, 9), env({ local: ON })), `${year}-11-${day + 1}`).toBeNull();
    }
    expect(currentLook(THANKSGIVING_2027, env({ local: ON }))).toBe('thanksgiving');
  });

  it('gives none on a day in no holiday', () => {
    expect(currentLook(ORDINARY, env({ local: ON }))).toBeNull();
  });

  it('gives none for an observance until it is switched on', () => {
    expect(currentLook(MEMORIAL, env({ local: ON }))).toBeNull();
  });

  it('gives none when forced colours are on, even for a look being tried', () => {
    expect(currentLook(CHRISTMAS, env({ local: ON, forced: true }))).toBeNull();
    expect(currentLook(CHRISTMAS, env({ forced: true, session: { 'hatch.holiday.trying': 'christmas-eve' } }))).toBeNull();
  });

  it('lets a look being tried win over off, over the answer and over the day', () => {
    const trying = { 'hatch.holiday.trying': 'new-years-day' };
    expect(currentLook(ORDINARY, env({ session: trying }))).toBe('new-years-day');
    expect(currentLook(CHRISTMAS, env({ session: trying, local: { 'hatch.holidays': 'off' } }))).toBe('new-years-day');
    expect(currentLook(CHRISTMAS, env({ session: trying, local: answer(false) }))).toBe('new-years-day');
    expect(currentLook(CHRISTMAS, env({ session: trying, local: answer(true, { 'christmas-day': false }) }))).toBe('new-years-day');
  });

  it('ignores a tried look that has no file', () => {
    expect(currentLook(CHRISTMAS, env({ local: ON, session: { 'hatch.holiday.trying': 'arbor-day' } }))).toBe('christmas-day');
    expect(currentLook(ORDINARY, env({ local: ON, session: { 'hatch.holiday.trying': 'nonsense' } }))).toBeNull();
  });

  it('gives none when this person has switched holidays off', () => {
    expect(currentLook(CHRISTMAS, env({ local: { ...ON, 'hatch.holidays': 'off' } }))).toBeNull();
  });

  it('gives none when the installation has looks off, whatever its choices say', () => {
    expect(currentLook(CHRISTMAS, env({ local: answer(false) }))).toBeNull();
    expect(currentLook(CHRISTMAS, env({ local: answer(false, { 'christmas-day': true }) }))).toBeNull();
  });

  it('follows a choice over the kind default, both ways', () => {
    expect(currentLook(CHRISTMAS, env({ local: answer(true, { 'christmas-day': false }) }))).toBeNull();
    expect(currentLook(CHRISTMAS, env({ local: answer(true, { 'christmas-day': true, 'christmas-eve': false }) }))).toBe('christmas-day');
    expect(currentLook(CHRISTMAS, env({ local: answer(true, { 'christmas-eve': false }) }))).toBe('christmas-day');
  });

  it('gives an observance its look once an admin has switched it on', () => {
    expect(currentLook(MEMORIAL, env({ local: answer(true, { 'memorial-day': true }) }))).toBe('memorial-day');
  });

  it('gives an id the browser has no look for no say over any other', () => {
    expect(currentLook(CHRISTMAS, env({ local: answer(true, { 'a-holiday-from-next-year': true }) }))).toBe('christmas-day');
  });

  it('gives none for an answer that is absent or unreadable, an old array of ids included', () => {
    for (const bad of ['{', 'null', '"christmas-day"', '{"a":1}', '["christmas-day"]', '[]', '{"enabled":true}', '{"enabled":"yes","choices":{}}', '{"enabled":true,"choices":[]}']) {
      expect(currentLook(CHRISTMAS, env({ local: { 'hatch.holidays.kept': bad } })), bad).toBeNull();
    }
  });

  it('survives a storage that throws', () => {
    const broken: HolidayEnv = {
      matchMedia: () => ({ matches: false }),
      localStorage: { getItem: throwing, setItem: throwing, removeItem: throwing },
      sessionStorage: { getItem: throwing, setItem: throwing, removeItem: throwing },
    };
    expect(currentLook(CHRISTMAS, broken)).toBeNull();
    expect(currentLook(ORDINARY, broken)).toBeNull();
  });

  it('survives a matchMedia that throws, and one that is missing', () => {
    const thrower: HolidayEnv = { ...env({ local: ON }), matchMedia: throwing };
    expect(currentLook(CHRISTMAS, thrower)).toBe('christmas-day');
    expect(currentLook(CHRISTMAS, { ...env({ local: ON }), matchMedia: null })).toBe('christmas-day');
  });

  it('gives none with no window, by default', () => {
    expect(typeof window).toBe('undefined');
    expect(currentLook(CHRISTMAS)).toBeNull();
  });

  it('reads the window when there is one', () => {
    const local = storage({ 'hatch.holidays': 'off', ...ON });
    vi.stubGlobal('window', { matchMedia: () => ({ matches: false }), localStorage: local, sessionStorage: storage() });
    expect(currentLook(CHRISTMAS)).toBeNull();
    local.data.delete('hatch.holidays');
    expect(currentLook(CHRISTMAS)).toBe('christmas-day');
  });

  it('survives a window whose storage throws on access', () => {
    vi.stubGlobal('window', {
      matchMedia: () => ({ matches: false }),
      get localStorage() {
        return throwing();
      },
      get sessionStorage() {
        return throwing();
      },
    });
    expect(currentLook(CHRISTMAS)).toBeNull();
  });
});

describe('keepHolidays', () => {
  it('stores the answer, which the next load reads', () => {
    const e = env();
    keepHolidays({ enabled: true, choices: { 'christmas-day': false } }, e);
    expect(JSON.parse(e.local.data.get('hatch.holidays.kept') ?? 'null')).toEqual({ enabled: true, choices: { 'christmas-day': false } });
    expect(currentLook(CHRISTMAS, e)).toBeNull();
    keepHolidays({ enabled: true, choices: {} }, e);
    expect(currentLook(CHRISTMAS, e)).toBe('christmas-day');
  });

  it('ignores what is not an answer, and leaves the stored one alone', () => {
    const e = env({ local: ON });
    for (const bad of [null, undefined, 'on', 3, [], ['christmas-day'], {}, { enabled: 'yes', choices: {} }, { enabled: true }, { enabled: true, choices: [] }]) {
      keepHolidays(bad, e);
    }
    expect(e.local.data.get('hatch.holidays.kept')).toBe(ON['hatch.holidays.kept']);
  });

  it('drops a choice that is not a true or a false', () => {
    const e = env();
    keepHolidays({ enabled: true, choices: { a: true, b: null, c: 'no', d: 1, e: false } }, e);
    expect(JSON.parse(e.local.data.get('hatch.holidays.kept') ?? 'null').choices).toEqual({ a: true, e: false });
  });

  it('holds the answer for the page where the store refuses the write, and dresses from it', () => {
    const e: HolidayEnv = { ...env(), localStorage: { getItem: () => null, setItem: throwing, removeItem: throwing } };
    expect(currentLook(CHRISTMAS, e)).toBeNull();
    keepHolidays({ enabled: true, choices: {} }, e);
    expect(currentLook(CHRISTMAS, e)).toBe('christmas-day');
    keepHolidays({ enabled: true, choices: { 'christmas-day': false } }, e);
    expect(currentLook(CHRISTMAS, e)).toBeNull();
  });

  it('holds the answer where there is no window to store it in', () => {
    keepHolidays({ enabled: true, choices: {} }, null);
    expect(currentLook(CHRISTMAS, env())).toBe('christmas-day');
  });

  it('stops preferring the held answer once a write goes through', () => {
    keepHolidays({ enabled: true, choices: {} }, { ...env(), localStorage: { getItem: () => null, setItem: throwing, removeItem: throwing } });
    const e = env();
    keepHolidays({ enabled: false, choices: {} }, e);
    expect(currentLook(CHRISTMAS, e)).toBeNull();
  });

  it('repaints the page and tells the watchers', () => {
    const attrs = new Map<string, string>();
    const local = storage();
    vi.stubGlobal('window', { matchMedia: () => ({ matches: false }), localStorage: local, sessionStorage: storage() });
    vi.stubGlobal('document', {
      documentElement: {
        setAttribute: (k: string, v: string) => void attrs.set(k, v),
        removeAttribute: (k: string) => void attrs.delete(k),
      },
    });
    vi.useFakeTimers();
    vi.setSystemTime(CHRISTMAS);
    try {
      const seen: (string | null)[] = [];
      const unwatch = watchLook(() => seen.push(shownLook()));
      keepHolidays({ enabled: true, choices: {} });
      expect(attrs.get('data-holiday')).toBe('christmas-day');
      keepHolidays({ enabled: true, choices: { 'christmas-day': false } });
      expect(attrs.has('data-holiday')).toBe(false);
      expect(seen).toEqual(['christmas-day', null]);
      unwatch();
    } finally {
      vi.useRealTimers();
    }
  });
});

describe('tryLook', () => {
  it('stores a look for the tab', () => {
    const e = env();
    tryLook('christmas-eve', e);
    expect(e.session.data.get('hatch.holiday.trying')).toBe('christmas-eve');
    expect(currentLook(ORDINARY, e)).toBe('christmas-eve');
  });

  it('warns and stores nothing for an id with no look', () => {
    const warn = vi.spyOn(console, 'warn').mockImplementation(() => {});
    const e = env();
    tryLook('arbor-day', e);
    tryLook('nonsense', e);
    expect(e.session.data.size).toBe(0);
    expect(warn).toHaveBeenCalledTimes(2);
  });

  it('does not throw when the store cannot be written', () => {
    const e: HolidayEnv = { ...env(), sessionStorage: { getItem: () => null, setItem: throwing, removeItem: throwing } };
    expect(() => tryLook('christmas-eve', e)).not.toThrow();
  });
});

describe('applyLook', () => {
  it('sets and removes data-holiday on <html>', () => {
    const attrs = new Map<string, string>();
    vi.stubGlobal('document', {
      documentElement: {
        setAttribute: (k: string, v: string) => void attrs.set(k, v),
        removeAttribute: (k: string) => void attrs.delete(k),
      },
    });
    applyLook('christmas-day');
    expect(attrs.get('data-holiday')).toBe('christmas-day');
    applyLook(null);
    expect(attrs.has('data-holiday')).toBe(false);
  });

  it('does nothing without a document', () => {
    expect(typeof document).toBe('undefined');
    expect(() => applyLook('christmas-day')).not.toThrow();
  });
});

describe('holidayLine', () => {
  const BEFORE_EVE = new Date(2026, 11, 24, 9);

  it('says the holiday of the day, with its name in bold', () => {
    const line = holidayLine(BEFORE_EVE, env({ local: ON }));
    expect(line).toMatchObject({ drawn: true, on: true, trying: false, text: 'Christmas Eve today' });
    expect(line.parts).toEqual([{ text: 'Christmas Eve', strong: true }, { text: ' today' }]);
  });

  it('says what comes next on an ordinary day', () => {
    expect(holidayLine(ORDINARY, env({ local: ON }))).toMatchObject({ drawn: true, on: true, trying: false, text: "Next: St. Patrick's Day, Mar 17" });
    expect(holidayLine(new Date(2026, 6, 5, 9), env({ local: ON })).text).toBe('Next: Halloween, Oct 31');
    expect(holidayLine(new Date(2026, 10, 1, 9), env({ local: ON })).text).toBe('Next: Thanksgiving, Nov 26');
    expect(holidayLine(new Date(2026, 10, 27, 9), env({ local: ON })).text).toBe('Next: Christmas Eve, Dec 24');
    expect(holidayLine(new Date(2026, 11, 26, 9), env({ local: ON })).text).toBe("Next: New Year's Eve, Dec 31");
  });

  it('says the switch is off, and keeps it off through a holiday', () => {
    const local = { ...ON, 'hatch.holidays': 'off' };
    expect(holidayLine(ORDINARY, env({ local }))).toMatchObject({ drawn: true, on: false, text: 'Off in this browser' });
    expect(holidayLine(CHRISTMAS, env({ local })).text).toBe('Off in this browser');
  });

  it('names a look being tried, and the tried look wins over off', () => {
    const line = holidayLine(ORDINARY, env({ session: { 'hatch.holiday.trying': 'new-years-eve' }, local: { ...ON, 'hatch.holidays': 'off' } }));
    expect(line).toMatchObject({ drawn: true, on: false, trying: true, text: "Trying on New Year's Eve" });
    expect(line.parts[1]).toEqual({ text: "New Year's Eve", strong: true });
  });

  it('is not drawn where no holiday with a look is kept', () => {
    expect(holidayLine(ORDINARY, env({ local: answer(false) })).drawn).toBe(false);
    expect(holidayLine(ORDINARY, env()).drawn).toBe(false);
    expect(holidayLine(ORDINARY, env({ local: answer(true, { 'christmas-eve': false, 'christmas-day': false, 'new-years-eve': false, 'new-years-day': false }) })).text).not.toMatch(/Christmas|New Year/);
  });

  it('is drawn for a tried look even where nothing is kept', () => {
    const line = holidayLine(ORDINARY, env({ local: answer(false), session: { 'hatch.holiday.trying': 'christmas-eve' } }));
    expect(line).toMatchObject({ drawn: true, trying: true, text: 'Trying on Christmas Eve' });
  });

  it('is not drawn with no env', () => {
    expect(holidayLine(ORDINARY, null).drawn).toBe(false);
  });

  it('never names a holiday that is not kept', () => {
    // Halloween, Thanksgiving and Dec 24 are not kept, so the next one named from Oct 1 is Dec 25.
    const local = answer(true, { halloween: false, thanksgiving: false, 'christmas-eve': false });
    expect(holidayLine(new Date(2026, 9, 1, 9), env({ local })).text).toBe('Next: Christmas Day, Dec 25');
  });

  it('names July 4 from the first days of the year, once Easter has gone', () => {
    expect(holidayLine(new Date(2026, 3, 6, 9), env({ local: ON })).text).toBe('Next: Independence Day, Jul 4');
  });

  it('rolls into next year', () => {
    expect(holidayLine(new Date(2027, 0, 2, 9), env({ local: ON })).text).toBe("Next: Valentine's Day, Feb 14");
    expect(holidayLine(new Date(2026, 11, 31, 9), env({ local: ON })).text).toBe("New Year's Eve today");
  });
});

describe('setHolidaysOn and endTrying', () => {
  it('writes off, and removes the key to turn it back on', () => {
    const e = env();
    setHolidaysOn(false, e);
    expect(e.local.data.get('hatch.holidays')).toBe('off');
    setHolidaysOn(true, e);
    expect(e.local.data.has('hatch.holidays')).toBe(false);
  });

  it('ends a look being tried', () => {
    const e = env({ session: { 'hatch.holiday.trying': 'christmas-eve' } });
    endTrying(e);
    expect(e.session.data.has('hatch.holiday.trying')).toBe(false);
  });

  it('survives a store that throws', () => {
    const bad = { getItem: () => null, setItem: throwing, removeItem: throwing };
    const e: HolidayEnv = { matchMedia: null, localStorage: bad, sessionStorage: bad };
    expect(() => setHolidaysOn(false, e)).not.toThrow();
    expect(() => setHolidaysOn(true, e)).not.toThrow();
    expect(() => endTrying(e)).not.toThrow();
  });
});

describe('what the Holidays page reads', () => {
  const holiday = (id: string) => HOLIDAYS.find((h) => h.id === id)!;

  it('says what the installation last answered, or nothing', () => {
    expect(heardHolidays(env())).toBeNull();
    expect(heardHolidays(env({ local: answer(false, { 'mlk-day': true }) }))).toEqual({ enabled: false, choices: { 'mlk-day': true } });
    expect(heardHolidays(null)).toBeNull();
  });

  it('keeps a holiday by the same rule the look and the gear use', () => {
    expect(holidayKept(holiday('christmas-day'), env({ local: ON }))).toBe(true);
    expect(holidayKept(holiday('christmas-day'), env({ local: answer(true, { 'christmas-day': false }) }))).toBe(false);
    expect(holidayKept(holiday('christmas-day'), env({ local: answer(false) }))).toBe(false);
    expect(holidayKept(holiday('christmas-day'), env())).toBe(false);
    expect(holidayKept(holiday('memorial-day'), env({ local: ON }))).toBe(false);
    expect(holidayKept(holiday('memorial-day'), env({ local: answer(true, { 'memorial-day': true }) }))).toBe(true);
    // A holiday with no look is never kept, whatever the answer says.
    expect(holidayKept({ ...holiday('mlk-day'), id: 'a-day-with-no-look' }, env({ local: answer(true, { 'a-day-with-no-look': true }) }))).toBe(false);
  });

  it('is not moved by the gear: a kept holiday stays kept with looks off in this browser', () => {
    expect(holidayKept(holiday('christmas-day'), env({ local: { ...ON, 'hatch.holidays': 'off' } }))).toBe(true);
  });

  it('names the look being tried, if it has one', () => {
    expect(tryingLook(env())).toBeNull();
    expect(tryingLook(env({ session: { 'hatch.holiday.trying': 'christmas-eve' } }))).toBe('christmas-eve');
    expect(tryingLook(env({ session: { 'hatch.holiday.trying': 'a-day-with-no-look' } }))).toBeNull();
  });

  it('tries a look on, and tells the line', () => {
    const e = env();
    tryOn('christmas-eve', e);
    expect(e.session.data.get('hatch.holiday.trying')).toBe('christmas-eve');
    expect(tryingLook(e)).toBe('christmas-eve');
  });

  it('tries nothing on for an id with no look', () => {
    const e = env();
    vi.spyOn(console, 'warn').mockImplementation(() => {});
    tryOn('a-day-with-no-look', e);
    expect(e.session.data.has('hatch.holiday.trying')).toBe(false);
  });
});
