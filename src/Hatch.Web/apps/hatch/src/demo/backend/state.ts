/* The one object every handler reads: the sample with its time markers turned
   into real dates, and the moment that was measured from. Read only here.
   Writes arrive with the demo's later tasks. */

import { resolveSample, sample, type DemoSample } from '../sample';

export interface DemoState extends DemoSample {
  /** The moment the page loaded, for anything that is judged against the clock. */
  now: Date;
}

/** A fresh copy of the sample, dated from `now`. Each call starts afresh. */
export function createDemoState(now: Date): DemoState {
  return { ...resolveSample(sample, now), now };
}
