/* The looks that have a file. A holiday in the calendar with no file here is offered nowhere. */
import type { EggCostume } from '../egg';
import type { HolidayOrnament } from '../ornament';
import christmasDay from './christmas-day';
import christmasEve from './christmas-eve';
import newYearsDay from './new-years-day';
import newYearsEve from './new-years-eve';

export interface HolidayLook {
  id: string;
  /** The paper laid on the page: an OKLCH chroma and an absolute hue. */
  paper: { tint: number; hue: number };
  /** What the bar's egg wears. */
  egg: EggCostume;
  /** The bar's picture and texture. */
  ornament?: HolidayOrnament;
}

export const LOOKS: readonly HolidayLook[] = [christmasEve, christmasDay, newYearsEve, newYearsDay];

export const lookIds = (): string[] => LOOKS.map((look) => look.id);

export const hasLook = (id: string): boolean => LOOKS.some((look) => look.id === id);

export const eggOf = (id: string): EggCostume | undefined => LOOKS.find((look) => look.id === id)?.egg;

export const ornamentOf = (id: string): HolidayOrnament | undefined => LOOKS.find((look) => look.id === id)?.ornament;
