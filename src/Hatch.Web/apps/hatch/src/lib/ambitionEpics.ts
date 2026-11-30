/* The open epics under a report lane, apart from the component that draws them:
   which state each stands in, the words for it and where its bar runs. Nothing
   here touches React or the DOM.

   A state is found from the columns' order and the implementation column's
   flag, never from a column's name - an operator renames columns, and a rule
   that read "In Review" would stop applying quietly. */

import { dayOf, dayStart, dayWords, nowX } from './ambitionLanes';
import { boardColumns, implementation } from './columns';
import type { Reader } from './reportSettings';
import { xOf, type Scale } from './timeline';
import type { AmbitionProgressEpic, Status } from '../types';

/** Where an open epic stands: waiting on a person, being built, in a column
    after the one where code is written, or in a column before it. */
export type EpicStand = 'waiting' | 'building' | 'review' | 'next';

/**
 * Where an epic stands. Waiting on a person comes first, whatever column it is
 * in, because that is the one a reader can act on. Otherwise it is the epic's
 * column against the implementation column, in board order. A board with no
 * implementation column, or an epic whose column is not on the board, reads as
 * next.
 */
export function epicStand(epic: AmbitionProgressEpic, statuses: readonly Status[]): EpicStand {
  if (epic.waitsOnPerson) return 'waiting';

  const board = boardColumns([...statuses]);
  const impl = implementation([...statuses]);
  const at = board.findIndex((s) => s.id === epic.statusId);
  const building = impl === null ? -1 : board.findIndex((s) => s.id === impl.id);
  if (at < 0 || building < 0) return 'next';

  if (at === building) return 'building';

  return at > building ? 'review' : 'next';
}

/** The words on an epic's chip: the client's four, or the team's - the column's
    own name, or that it waits on a person. */
export function epicChip(epic: AmbitionProgressEpic, stand: EpicStand, reader: Reader): string {
  if (reader === 'team') return stand === 'waiting' ? 'Waiting on a person' : epic.statusName;

  switch (stand) {
    case 'waiting':
      return 'Waiting on a decision';
    case 'building':
      return 'Building';
    case 'review':
      return 'In review';
    case 'next':
      return 'Up next';
  }
}

/** Which capabilities an epic serves, "serves #1, #4". Where it serves none the
    client's row says nothing more, and the team's says so. */
export function epicServes(epic: AmbitionProgressEpic, reader: Reader): string | null {
  if (epic.serves.length === 0) return reader === 'team' ? 'serves no capability yet' : null;

  return `serves ${[...epic.serves]
    .sort((a, b) => a - b)
    .map((n) => `#${n}`)
    .join(', ')}`;
}

/** The room, in px, the chip and a word or two after it need to stand whole to the
    right of today's line. Where less is left the block goes under the bar. */
export const EPIC_ROOM_PX = 176;

/** Whether the chip has too little lane after today to stand beside the bar. A
    percent each, of the lane. */
export const epicStacked = (today: number, room: number): boolean => 100 - today < room;

/** The violet bar of one epic: where it runs, whether the axis cut it at the
    left, and what its tooltip says. */
export interface EpicBar {
  x: number;
  width: number;
  /** The epic was filed before the axis begins, so its left edge is flat. */
  cut: boolean;
  words: string;
}

/** From the day the epic was filed to today. The axis does not widen for epics:
    one filed before it starts is cut at the left edge. */
export function epicBar(
  epic: AmbitionProgressEpic,
  stand: EpicStand,
  reader: Reader,
  scale: Scale,
  now: Date,
  offsetMinutes: number,
): EpicBar {
  const filed = dayStart(epic.filedOn, offsetMinutes);
  const x = xOf(scale, filed);
  const end = nowX(scale, now);
  const today = dayOf(now.getTime(), offsetMinutes);

  return {
    x,
    width: Math.max(0, end - x),
    cut: filed < scale.from,
    words: `${epicChip(epic, stand, reader)} · filed ${dayWords(epic.filedOn, today)}`,
  };
}

/** An epic as a screen reader hears it: the title (the team's adds the key),
    where it stands, which capabilities it serves and the day it was filed. */
export function epicSentence(
  epic: AmbitionProgressEpic,
  stand: EpicStand,
  reader: Reader,
  now: Date,
  offsetMinutes: number,
): string {
  const today = dayOf(now.getTime(), offsetMinutes);
  const name = reader === 'team' ? `${epic.title} (${epic.key})` : epic.title;
  const serves = epicServes(epic, reader);

  return [
    `Open epic: ${name}.`,
    `${epicChip(epic, stand, reader)}.`,
    serves === null ? null : `${serves[0].toUpperCase()}${serves.slice(1)}.`,
    `Filed ${dayWords(epic.filedOn, today)}.`,
  ]
    .filter(Boolean)
    .join(' ');
}
