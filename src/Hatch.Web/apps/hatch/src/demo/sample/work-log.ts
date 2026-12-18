/* The sessions behind the demo's tickets: what each run did, in a title that
   reads like a commit subject and a summary that leads with what landed.

   Authors write a session by its end, its length in minutes and what it was
   for; the builder works out the rest. Tokens and price grow with the minutes,
   so a longer session costs more and the totals add up on their own. */

import type { Issue, WorkLog, WorkLogEntry } from '../../types';
import { buildWorkLogEntry, buildWorkLogs } from './build';
import type { WorkLogEntrySeed } from './build';
import { STATUS } from './project';
import type { Offset } from './time';
import { ago, offsetMs } from './time';

/** What a session was for, which says which playbook it ran under. */
type Move = 'shape' | 'break' | 'analyse' | 'build' | 'check';

const MOVES: Record<Move, { id: number; from: number; to: number; model: string; effort: string }> = {
  break: { id: 1, from: STATUS.breakdown, to: STATUS.backlog, model: 'sonnet', effort: 'high' },
  analyse: { id: 2, from: STATUS.todo, to: STATUS.inProgress, model: 'sonnet', effort: 'medium' },
  build: { id: 4, from: STATUS.inProgress, to: STATUS.inReview, model: 'opus', effort: 'high' },
  check: { id: 5, from: STATUS.inReview, to: STATUS.inReview, model: 'sonnet', effort: 'low' },
  shape: { id: 6, from: STATUS.backlog, to: STATUS.todo, model: 'opus', effort: 'medium' },
};

interface Session {
  key: string;
  seed: WorkLogEntrySeed;
  at: number;
}

function session(
  key: string,
  move: Move,
  endedAgo: Offset,
  minutes: number,
  title: string | null,
  summary: string | null,
  extra: Partial<WorkLogEntrySeed> = {},
): Session {
  const endedAt = offsetMs(ago(endedAgo));
  const endedMinutes = Math.round(-endedAt / 60_000);
  const how = MOVES[move];
  return {
    key,
    at: endedAt,
    seed: {
      startedAt: ago(`${endedMinutes + minutes}m`),
      endedAt: ago(endedAgo),
      durationMs: minutes * 60_000,
      title,
      summary,
      described: title !== null,
      turns: 6 + minutes,
      inputTokens: minutes * 220,
      outputTokens: minutes * 1_400,
      cacheCreationTokens: minutes * 5_000,
      cacheReadTokens: minutes * 60_000,
      costUsd: Math.round(minutes * 6) / 100,
      requests: 4 + minutes,
      playbookKey: String(how.id),
      playbookFromStatusId: how.from,
      playbookToStatusId: how.to,
      playbookModel: how.model,
      playbookEffort: how.effort,
      modelFrom: 'row',
      effortFrom: 'row',
      rowModel: how.model,
      rowEffort: how.effort,
      dispatchModel: how.model,
      ...extra,
    },
  };
}

const sessions: Session[] = [
  // A session from before the source was recorded, so it reads as unknown.
  session('CAFE-1', 'shape', '44d', 21, 'Shape the ambition and list its capabilities', 'The Specification now says what done looks like and names three principles. Five capabilities are listed, each with a way to tell it holds.', {
    modelFrom: null,
    effortFrom: null,
    rowModel: null,
    rowEffort: null,
  }),
  session('CAFE-3', 'analyse', '37d', 9, 'Plan the table-code story', 'Two tasks are filed under it: generate the codes and read one in the browser. Nothing else stands in the way.'),
  session('CAFE-4', 'build', '24d', 18, 'Generate a code for each table', 'Each table now has a code made from its number. Tests cover the first and last table. Branch cafe-4-table-codes, sha 3fa9b21.'),
  session('CAFE-5', 'build', '22d', 25, 'Read a table code in the browser', 'The browser reads a code from the camera or a typed number. Branch cafe-5-read-a-code, sha 91c7d0e.'),
  session('CAFE-6', 'analyse', '29d', 12, 'Plan the menu story', 'Two tasks are filed: the menu list and the allergen label. The tax question is asked on the ticket.'),
  session('CAFE-6', 'check', '50m', 4, 'Bring the menu branch up to date', 'The branch already holds the trunk and merges cleanly. Nothing was changed.'),
  session('CAFE-7', 'analyse', '28d', 7, 'Plan the menu list', 'The list is one component with one test. No other ticket stands in the way.'),
  session('CAFE-7', 'build', '1d', 33, 'Build the menu list', 'The menu lists every drink with its price and a running total. Branch cafe-7-menu-list, sha 5d2e8a0, pull request 29.', {
    playbookModel: 'haiku',
    dispatchModel: 'haiku',
    modelFrom: 'pick',
    rowModel: 'sonnet',
    pickSide: 'coding',
    pickBy: 'Bo Perigee',
  }),
  session('CAFE-8', 'analyse', '8d', 8, 'Plan the allergen label', 'The allergen list is already in the menu data. The task is a label and a test with three allergens.'),
  session('CAFE-9', 'analyse', '3h', 11, 'Plan the credit payment', 'The plan is a hold on the balance until the drink is handed over. One decision is open, so a question is asked.'),
  session('CAFE-11', 'analyse', '5h', 6, 'Plan the rounding fix', 'Each line is rounded before the lines are added. The fix adds in whole cents and rounds once.'),
  session('CAFE-14', 'build', '16d', 28, 'Serve open orders oldest first', 'The queue endpoint returns open orders in arrival order. Branch cafe-14-order-queue, sha c80d4e7, pull request 18.'),
  session('CAFE-15', 'build', '3d', 31, 'Draw the first version of the order list', 'The list shows each order and its table. The empty-queue case is still missing.'),
  session('CAFE-15', 'build', '40m', 14, null, null, { outcome: 'dropped', reason: 'error', isError: true }),
  session('CAFE-17', 'analyse', '4d', 5, 'Plan the ready chime', 'The chime waits on the live list. There is nothing to build until it lands.'),
  session('CAFE-18', 'break', '9d', 14, 'Break the seasonal menus epic into stories', 'One story is filed: swap the menu by day cycle. More follow once the menu data has a cycle field.'),
  session('CAFE-21', 'break', '3d', 10, 'Draft the first-month reflection', 'The draft covers what shipped, what stalled and what the sessions cost.'),
  session('CAFE-24', 'break', '1d', 8, 'Specify redeeming stamps', 'The Specification says a regular with ten stamps gets one drink free. It waits on earning stamps.'),
  session('CAFE-26', 'analyse', '33d', 6, 'Plan the large-text story', 'Text size follows the tablet setting. One task covers the price contrast.'),
  session('CAFE-27', 'build', '18d', 12, 'Raise the contrast of prices', 'Prices now meet the accessible contrast ratio. Branch cafe-27-price-contrast, sha 2b7f6c1.'),
  session('CAFE-28', 'build', '11d', 29, 'Name every control for screen readers', 'Every button on the order page has a name a screen reader says aloud. Pull request 24.'),
  session('CAFE-31', 'build', '15d', 17, 'Keep the cup size on reorder', 'Reorder now carries the cup size across. A test covers a large drink. Pull request 19.'),
  session('CAFE-35', 'build', '20d', 15, 'Cut the build scripts from nine files to four', 'Four scripts remain and the build is unchanged. Branch cafe-35-tidy-build-scripts, sha 6a1d9f3.'),
  session('CAFE-36', 'build', '21d', 5, 'Rename the staging site', 'Staging is now called dock everywhere it is named. Pull request 16.'),
  session('CAFE-37', 'build', '27d', 4, 'Add a cup icon as the favicon', 'The browser tab shows a cup. Pull request 9.'),
  session('CAFE-40', 'build', '13d', 21, 'Log orders that take over four minutes', 'Slow orders are logged with their table. Branch cafe-40-log-slow-orders, sha 0e4c7ab, pull request 20.'),
];

/** Every session, numbered in the order it ended, so a later id is a later run. */
const entries: Record<string, WorkLogEntry[]> = {};
[...sessions]
  .sort((a, b) => a.at - b.at)
  .forEach((s, index) => {
    (entries[s.key] ??= []).push(buildWorkLogEntry(index + 1, s.seed));
  });

export function buildSampleWorkLogs(issues: Issue[]): Record<string, WorkLog> {
  return buildWorkLogs(entries, issues);
}
