/** When a waiting version may be asked to take over. */
export type Moment =
  /** Peck is being opened, and no screen is drawn yet. */
  | 'open'
  /** Peck has gone to the background. */
  | 'hidden'
  /** Peck is in front and in use. */
  | 'visible';

/**
 * Whether it is quiet enough for a waiting version to take over. At open nothing
 * is on screen to lose. In the background it waits for nothing to be busy. In
 * front it never does.
 */
export function mayTakeOver({ moment, busy }: { moment: Moment; busy: boolean }): boolean {
  switch (moment) {
    case 'open':
      return true;
    case 'hidden':
      return !busy;
    case 'visible':
      return false;
  }
}
