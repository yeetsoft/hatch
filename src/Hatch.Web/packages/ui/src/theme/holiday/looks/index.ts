/* The looks that have a file. A holiday in the calendar with no file here is offered nowhere. */
import type { EggCostume, SvgNode } from '../egg';
import type { HolidayOrnament } from '../ornament';
import christmasDay from './christmas-day';
import christmasEve from './christmas-eve';
import easter from './easter';
import halloween from './halloween';
import independenceDay from './independence-day';
import juneteenth from './juneteenth';
import laborDay from './labor-day';
import memorialDay from './memorial-day';
import mlkDay from './mlk-day';
import newYearsDay from './new-years-day';
import newYearsEve from './new-years-eve';
import presidentsDay from './presidents-day';
import secondMondayOfOctober from './second-monday-of-october';
import stPatricksDay from './st-patricks-day';
import thanksgiving from './thanksgiving';
import valentinesDay from './valentines-day';
import veteransDay from './veterans-day';

/** What a column head means by its place on the board: just left of where code gets written, where it gets written, and shipped. */
export type FlowRole = 'waiting' | 'inFlight' | 'delivered';

export interface HolidayLook {
  id: string;
  /** The paper laid on the page: an OKLCH chroma and an absolute hue. A quiet look has none. */
  paper?: { tint: number; hue: number };
  /** What the bar's egg wears. An empty `over` is the plain egg in the holiday's warm white. */
  egg: EggCostume;
  /** The bar's picture and texture. */
  ornament?: HolidayOrnament;
  /** The mark beside a quiet look's egg. Apart from `egg`, so whatever draws the costume alone leaves it out. */
  emblem?: SvgNode[];
  /** What a column head wears in place of its dot, by the column's part in the flow. A quiet look has none. */
  icons?: Record<FlowRole, SvgNode[]>;
}

/** The full looks, the winter four first and then the others as a year runs, and then the quiet ones in the order a year runs. */
export const LOOKS: readonly HolidayLook[] = [
  christmasEve,
  christmasDay,
  newYearsEve,
  newYearsDay,
  valentinesDay,
  stPatricksDay,
  easter,
  independenceDay,
  halloween,
  thanksgiving,
  mlkDay,
  presidentsDay,
  memorialDay,
  juneteenth,
  laborDay,
  secondMondayOfOctober,
  veteransDay,
];

export const lookIds = (): string[] => LOOKS.map((look) => look.id);

export const hasLook = (id: string): boolean => LOOKS.some((look) => look.id === id);

export const eggOf = (id: string): EggCostume | undefined => LOOKS.find((look) => look.id === id)?.egg;

export const ornamentOf = (id: string): HolidayOrnament | undefined => LOOKS.find((look) => look.id === id)?.ornament;

export const emblemOf = (id: string): SvgNode[] | undefined => LOOKS.find((look) => look.id === id)?.emblem;

export const iconsOf = (id: string): HolidayLook['icons'] => LOOKS.find((look) => look.id === id)?.icons;
