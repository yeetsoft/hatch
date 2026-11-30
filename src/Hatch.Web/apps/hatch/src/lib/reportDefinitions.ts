/* The words at the foot of the progress report, apart from the component that
   draws them: this app has no DOM test setup, so what can be wrong lives in a
   function with a test beside it. Nothing here touches React or the DOM.

   These are fixed text. A session would cost money on every look and could say
   what the figures do not. Where they differ from the docs section "The likely
   finish", the docs win: three delivered, three weeks (21 days), three days. */

import { longDay } from './ambitionReport';
import type { Reader } from './reportSettings';

/** One thing the report uses, and what it means. */
export interface Definition {
  term: string;
  text: string;
}

/** The heading of the section. */
export const HOW_TO_READ = 'How to read this report';

/** The last line on the sheet. */
export const PREPARED_WITH = 'Prepared with Hatch';

/** The three definitions in the words of the reader the report is written for.
    The client's say nothing of columns, keys or verdicts; the team's use the
    board's own words and name the newest verdict. */
export function reportDefinitions(reader: Reader): Definition[] {
  const team = reader === 'team';

  return [
    team
      ? {
          term: 'Holds',
          text: 'A capability holds when its newest verdict is "holds". A "does not hold" or "cannot tell" verdict ends the run, and a later "holds" starts it again.',
        }
      : {
          term: 'Delivered',
          text: 'A capability is delivered when the finished work has been checked and does what the capability says.',
        },
    {
      term: 'Likely done',
      text: `A range of dates worked out from the pace so far: how fast capabilities have ${team ? 'come to hold' : 'been delivered'} since the start, and over the last three weeks. It is a forecast, not a promise, and it appears once three capabilities ${team ? 'hold' : 'are delivered'}.`,
    },
    {
      term: 'Sooner or later',
      text: 'How far the middle of that range moved since the start of the period. A move of three days or less reads as steady.',
    },
  ];
}

/** The definitions the print view carries: what the report counts as done, and
    the likely finish. How far that moved is said in words on the chart and the
    cards. Shorter than the screen's, so that both fit under the first page's
    figures; they mean the same, and the team's still name the newest verdict. */
export function paperDefinitions(reader: Reader): Definition[] {
  const team = reader === 'team';

  return [
    team
      ? {
          term: 'Holds',
          text: 'A capability holds when its newest verdict is "holds". A later "does not hold" or "cannot tell" ends the run.',
        }
      : {
          term: 'Delivered',
          text: 'A capability is delivered when the finished work has been checked and does what it says.',
        },
    {
      term: 'Likely done',
      text: `A range of dates from the pace so far. A forecast, not a promise, shown once three capabilities ${team ? 'hold' : 'are delivered'}.`,
    },
  ];
}

const two = (n: number): string => String(n).padStart(2, '0');

/** When the board was read, on the reader's own clock: "Board read on 15 January
    at 09:02." The year is added only where it is not the year of `now`. Null
    where `readAt` is not a moment, so a bad value draws no line rather than a
    wrong one. */
export function boardReadLine(readAt: string, now: Date): string | null {
  const read = new Date(readAt);
  if (Number.isNaN(read.getTime())) return null;

  return `Board read on ${longDay(read, now)} at ${two(read.getHours())}:${two(read.getMinutes())}.`;
}
