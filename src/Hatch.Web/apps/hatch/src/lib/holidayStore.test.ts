/* The store: which look is on, in what order the guards decide it, and the
   write to <html>. Fakes stand in for the window; the DOM half stubs a document. */
import { afterEach, describe, expect, it, vi } from 'vitest';
import {
  applyLook,
  currentLook,
  endTrying,
  holidayLine,
  setHolidaysOn,
  tryLook,
  type HolidayEnv,
} from '@hatch/ui/holiday';

const CHRISTMAS = new Date(2026, 11, 25, 9);
const NEW_YEARS_EVE = new Date(2026, 11, 31, 9);
const EASTER = new Date(2026, 3, 5, 9); // a celebration with no look file yet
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
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
});

describe('currentLook', () => {
  it('gives the look of a celebration that has one, with nothing stored', () => {
    expect(currentLook(CHRISTMAS, env())).toBe('christmas-day');
    expect(currentLook(NEW_YEARS_EVE, env())).toBe('new-years-eve');
  });

  it('dresses July 4, Halloween and Thanksgiving with nothing stored', () => {
    expect(currentLook(new Date(2027, 6, 4, 9), env())).toBe('independence-day');
    expect(currentLook(new Date(2027, 9, 31, 9), env())).toBe('halloween');
    expect(currentLook(THANKSGIVING_2026, env())).toBe('thanksgiving');
  });

  it('dresses Thanksgiving on the fourth Thursday of each year, and not the day before or after', () => {
    for (const [year, day] of [[2026, 26], [2027, 25]]) {
      expect(currentLook(new Date(year, 10, day, 9), env()), `${year}-11-${day}`).toBe('thanksgiving');
      expect(currentLook(new Date(year, 10, day - 1, 9), env()), `${year}-11-${day - 1}`).toBeNull();
      expect(currentLook(new Date(year, 10, day + 1, 9), env()), `${year}-11-${day + 1}`).toBeNull();
    }
    expect(currentLook(THANKSGIVING_2027, env())).toBe('thanksgiving');
  });

  it('gives none on a day in no holiday, and none for a holiday with no look file', () => {
    expect(currentLook(ORDINARY, env())).toBeNull();
    expect(currentLook(EASTER, env({ local: { 'hatch.holidays.kept': '["easter"]' } }))).toBeNull();
  });

  it('gives none for an observance until it is kept', () => {
    expect(currentLook(MEMORIAL, env())).toBeNull();
  });

  it('gives none when forced colours are on, even for a look being tried', () => {
    expect(currentLook(CHRISTMAS, env({ forced: true }))).toBeNull();
    expect(currentLook(CHRISTMAS, env({ forced: true, session: { 'hatch.holiday.trying': 'christmas-eve' } }))).toBeNull();
  });

  it('lets a look being tried win over off, over the kept list and over the day', () => {
    const trying = { 'hatch.holiday.trying': 'new-years-day' };
    expect(currentLook(ORDINARY, env({ session: trying }))).toBe('new-years-day');
    expect(currentLook(CHRISTMAS, env({ session: trying, local: { 'hatch.holidays': 'off' } }))).toBe('new-years-day');
    expect(currentLook(CHRISTMAS, env({ session: trying, local: { 'hatch.holidays.kept': '[]' } }))).toBe('new-years-day');
  });

  it('ignores a tried look that has no file', () => {
    expect(currentLook(CHRISTMAS, env({ session: { 'hatch.holiday.trying': 'easter' } }))).toBe('christmas-day');
    expect(currentLook(ORDINARY, env({ session: { 'hatch.holiday.trying': 'nonsense' } }))).toBeNull();
  });

  it('gives none when holidays are off', () => {
    expect(currentLook(CHRISTMAS, env({ local: { 'hatch.holidays': 'off' } }))).toBeNull();
  });

  it('reads the kept list: today must be in it', () => {
    expect(currentLook(CHRISTMAS, env({ local: { 'hatch.holidays.kept': '["christmas-day","mlk-day"]' } }))).toBe('christmas-day');
    expect(currentLook(CHRISTMAS, env({ local: { 'hatch.holidays.kept': '["christmas-eve"]' } }))).toBeNull();
    expect(currentLook(CHRISTMAS, env({ local: { 'hatch.holidays.kept': '[]' } }))).toBeNull();
  });

  it('gives a kept observance its look', () => {
    expect(currentLook(MEMORIAL, env({ local: { 'hatch.holidays.kept': '["memorial-day"]' } }))).toBe('memorial-day');
  });

  it('falls back to the defaults for a kept list that is absent or unreadable', () => {
    for (const bad of ['{', 'null', '"christmas-day"', '{"a":1}']) {
      expect(currentLook(CHRISTMAS, env({ local: { 'hatch.holidays.kept': bad } })), bad).toBe('christmas-day');
    }
  });

  it('survives a storage that throws', () => {
    const broken: HolidayEnv = {
      matchMedia: () => ({ matches: false }),
      localStorage: { getItem: throwing, setItem: throwing, removeItem: throwing },
      sessionStorage: { getItem: throwing, setItem: throwing, removeItem: throwing },
    };
    expect(currentLook(CHRISTMAS, broken)).toBe('christmas-day');
    expect(currentLook(ORDINARY, broken)).toBeNull();
  });

  it('survives a matchMedia that throws, and one that is missing', () => {
    const thrower: HolidayEnv = { ...env(), matchMedia: throwing };
    expect(currentLook(CHRISTMAS, thrower)).toBe('christmas-day');
    expect(currentLook(CHRISTMAS, { ...env(), matchMedia: null })).toBe('christmas-day');
  });

  it('gives none with no window, by default', () => {
    expect(typeof window).toBe('undefined');
    expect(currentLook(CHRISTMAS)).toBeNull();
  });

  it('reads the window when there is one', () => {
    const local = storage({ 'hatch.holidays': 'off' });
    vi.stubGlobal('window', { matchMedia: () => ({ matches: false }), localStorage: local, sessionStorage: storage() });
    expect(currentLook(CHRISTMAS)).toBeNull();
    local.data.clear();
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
    expect(currentLook(CHRISTMAS)).toBe('christmas-day');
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
    tryLook('easter', e);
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
    const line = holidayLine(BEFORE_EVE, env());
    expect(line).toMatchObject({ drawn: true, on: true, trying: false, text: 'Christmas Eve today' });
    expect(line.parts).toEqual([{ text: 'Christmas Eve', strong: true }, { text: ' today' }]);
  });

  it('says what comes next on an ordinary day', () => {
    expect(holidayLine(ORDINARY, env())).toMatchObject({ drawn: true, on: true, trying: false, text: 'Next: Independence Day, Jul 4' });
    expect(holidayLine(new Date(2026, 6, 5, 9), env()).text).toBe('Next: Halloween, Oct 31');
    expect(holidayLine(new Date(2026, 10, 1, 9), env()).text).toBe('Next: Thanksgiving, Nov 26');
    expect(holidayLine(new Date(2026, 10, 27, 9), env()).text).toBe('Next: Christmas Eve, Dec 24');
    expect(holidayLine(new Date(2026, 11, 26, 9), env()).text).toBe("Next: New Year's Eve, Dec 31");
  });

  it('says the switch is off, and keeps it off through a holiday', () => {
    const local = { 'hatch.holidays': 'off' };
    expect(holidayLine(ORDINARY, env({ local }))).toMatchObject({ drawn: true, on: false, text: 'Off in this browser' });
    expect(holidayLine(CHRISTMAS, env({ local })).text).toBe('Off in this browser');
  });

  it('names a look being tried, and the tried look wins over off', () => {
    const line = holidayLine(ORDINARY, env({ session: { 'hatch.holiday.trying': 'new-years-eve' }, local: { 'hatch.holidays': 'off' } }));
    expect(line).toMatchObject({ drawn: true, on: false, trying: true, text: "Trying on New Year's Eve" });
    expect(line.parts[1]).toEqual({ text: "New Year's Eve", strong: true });
  });

  it('is not drawn where no holiday with a look is kept', () => {
    expect(holidayLine(ORDINARY, env({ local: { 'hatch.holidays.kept': '[]' } })).drawn).toBe(false);
    expect(holidayLine(ORDINARY, env({ local: { 'hatch.holidays.kept': '["easter"]' } })).drawn).toBe(false);
  });

  it('is drawn for a tried look even where nothing is kept', () => {
    const line = holidayLine(ORDINARY, env({ local: { 'hatch.holidays.kept': '[]' }, session: { 'hatch.holiday.trying': 'christmas-eve' } }));
    expect(line).toMatchObject({ drawn: true, trying: true, text: 'Trying on Christmas Eve' });
  });

  it('is not drawn with no env', () => {
    expect(holidayLine(ORDINARY, null).drawn).toBe(false);
  });

  it('never names a holiday with no look, or one that is not kept', () => {
    // Easter (Apr 5) has no look; Dec 24 is not kept, so the next one named is Dec 25.
    const local = { 'hatch.holidays.kept': '["easter","christmas-day","new-years-eve"]' };
    expect(holidayLine(new Date(2026, 2, 3, 9), env({ local })).text).toBe('Next: Christmas Day, Dec 25');
  });

  it('rolls into next year', () => {
    expect(holidayLine(new Date(2027, 0, 2, 9), env()).text).toBe('Next: Independence Day, Jul 4');
    expect(holidayLine(new Date(2026, 11, 31, 9), env()).text).toBe("New Year's Eve today");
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
