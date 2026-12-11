/* What each runner last said about its account's headroom. Invented, like the
   rest: three of the four runners report, and the fourth has gone quiet, so the
   battery has a headline, a panel and one runner with nothing to show. */

import type { UtilizationRunner } from '../../types';
import { ago, ahead } from './time';

export type RunnerUsage = Pick<UtilizationRunner, 'limits' | 'readAt' | 'receivedAt' | 'source' | 'probeOff'>;

/** By runner name. */
export const usage: Record<string, RunnerUsage> = {
  Nimbus: {
    readAt: ago('50s'),
    receivedAt: ago('45s'),
    source: 'usage probe',
    probeOff: null,
    limits: [
      { window: 'session', label: 'Session', percent: 42, resetsAt: ahead('2.5h') },
      { window: 'weekly', label: 'Weekly', percent: 31, resetsAt: ahead('3d') },
      { window: 'weeklyModel', label: 'Weekly (model)', percent: 18, resetsAt: null },
    ],
  },
  Pipette: {
    readAt: ago('3m'),
    receivedAt: ago('2m'),
    source: 'usage probe',
    probeOff: null,
    limits: [
      { window: 'session', label: 'Session', percent: 12, resetsAt: ahead('4h') },
      { window: 'weekly', label: 'Weekly', percent: 29, resetsAt: ahead('3d') },
    ],
  },
  Sprocket: {
    readAt: ago('2m'),
    receivedAt: ago('90s'),
    source: 'runner report',
    probeOff: null,
    limits: [
      { window: 'session', label: 'Session', percent: 100, resetsAt: ahead('2h') },
      { window: 'weekly', label: 'Weekly', percent: 64, resetsAt: ahead('2d') },
    ],
  },
};
