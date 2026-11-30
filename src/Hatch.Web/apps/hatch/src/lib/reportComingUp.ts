/* What the "Coming up" section says, apart from the component that draws it: this
   app has no DOM test setup, so what can be wrong lives in a function with a test
   beside it.

   Nothing here decides which ambitions come next. The server did that -
   GET /api/ambitions/report, `comingUp` - and gave them in board order; this
   only sorts them into the two runs a reader sees and words each one. */

import { stageWord } from '../components/AmbitionHeader';
import type { Reader } from './reportSettings';
import type { AmbitionReport } from '../types';

/** The section's heading. */
export const COMING_UP_HEADING = 'Coming up';

/** One ambition in a run. */
export interface ComingItem {
  key: string;
  title: string;
  /** "9 capabilities", or null where there is none to say. */
  count: string | null;
  /** The first sentence of its description; empty where it has none. */
  summary: string;
  /** Whether the key is drawn beside the title: the team's, not the client's. */
  showKey: boolean;
}

/** A run: a heading and the ambitions under it. */
export interface ComingRun {
  stage: 'ready' | 'shaping';
  heading: string;
  items: ComingItem[];
}

/** "1 capability", "9 capabilities". */
export const capabilityCount = (n: number): string => `${n} ${n === 1 ? 'capability' : 'capabilities'}`;

const CLIENT_HEADINGS = { ready: 'Ready to start', shaping: 'Being shaped' } as const;

/** The runs to draw for a reader: ready ones first, then those being shaped,
    each in the order the server gave. A run with nothing in it is left out, so
    an empty list gives none at all. A ready ambition always says its count; one
    being shaped says it only where it has any. */
export function comingRuns(report: AmbitionReport, reader: Reader): ComingRun[] {
  const runs: ComingRun[] = [];

  for (const stage of ['ready', 'shaping'] as const) {
    const items = report.comingUp
      .filter((a) => a.stage === stage)
      .map(
        (a): ComingItem => ({
          key: a.key,
          title: a.title,
          count: stage === 'ready' || a.capabilities > 0 ? capabilityCount(a.capabilities) : null,
          summary: a.summary,
          showKey: reader === 'team',
        }),
      );

    if (items.length > 0) {
      runs.push({ stage, heading: reader === 'team' ? stageWord(stage) : CLIENT_HEADINGS[stage], items });
    }
  }

  return runs;
}
