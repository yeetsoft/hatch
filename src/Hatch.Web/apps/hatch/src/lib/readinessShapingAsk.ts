/* Asking for an area's next levels from the Readiness page - which areas may be asked for, what a press will do, and
   what it did. The server calls this shaping, a word this page already uses for editing the chart (`mayShape`), so the
   names here say *next levels* or *ask*. This app has no DOM test setup, so what can be wrong lives in a function with
   a test beside it. */

import { deleteAreaShape, postAreaShape } from '../api/client';
import type { AreaShapeOutcome, ReadinessArea, ReadinessProjectShaping, ReadinessShaping } from '../types';
import { message } from './errors';
import type { LevelLabel } from './readinessLadder';
import { ordinal } from './trains';
import { TOP_LEVEL } from './trl';

/** Whether an area may be asked for: `from` is the level its drafts would start above, `why` the reason it cannot. */
export type Askability = { kind: 'askable'; from: number } | { kind: 'refused'; why: string };

/** The rules `AreasController.PostShape` refuses by, in its order: already on its way, a heading, or nothing left
    above the higher of the goal and the level. */
export function askability(area: ReadinessArea, label: LevelLabel): Askability {
  if (area.shaping) {
    return {
      kind: 'refused',
      why:
        area.shaping.state === 'waiting'
          ? `waiting, ${ordinal(area.shaping.place ?? 1)} in line`
          : `${area.shaping.issueKey} is shaping it`,
    };
  }
  if (area.level === null) return { kind: 'refused', why: 'a heading, no level of its own' };

  const from = Math.max(area.goal?.level ?? 0, area.level);
  if (from >= TOP_LEVEL) {
    return {
      kind: 'refused',
      why: area.level >= TOP_LEVEL ? `already at ${label} ${TOP_LEVEL}` : `already aims at ${label} ${TOP_LEVEL}`,
    };
  }

  return { kind: 'askable', from };
}

/** What an open area says of an ask on its way. `issueKey` is the ticket the words follow, and the caller links it;
    a waiting ask has none. */
export function inFlightWords(shaping: ReadinessShaping): { issueKey: string | null; words: string } {
  return shaping.state === 'waiting'
    ? { issueKey: null, words: `Waiting to be shaped, ${ordinal(shaping.place ?? 1)} in line` }
    : { issueKey: shaping.issueKey, words: 'is shaping it' };
}

/** What a press over `ticked` areas will do, or null with none ticked or no pace to go by. The day's room goes to
    the asks already waiting first, since they are filed first. */
export function previewLine(ticked: number, pace: ReadinessProjectShaping | null | undefined): string | null {
  if (ticked === 0 || !pace) return null;

  const room = Math.max(0, pace.dailyLimit - pace.filedInDay);
  const now = Math.min(Math.max(room - pace.waiting, 0), ticked);
  const waits = ticked - now;

  const filed =
    now === 0 ? 'Files no shaping ticket now.' : `Files ${now} shaping ${now === 1 ? 'ticket' : 'tickets'} now.`;
  if (waits === 0) return filed;

  return `${filed} ${waits} ${waits === 1 ? 'waits' : 'wait'}, since this project files ${pace.dailyLimit} a day.`;
}

/** Where an area's goal covers a level with nothing written at it, how to get that level drafted: the first such
    level above the area's own, up to the goal. Null for an area with none, and for one that cannot be asked for. */
export function lowerGoalNote(area: ReadinessArea, label: LevelLabel): string | null {
  if (area.level === null || !area.goal || askability(area, label).kind !== 'askable') return null;

  const written = new Set(area.capabilities.map((cap) => cap.level));
  for (let level = area.level + 1; level <= area.goal.level; level++) {
    if (!written.has(level)) {
      return `Shaping drafts above the goal. To have ${label} ${level} drafted, lower the goal first.`;
    }
  }

  return null;
}

/** What a press did, grouped as the dialog says it: what was filed, what waits and why, and what was refused. An area
    already on its way counts as refused. */
export interface OutcomeLines {
  filed: { areaId: number; name: string; issueKey: string }[];
  waiting: { areaId: number; name: string }[];
  /** The server's sentence for why the waiting ones wait, or null where none does. */
  waitingWhy: string | null;
  refused: { areaId: number; name: string; why: string }[];
}

export function outcomeLines(outcomes: readonly AreaShapeOutcome[], areas: readonly ReadinessArea[]): OutcomeLines {
  const names = new Map(areas.map((a) => [a.id, a.name]));
  const lines: OutcomeLines = { filed: [], waiting: [], waitingWhy: null, refused: [] };

  for (const outcome of outcomes) {
    const { areaId } = outcome;
    const name = names.get(areaId) ?? `Area ${areaId}`;
    if (outcome.outcome === 'filed' && outcome.issueKey) {
      lines.filed.push({ areaId, name, issueKey: outcome.issueKey });
    } else if (outcome.outcome === 'waiting') {
      lines.waiting.push({ areaId, name });
      lines.waitingWhy ??= outcome.sentence ?? null;
    } else {
      lines.refused.push({ areaId, name, why: outcome.sentence ?? 'it was refused' });
    }
  }

  return lines;
}

/** Asks for these areas of one project. Answers what became of each, or the server's refusal of the whole call. */
export async function writeAsk(
  projectId: number,
  areaIds: number[],
): Promise<{ outcomes: AreaShapeOutcome[]; refusal: null } | { outcomes: null; refusal: string }> {
  try {
    return { outcomes: await postAreaShape(projectId, areaIds), refusal: null };
  } catch (err) {
    return { outcomes: null, refusal: message(err) };
  }
}

/** Withdraws an area's waiting ask. Answers null on success or the refusal. */
export async function writeWithdraw(areaId: number): Promise<string | null> {
  try {
    await deleteAreaShape(areaId);
    return null;
  } catch (err) {
    return message(err);
  }
}
