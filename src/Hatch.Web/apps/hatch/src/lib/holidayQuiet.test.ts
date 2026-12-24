/* The quiet looks: one for each observance, a bar and an emblem and nothing more, and off until switched on.
   holidayLooks.test.ts holds their colours to the contrast floors. */
/// <reference types="node" />
import { readFileSync } from 'node:fs';
import { currentLook, emblemOf, HOLIDAYS, LOOKS, type HolidayEnv, type SvgNode } from '@hatch/ui/holiday';
import { describe, expect, it } from 'vitest';

const css = readFileSync(new URL('../../../../packages/ui/src/theme/holiday/holiday.css', import.meta.url), 'utf8');

const observances = HOLIDAYS.filter((holiday) => holiday.kind === 'observance');

/** Each observance's day in 2027. */
const DAYS: Record<string, Date> = {
  'mlk-day': new Date(2027, 0, 18, 9),
  'presidents-day': new Date(2027, 1, 15, 9),
  'memorial-day': new Date(2027, 4, 31, 9),
  juneteenth: new Date(2027, 5, 19, 9),
  'labor-day': new Date(2027, 8, 6, 9),
  'second-monday-of-october': new Date(2027, 9, 11, 9),
  'veterans-day': new Date(2027, 10, 11, 9),
};

const env = (local: Record<string, string> = {}): HolidayEnv => ({
  matchMedia: null,
  localStorage: { getItem: (key) => local[key] ?? null, setItem: () => undefined, removeItem: () => undefined },
  sessionStorage: null,
});

const all = (nodes: SvgNode[]): SvgNode[] => nodes.flatMap((node) => [node, ...all(node.children ?? [])]);

describe('the quiet looks', () => {
  it('are one for each observance, and only for those', () => {
    expect(observances.map((holiday) => holiday.id)).toEqual(Object.keys(DAYS));
    expect(LOOKS.filter((look) => look.emblem).map((look) => look.id)).toEqual(Object.keys(DAYS));
  });

  describe.each(Object.keys(DAYS))('%s', (id) => {
    const look = LOOKS.find((entry) => entry.id === id)!;

    it('has an emblem, no paper and no costume', () => {
      expect(look.paper).toBeUndefined();
      expect(look.egg).toEqual({ over: [] });
      expect(emblemOf(id)!.length).toBeGreaterThan(0);
    });

    it('rims the emblem in the bar\'s colour, and draws it in declared tokens', () => {
      const [rim, plain] = emblemOf(id)!;
      expect(rim.children!.length).toBe(plain.children!.length);
      for (const shape of rim.children!) expect(shape.style!.stroke).toBe('var(--chrome)');

      const used = all(plain.children!).flatMap((node) => Object.values(node.style ?? {}));
      for (const value of used.filter((entry) => entry !== 'none')) {
        const token = value.match(/^var\((--holiday-[a-z-]+)\)$/)?.[1];
        expect(token, value).toBeDefined();
        expect(css).toContain(`${token}: #`);
      }
    });

    it('is plain on its day until an admin switches it on', () => {
      expect(currentLook(DAYS[id], env())).toBeNull();
      expect(currentLook(DAYS[id], env({ 'hatch.holidays.kept': JSON.stringify({ enabled: true, choices: { [id]: true } }) }))).toBe(id);
    });
  });

  it('names both days of the second Monday of October', () => {
    expect(observances.find((holiday) => holiday.id === 'second-monday-of-october')!.name).toBe("Columbus Day / Indigenous Peoples' Day");
  });
});
