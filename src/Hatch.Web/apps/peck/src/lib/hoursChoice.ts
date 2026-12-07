/**
 * Whether the client's version includes the hours, for each list: this phone's own storage, under Peck's own name,
 * never sent anywhere (as `lib/hatchItChoice.ts` keeps its choice). Off until the person ticks it: some engagements
 * never show hours.
 */

/** Where one list's choice is kept: the list's key. */
export const hoursKey = (list: string): string => `peck.report.hours.${list}`;

/** Whether the hours are included for `list`. A store that throws, or holds anything but the tick, reads as off. */
export function readHours(list: string): boolean {
  try {
    return globalThis.localStorage?.getItem(hoursKey(list)) === 'on';
  } catch {
    return false;
  }
}

/** Keeps the choice for `list`. A store that cannot be written is not worth an error: it holds until the page is reloaded. */
export function writeHours(list: string, on: boolean): void {
  try {
    if (on) globalThis.localStorage?.setItem(hoursKey(list), 'on');
    else globalThis.localStorage?.removeItem(hoursKey(list));
  } catch {
    // Not kept: the hours start off next time.
  }
}
