/* The Holidays page: what it lists and in what order, the words it says, the body each control sends, and what a
   person who is not an admin is given. Plain Node, no DOM: the press, the revert and `Saved` are the browser
   tests' (HolidaysPageTests). */
import { describe, expect, it } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { MemoryRouter } from 'react-router-dom';
import { HOLIDAYS, hasLook } from '@hatch/ui/holiday';
import { HolidaysPage } from './HolidaysPage';
import { allBody, chosen, dateWords, defaultsBody, listedHolidays, looksBody, switchBody, untilWords } from '../lib/holidayList';
import { MeContext } from '../lib/useMe';
import type { Me } from '../types';

const EVE = new Date(2026, 11, 24, 12);
const idsOf = (today: Date) => listedHolidays(today).map((row) => row.holiday.id);

const render = (me: Partial<Me> | null) =>
  renderToStaticMarkup(
    <MemoryRouter>
      <MeContext.Provider value={{ me: me as Me | null, isAdmin: me?.role === 'admin', settled: true }}>
        <HolidaysPage />
      </MeContext.Provider>
    </MemoryRouter>,
  );

describe('the list', () => {
  it('holds the holidays that have a look, and no other', () => {
    const ids = idsOf(EVE);
    expect(ids.sort()).toEqual(HOLIDAYS.filter((h) => hasLook(h.id)).map((h) => h.id).sort());
    expect(hasLook('a-day-with-no-look')).toBe(false);
  });

  it("puts today's holiday first, then the soonest", () => {
    expect(idsOf(EVE).slice(0, 4)).toEqual(['christmas-eve', 'christmas-day', 'new-years-eve', 'new-years-day']);
    expect(listedHolidays(EVE)[0].days).toBe(0);
  });

  it('counts the days from local midnight', () => {
    const days = Object.fromEntries(listedHolidays(new Date(2026, 11, 24, 23, 30)).map((row) => [row.holiday.id, row.days]));
    expect(days['christmas-eve']).toBe(0);
    expect(days['christmas-day']).toBe(1);
    expect(days['new-years-eve']).toBe(7);
  });

  it('starts on the soonest even on an ordinary day', () => {
    expect(idsOf(new Date(2026, 2, 3))[0]).toBe('st-patricks-day');
  });
});

describe('the words', () => {
  it('says Today, Tomorrow, then the days', () => {
    expect(untilWords(0)).toBe('Today');
    expect(untilWords(1)).toBe('Tomorrow');
    expect(untilWords(52)).toBe('In 52 days');
  });

  it('shows the year only when it is not this one', () => {
    expect(dateWords(new Date(2026, 11, 25), EVE)).toBe('Dec 25');
    expect(dateWords(new Date(2027, 0, 1), EVE)).toBe('Jan 1, 2027');
  });

  it("takes the answer's choice, else the kind's default", () => {
    const christmas = HOLIDAYS.find((h) => h.id === 'christmas-day')!;
    const memorial = HOLIDAYS.find((h) => h.id === 'memorial-day')!;
    expect(chosen({ enabled: true, choices: {} }, christmas)).toBe(true);
    expect(chosen({ enabled: true, choices: {} }, memorial)).toBe(false);
    expect(chosen({ enabled: true, choices: { 'christmas-day': false, 'memorial-day': true } }, christmas)).toBe(false);
    expect(chosen({ enabled: true, choices: { 'christmas-day': false, 'memorial-day': true } }, memorial)).toBe(true);
  });
});

describe('what each control sends', () => {
  it('sends a switch for that holiday alone, and the looks switch alone', () => {
    expect(switchBody('halloween', false)).toEqual({ choices: { halloween: false } });
    expect(looksBody(false)).toEqual({ enabled: false });
  });

  it('sends All on and All off for every listed holiday', () => {
    const rows = listedHolidays(EVE);
    const on = allBody(rows, true);
    expect(Object.keys(on.choices!).sort()).toEqual(rows.map((row) => row.holiday.id).sort());
    expect(Object.values(on.choices!).every((value) => value === true)).toBe(true);
    expect(Object.values(allBody(rows, false).choices!).every((value) => value === false)).toBe(true);
  });

  it('sends null for every stored choice on Defaults, and only those', () => {
    expect(defaultsBody({ enabled: false, choices: { halloween: false, 'mlk-day': true, 'a-day-with-no-look': true } })).toEqual({
      choices: { halloween: null, 'mlk-day': null, 'a-day-with-no-look': null },
    });
    expect(defaultsBody({ enabled: true, choices: {} })).toEqual({ choices: {} });
  });
});

describe('the page', () => {
  it('gives an admin switches, the bulk buttons and a Try it on for each row', () => {
    const html = render({ role: 'admin' });
    expect(html).toContain('Holiday looks are on');
    expect(html).toContain('role="switch"');
    expect(html).toContain('aria-label="Christmas Eve"');
    expect(html).toContain('aria-label="Try Christmas Eve on"');
    for (const word of ['All on', 'All off', 'Defaults']) expect(html).toContain(`>${word}<`);
    expect(html).not.toContain('Only an admin can change this.');
  });

  it('gives somebody who is not an admin the sentence, the words On and Off, and Try it on only', () => {
    const html = render({ role: 'user' });
    expect(html).toContain('Holiday looks are on.');
    expect(html).toContain('Only an admin can change this.');
    expect(html).not.toContain('role="switch"');
    expect(html).not.toContain('type="checkbox"');
    for (const word of ['All on', 'All off', 'Defaults']) expect(html).not.toContain(`>${word}<`);
    expect(html).toContain('>On<');
    expect(html).toContain('>Off<');
    expect(html).toContain('aria-label="Try Christmas Eve on"');
  });

  it('names a holiday celebration or observance', () => {
    const html = render({ role: 'user' });
    expect(html).toContain('Celebration');
    expect(html).toContain('Observance: a quiet look');
  });
});
