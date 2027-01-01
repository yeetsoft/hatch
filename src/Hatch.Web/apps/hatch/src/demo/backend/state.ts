/* The one object every handler reads: the sample with its time markers turned
   into real dates, and the moment that was measured from. A write changes this
   copy and nothing else: the sample is never touched, and a reload makes a new
   copy. */

import type { SavedReadinessViews } from '../../types';
import { resolveSample, sample, type DemoSample } from '../sample';

export interface DemoState extends DemoSample {
  /** The moment the page loaded, for anything that is judged against the clock. */
  now: Date;
  /** The visitor's saved views of the Steer list: none until they save one. */
  readinessViews: SavedReadinessViews;
  /** The day to look again at a parked ticket, `yyyy-MM-dd`, by key. Kept here, not on the wire `Issue`: it is read back as `parked.lookAgainOn`. */
  lookAgain: Record<string, string>;
}

/** A fresh copy of the sample, dated from `now`. Each call starts afresh. */
export function createDemoState(now: Date): DemoState {
  // One parked ticket whose day has come, so the Ballot holds its card and the mark and the sentence show.
  const lookAgain = { 'CAFE-32': new Date(now.getTime() - 86_400_000).toISOString().slice(0, 10) };
  return { ...resolveSample(sample, now), now, readinessViews: { views: [], opens: null }, lookAgain };
}
