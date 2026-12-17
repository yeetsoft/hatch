/* What the decisions-owed page says and how it sizes its bars, apart from the
   component, for the reason `lib/activityGraph.ts` gives: this app has no DOM
   test setup, so what can be wrong lives in a function with a test beside it. */

import type { DecisionActor, DecisionsOwedStep } from '../types';

/** A wait with nothing behind it - no question was answered - reads "none",
    never 0. */
export const NO_WAIT = 'none';

const MINUTE = 60;
const HOUR = 60 * MINUTE;
const DAY = 24 * HOUR;

const plural = (n: number, unit: string): string => `${n} ${unit}${n === 1 ? '' : 's'}`;

/** How long somebody waited, in the two largest units that say it: "2 days 3
    hours", "5 hours 10 minutes", "40 minutes", "under a minute". `null` is
    "none". */
export function waitWords(seconds: number | null): string {
  if (seconds === null) return NO_WAIT;
  if (seconds < MINUTE) return 'under a minute';

  const days = Math.floor(seconds / DAY);
  const hours = Math.floor((seconds % DAY) / HOUR);
  const minutes = Math.floor((seconds % HOUR) / MINUTE);

  if (days > 0) return hours > 0 ? `${plural(days, 'day')} ${plural(hours, 'hour')}` : plural(days, 'day');
  if (hours > 0) return minutes > 0 ? `${plural(hours, 'hour')} ${plural(minutes, 'minute')}` : plural(hours, 'hour');

  return plural(minutes, 'minute');
}

/** What kind of actor a name is, in words, so a table never leaves it to
    colour or to the name's look. */
export function actorWords(kind: DecisionActor['kind']): string {
  switch (kind) {
    case 'person':
      return 'person';
    case 'key':
      return 'key';
    case 'board':
      return 'board';
    default:
      return 'unknown';
  }
}

/** One step's bar: how tall each half is, as a fraction of the plot's height. */
export interface DecisionBar {
  at: string;
  questions: number;
  pullRequests: number;
  /** Fractions of the plot's height, 0 to 1. */
  questionsFraction: number;
  pullRequestsFraction: number;
  label: string;
}

/** The tallest the plot has to reach: the tallest stack or the limit, whichever
    is larger, so a limit above every bar is still on the plot. */
export function plotTop(steps: Pick<DecisionsOwedStep, 'questions' | 'pullRequests'>[], limit: number | null): number {
  const stacks = steps.map((s) => s.questions + s.pullRequests);

  return Math.max(0, limit ?? 0, ...stacks);
}

/** Where the limit's line stands, as a fraction of the plot's height; `null`
    where there is no limit. Never divides by 0. */
export function limitFraction(
  steps: Pick<DecisionsOwedStep, 'questions' | 'pullRequests'>[],
  limit: number | null,
): number | null {
  if (limit === null) return null;

  const top = plotTop(steps, limit);

  return top > 0 ? limit / top : 0;
}

/** The hover title: the instant, both counts and how long the oldest had
    waited. */
export function stepWords(step: DecisionsOwedStep, locale?: string): string {
  const at = new Date(step.end).toLocaleString(locale, { dateStyle: 'medium', timeStyle: 'short' });
  const oldest = step.oldestWaitSeconds === null ? 'nothing waiting' : `oldest waited ${waitWords(step.oldestWaitSeconds)}`;

  return `${at} - ${plural(step.questions, 'question')} waiting, ${plural(step.pullRequests, 'pull request')} waiting, ${oldest}`;
}

/** Each step's two heights, as a fraction of the larger of the tallest stack and
    the limit. All-zero steps are zero-height bars, never a division by 0. */
export function barsOf(steps: DecisionsOwedStep[], limit: number | null, locale?: string): DecisionBar[] {
  const top = plotTop(steps, limit);

  return steps.map((step) => ({
    at: step.end,
    questions: step.questions,
    pullRequests: step.pullRequests,
    questionsFraction: top > 0 ? step.questions / top : 0,
    pullRequestsFraction: top > 0 ? step.pullRequests / top : 0,
    label: stepWords(step, locale),
  }));
}

/** The text alternative for the whole chart. */
export function chartLabel(steps: DecisionsOwedStep[], limit: number | null): string {
  if (steps.length === 0) return 'Decisions owed: no steps in this window.';

  const tallest = Math.max(...steps.map((s) => s.questions + s.pullRequests));
  const oldest = steps.reduce<number | null>(
    (best, s) => (s.oldestWaitSeconds !== null && (best === null || s.oldestWaitSeconds > best) ? s.oldestWaitSeconds : best),
    null,
  );

  return (
    `Decisions owed over ${plural(steps.length, 'step')}, questions and pull requests stacked. ` +
    `At most ${tallest} waiting at once; the oldest waited ${waitWords(oldest)}.` +
    (limit === null ? '' : ` The project's limit is ${limit}.`)
  );
}
