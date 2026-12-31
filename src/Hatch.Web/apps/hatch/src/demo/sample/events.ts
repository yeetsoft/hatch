/* What happened to the demo's tickets, beyond the ones the builder writes for
   itself. Each ticket's first event is its `created` one, which the issue
   builder adds. Here are its moves between columns, its pull request, its
   claims and its dates; a comment or a question adds its own event, read off
   `activity.ts`, so the two never disagree.

   Authors write events in any order. The builder puts them in time order. */

import type { IssueEvent } from '../../types';
import { commentEvents } from './activity';
import type { EventSeed } from './build';
import { statuses } from './project';
import type { Offset } from './time';
import { ago, ahead } from './time';

const ID: Record<string, number> = Object.fromEntries(statuses.map((s) => [s.name, s.id]));

/** One step in a ticket's path across the board: when, and to which column,
    and optionally who moved it. A runner moves it in the agent's columns. */
type Step = readonly [Offset, string, string?];

function walk(key: string, start: string, steps: Step[], actor = 'Ada Quasar'): EventSeed[] {
  let from = start;
  return steps.map((step) => {
    const seed: EventSeed = {
      key,
      actor: step[2] ?? actor,
      kind: 'status_changed',
      at: ago(step[0]),
      payload: { from, to: step[1], fromId: ID[from], toId: ID[step[1]] },
    };
    from = step[1];
    return seed;
  });
}

function event(key: string, actor: string, kind: IssueEvent['kind'], at: string, payload: IssueEvent['payload'] = null): EventSeed {
  return { key, actor, kind, at, payload };
}

const pr = (key: string, actor: string, at: Offset, number: number): EventSeed =>
  event(key, actor, 'pull_request_changed', ago(at), { from: null, to: `https://forge.example.com/comet-cafe/app/pull/${number}` });

const claimed = (key: string, runner: string, at: Offset): EventSeed =>
  event(key, runner, 'claim_taken', ago(at), { from: null, to: `${runner} at Linux:/srv/comet-cafe/app` });

const released = (key: string, runner: string, at: Offset): EventSeed =>
  event(key, runner, 'claim_released', ago(at), { from: `${runner} at Linux:/srv/comet-cafe/app`, to: null, outcome: 'worked' });

const authored: EventSeed[] = [
  // The ambition and the epics.
  ...walk('CAFE-1', 'Backlog', [['44d', 'To Do'], ['43d', 'In Progress']]),
  ...walk('CAFE-2', 'Backlog', [['40d', 'To Do'], ['39d', 'In Progress']]),
  ...walk('CAFE-12', 'Backlog', [['28d', 'To Do'], ['27d', 'In Progress']]),
  ...walk('CAFE-18', 'Draft', [['10d', 'Breakdown'], ['9d', 'Backlog', 'Pipette']]),
  ...walk('CAFE-20', 'Draft', [['1h', 'Breakdown']]),
  ...walk('CAFE-25', 'Backlog', [['35d', 'To Do'], ['34d', 'In Progress'], ['10d', 'Done']]),

  // Ordering from the table.
  ...walk('CAFE-3', 'Backlog', [['37d', 'To Do'], ['36d', 'In Progress', 'Pipette'], ['22d', 'In Review', 'Pipette'], ['21d', 'Done']]),
  ...walk('CAFE-4', 'Backlog', [['37d', 'To Do'], ['36d', 'In Progress', 'Pipette'], ['25d', 'In Review', 'Pipette'], ['24d', 'Done']]),
  ...walk('CAFE-5', 'Backlog', [['37d', 'To Do'], ['36d', 'In Progress', 'Pipette'], ['22d', 'In Review', 'Pipette'], ['21d', 'Done']]),
  ...walk('CAFE-6', 'Backlog', [['30d', 'To Do'], ['29d', 'In Progress'], ['50m', 'In Review', 'Pipette']]),
  ...walk('CAFE-7', 'Backlog', [['29d', 'To Do'], ['28d', 'In Progress', 'Pipette'], ['1d', 'In Review', 'Pipette']]),
  ...walk('CAFE-8', 'Backlog', [['8d', 'To Do'], ['25m', 'In Progress', 'Nimbus']]),
  ...walk('CAFE-9', 'Backlog', [['3h', 'To Do']]),
  ...walk('CAFE-11', 'Backlog', [['6h', 'To Do']]),

  // The barista screen.
  ...walk('CAFE-13', 'Backlog', [['26d', 'To Do'], ['25d', 'In Progress']]),
  ...walk('CAFE-14', 'Backlog', [['25d', 'To Do'], ['24d', 'In Progress', 'Pipette'], ['16d', 'In Review', 'Pipette'], ['15d', 'Done']]),
  ...walk('CAFE-15', 'Backlog', [['25d', 'To Do'], ['3d', 'In Progress', 'Sprocket']]),
  ...walk('CAFE-16', 'Draft', [['20d', 'Backlog']]),
  ...walk('CAFE-17', 'Draft', [['4d', 'Backlog', 'Pipette']]),
  ...walk('CAFE-21', 'Draft', [['3d', 'Backlog', 'Pipette']]),
  ...walk('CAFE-24', 'Draft', [['1d', 'Breakdown']]),

  // The accessibility pass, and the loose work.
  ...walk('CAFE-26', 'Backlog', [['34d', 'To Do'], ['33d', 'In Progress'], ['17d', 'In Review', 'Pipette'], ['16d', 'Done']]),
  ...walk('CAFE-27', 'Backlog', [['33d', 'To Do'], ['32d', 'In Progress', 'Pipette'], ['18d', 'In Review', 'Pipette'], ['17d', 'Done']]),
  ...walk('CAFE-28', 'Backlog', [['34d', 'To Do'], ['33d', 'In Progress'], ['11d', 'In Review', 'Pipette'], ['10d', 'Done']]),
  ...walk('CAFE-29', 'Backlog', [['1d', 'To Do']]),
  ...walk('CAFE-30', 'Draft', [['7d', 'Backlog']]),
  ...walk('CAFE-31', 'Backlog', [['18d', 'To Do'], ['17d', 'In Progress', 'Pipette'], ['15d', 'In Review', 'Pipette'], ['14d', 'Done']]),
  ...walk('CAFE-32', 'Draft', [['11d', 'Backlog', 'Pipette']]),
  ...walk('CAFE-34', 'Draft', [['5d', 'Backlog', 'Pipette']]),
  ...walk('CAFE-35', 'Backlog', [['22d', 'To Do'], ['21d', 'In Progress', 'Pipette'], ['20d', 'In Review', 'Pipette'], ['19d', 'Done']]),
  ...walk('CAFE-36', 'Backlog', [['21d', 'To Do'], ['21d', 'In Progress', 'Pipette'], ['20d', 'Done']]),
  ...walk('CAFE-37', 'Backlog', [['27d', 'To Do'], ['27d', 'In Progress', 'Pipette'], ['26d', 'Done']]),
  ...walk('CAFE-38', 'Backlog', [['6d', 'To Do']]),
  ...walk('CAFE-39', 'Backlog', [['2d', 'To Do']]),
  ...walk('CAFE-40', 'Backlog', [['15d', 'To Do'], ['14d', 'In Progress', 'Pipette'], ['13d', 'In Review', 'Pipette'], ['12d', 'Done']]),

  // Pull requests and claims.
  pr('CAFE-3', 'Pipette', '23d', 12),
  pr('CAFE-4', 'Pipette', '25d', 10),
  pr('CAFE-5', 'Pipette', '22d', 11),
  pr('CAFE-6', 'Pipette', '50m', 31),
  pr('CAFE-7', 'Pipette', '1d', 29),
  pr('CAFE-14', 'Pipette', '16d', 18),
  pr('CAFE-26', 'Pipette', '17d', 21),
  pr('CAFE-28', 'Pipette', '11d', 24),
  pr('CAFE-31', 'Pipette', '15d', 19),
  pr('CAFE-35', 'Pipette', '20d', 15),
  pr('CAFE-36', 'Pipette', '20d', 16),
  pr('CAFE-37', 'Pipette', '27d', 9),
  pr('CAFE-40', 'Pipette', '13d', 20),
  claimed('CAFE-8', 'Nimbus', '25m'),
  claimed('CAFE-15', 'Sprocket', '3d'),
  released('CAFE-15', 'Sprocket', '40m'),
  released('CAFE-7', 'Pipette', '1d'),
  released('CAFE-6', 'Pipette', '50m'),

  // Dates, flags, edges and people.
  event('CAFE-9', 'Ada Quasar', 'due_changed', ago('3h'), { from: null, to: ahead('9d') }),
  event('CAFE-30', 'Ada Quasar', 'due_changed', ago('1d'), { from: null, to: ahead('3d') }),
  event('CAFE-18', 'Cass Nebula', 'ready_changed', ago('5d'), { from: null, to: ahead('6d') }),
  event('CAFE-9', 'Bo Perigee', 'dependency_added', ago('3h'), { to: 'CAFE-6' }),
  event('CAFE-17', 'Pipette', 'dependency_added', ago('4d'), { to: 'CAFE-15' }),
  event('CAFE-24', 'Cass Nebula', 'dependency_added', ago('1d'), { to: 'CAFE-23' }),
  event('CAFE-11', 'Ada Quasar', 'priority_changed', ago('5h'), { from: 'inherit', to: 'expedited' }),
  // Parked: set aside by a person, and what the Parking Lot holds.
  event('CAFE-22', 'Cass Nebula', 'priority_changed', ago('4d'), { from: 'inherit', to: 'paused' }),
  event('CAFE-32', 'Ada Quasar', 'priority_changed', ago('3d'), { from: 'inherit', to: 'paused' }),
  event('CAFE-38', 'Dev Apogee', 'priority_changed', ago('2d'), { from: 'inherit', to: 'paused' }),
  event('CAFE-41', 'Ada Quasar', 'priority_changed', ago('1d'), { from: 'inherit', to: 'paused' }),
  event('CAFE-34', 'Pipette', 'dangerous_changed', ago('1d'), { from: null, to: 'Floods the order queue with fake orders until it slows. Run it on a staging copy only.' }),
  event('CAFE-15', 'Hatch', 'stalled', ago('40m'), { why: 'The last session ended without a push.' }),
  event('CAFE-9', 'Ada Quasar', 'assignee_changed', ago('3h'), { from: null, to: 'Bo Perigee' }),
  event('CAFE-3', 'Ada Quasar', 'assignee_changed', ago('37d'), { from: null, to: 'Bo Perigee' }),
  event('CAFE-6', 'Ada Quasar', 'assignee_changed', ago('30d'), { from: null, to: 'Cass Nebula' }),
  event('CAFE-12', 'Ada Quasar', 'assignee_changed', ago('28d'), { from: null, to: 'Dev Apogee' }),
  event('CAFE-2', 'Ada Quasar', 'wip_limit_changed', ago('39d'), { from: null, to: 2 }),
  event('CAFE-9', 'Ada Quasar', 'respecified', ago('2h'), { from: '', to: 'A person pays for a finished order with their station credit.' }),
];

const writtenAs = commentEvents().map((c) => event(c.key, c.by, c.kind, c.at));

export const eventSeeds: EventSeed[] = [...authored, ...writtenAs];
