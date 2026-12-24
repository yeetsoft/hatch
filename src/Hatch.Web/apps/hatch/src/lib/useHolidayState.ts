import { useEffect, useState } from 'react';
import { heardHolidays, holidayLine, tryingLook, watchHolidayLine } from '@hatch/ui/holiday';
import type { HolidayAnswer } from '@hatch/ui/holiday';

/** What this browser knows about holidays, as the Holidays page draws it. */
export interface HolidayState {
  /** The installation's answer this browser last heard, or null where it has heard none. */
  answer: HolidayAnswer | null;
  /** The gear's own switch: false where this browser's person turned holiday looks off. */
  gearOn: boolean;
  /** The look being tried this tab, or null. */
  trying: string | null;
  /** The moment this was read. */
  today: Date;
}

function read(): HolidayState {
  const today = new Date();
  return { answer: heardHolidays(), gearOn: holidayLine(today).on, trying: tryingLook(), today };
}

/**
 * Reads the holiday state and reads it again whenever the gear's line would redraw: a switch, a look tried or
 * taken off, local midnight, a tab coming back. Reads from the same store the gear does, so the two cannot drift.
 */
export function useHolidayState(): HolidayState {
  const [state, setState] = useState(read);
  useEffect(() => {
    return watchHolidayLine(() => setState(read()));
  }, []);
  return state;
}
