/* The looks that have a file. A holiday in the calendar with no file here is offered nowhere. */
import type { EggCostume, SvgNode } from '../egg';
import type { HolidayOrnament } from '../ornament';
import christmasDay from './christmas-day';
import christmasEve from './christmas-eve';
import newYearsDay from './new-years-day';
import newYearsEve from './new-years-eve';

/** What a column head means by its place on the board: just left of where code gets written, where it gets written, and shipped. */
export type FlowRole = 'waiting' | 'inFlight' | 'delivered';

export interface HolidayLook {
  id: string;
  /** The paper laid on the page: an OKLCH chroma and an absolute hue. */
  paper: { tint: number; hue: number };
  /** What the bar's egg wears. */
  egg: EggCostume;
  /** The bar's picture and texture. */
  ornament?: HolidayOrnament;
  /** What a column head wears in place of its dot, by the column's part in the flow. */
  icons: Record<FlowRole, SvgNode[]>;
}

export const LOOKS: readonly HolidayLook[] = [christmasEve, christmasDay, newYearsEve, newYearsDay];

export const lookIds = (): string[] => LOOKS.map((look) => look.id);

export const hasLook = (id: string): boolean => LOOKS.some((look) => look.id === id);

export const eggOf = (id: string): EggCostume | undefined => LOOKS.find((look) => look.id === id)?.egg;

export const ornamentOf = (id: string): HolidayOrnament | undefined => LOOKS.find((look) => look.id === id)?.ornament;
export const iconsOf = (id: string): HolidayLook['icons'] | undefined => LOOKS.find((look) => look.id === id)?.icons;
