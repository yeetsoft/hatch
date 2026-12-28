/* Adding, renaming, moving and removing an area from the Readiness page - the same split capabilityEdit.ts makes, and
   for the same reason: this app has no DOM test setup, so what can be wrong lives in a function with a test beside it.

   Every write answers null on success or the server's own refusal sentence, never throwing - the page shows that
   sentence beside the control that caused it and keeps whatever was typed. */

import { addArea, clearAreaNote, editArea, orderAreas, removeArea, setAreaNote } from '../api/client';
import type { AreaOrderRequest, Me, ReadinessArea, ReadinessProject } from '../types';
import { reordered } from './capabilityEdit';
import { message } from './errors';

/** The most characters an area's name holds - the server's own limit, which the field holds a person to as they type. */
export const AREA_NAME_MAX = 60;

/** The most characters an area's summary holds. */
export const AREA_SUMMARY_MAX = 300;

/** The most characters an area's note holds. */
export const AREA_NOTE_MAX = 300;

/**
 * Whether a person may shape the areas from this browser: only `person` and `local` have a name to write under - a
 * `key` is a program, never a browser reading this page, and `none` is nobody signed in. `null` is the first read not
 * having answered yet. The same rule as `homeCardApplies`.
 */
export const mayShape = (me: Me | null): boolean => me?.kind === 'person' || me?.kind === 'local';

/** One place an area may go: the top level (`id` null) or under the top-level area `id`, which has `under` areas under
    it already. */
export interface UnderChoice {
  id: number | null;
  name: string;
  under: number;
}

/** How many areas sit directly under this one. */
export function childCount(project: ReadinessProject, areaId: number): number {
  return project.areas.filter((a) => a.parentId === areaId).length;
}

/** The choices of an Under select: No area first, then each top-level area of the project but `excludeId`. An area
    goes one level deep, so an area under another is never a choice. */
export function underChoices(project: ReadinessProject, excludeId?: number): UnderChoice[] {
  return [
    { id: null, name: 'No area', under: 0 },
    ...project.areas
      .filter((a) => a.parentId === null && a.id !== excludeId)
      .map((a) => ({ id: a.id, name: a.name, under: childCount(project, a.id) })),
  ];
}

/** What an Under option reads: the name, and the count of areas already under it where there are any. */
export function underLabel(choice: UnderChoice): string {
  if (choice.id === null) return 'No area (the top level)';
  return choice.under > 0 ? `${choice.name} · ${choice.under} under it` : choice.name;
}

/** The areas that share this one's parent, itself among them, in the order the read lists them. The read carries no
    position: each top-level area is followed by those under it, so filtering by parent keeps the order. */
export function siblingsOf(project: ReadinessProject, area: Pick<ReadinessArea, 'parentId'>): ReadinessArea[] {
  return project.areas.filter((a) => a.parentId === area.parentId);
}

/** The body that puts `area` one place up or down among its siblings - every sibling, in the order wanted - or null at
    the end that has no such neighbour. */
export function orderAfterMove(
  project: ReadinessProject,
  area: ReadinessArea,
  direction: 'up' | 'down',
): AreaOrderRequest | null {
  const ids = siblingsOf(project, area).map((a) => a.id);
  const next = reordered(ids, area.id, direction);
  return next === null ? null : { parentId: area.parentId, ids: next };
}

/** The word for a count of areas or capabilities. */
const counted = (n: number, one: string, many: string) => `${n} ${n === 1 ? one : many}`;

/** What the line at the foot of an open area offers, and what it says about what it does not. */
export interface ThisAreaLine {
  /** One sentence for each limit that applies, in order, or none. */
  sentences: string[];
  moveUp: boolean;
  moveDown: boolean;
  moveUnder: boolean;
  remove: boolean;
}

/** The presses an area is offered and the limits sentences for the ones it is not. Rename is always offered. */
export function thisAreaLine(area: ReadinessArea, project: ReadinessProject): ThisAreaLine {
  const siblings = siblingsOf(project, area);
  const index = siblings.findIndex((a) => a.id === area.id);
  const under = childCount(project, area.id);
  const held = area.capabilities.length;
  const sentences: string[] = [];

  if (under > 0) {
    sentences.push(
      `${area.name} has ${counted(under, 'area', 'areas')} under it, so it stays at the top level and cannot be removed while ${under === 1 ? 'it is' : 'they are'} there.`,
    );
  }
  if (held > 0) {
    sentences.push(
      `${area.name} holds ${counted(held, 'capability', 'capabilities')}, so it cannot be removed while ${held === 1 ? 'it is' : 'they are'} written on it.`,
    );
  }

  /* Somewhere to go: the top level, unless it is already there, and each other top-level area. */
  const somewhere = underChoices(project, area.id).filter((c) => c.id !== area.parentId).length > 0;

  return {
    sentences,
    moveUp: index > 0,
    moveDown: index >= 0 && index < siblings.length - 1,
    moveUnder: under === 0 && somewhere,
    remove: under === 0 && held === 0,
  };
}

/** Both the name and the summary, trimmed, within the server's limits - checked first so Save need not round-trip to
    say so. The summary is optional. */
export function areaDraftOk(name: string, summary: string): boolean {
  return name.trim() !== '' && name.trim().length <= AREA_NAME_MAX && summary.trim().length <= AREA_SUMMARY_MAX;
}

/** Adds an area, last among its siblings. An empty summary means none, and `parentId` null the top level. Answers null
    on success or the refusal. */
export async function writeAddArea(
  projectId: number,
  name: string,
  summary: string,
  parentId: number | null,
): Promise<string | null> {
  try {
    await addArea(projectId, {
      name: name.trim(),
      ...(summary.trim() === '' ? {} : { summary: summary.trim() }),
      ...(parentId === null ? {} : { parentId }),
    });
    return null;
  } catch (err) {
    return message(err);
  }
}

/** Writes an existing area's name and summary. A blank summary clears it. Answers null on success or the refusal. */
export async function writeEditArea(id: number, name: string, summary: string): Promise<string | null> {
  try {
    await editArea(id, { name: name.trim(), summary: summary.trim() });
    return null;
  } catch (err) {
    return message(err);
  }
}

/** Moves an area under another, or to the top level with null - sent as an explicit null, since the server tells that
    from a `parentId` left out. It goes last among its new siblings. Answers null on success or the refusal. */
export async function writeMoveArea(id: number, parentId: number | null): Promise<string | null> {
  try {
    await editArea(id, { parentId });
    return null;
  } catch (err) {
    return message(err);
  }
}

/** Puts the areas under one parent in the order given. Answers null on success or the refusal. */
export async function writeOrderAreas(projectId: number, request: AreaOrderRequest): Promise<string | null> {
  try {
    await orderAreas(projectId, request);
    return null;
  } catch (err) {
    return message(err);
  }
}

/** What a note's draft stands at: whether it may be saved, and the sentence to show where it is too long. The server
    trims, so the count is of the trimmed text. A blank draft is not saveable but says nothing - Save is simply off. */
export function noteDraft(text: string): { ok: boolean; sentence: string | null } {
  const length = text.trim().length;
  if (length > AREA_NOTE_MAX) {
    return { ok: false, sentence: `A note is at most ${AREA_NOTE_MAX} characters; this one is ${length}.` };
  }
  return { ok: length > 0, sentence: null };
}

/** Saves an area's note. The server trims it and restamps who and when, even where the text is unchanged. Answers null on success or the refusal. */
export async function writeSetNote(id: number, text: string): Promise<string | null> {
  try {
    await setAreaNote(id, text);
    return null;
  } catch (err) {
    return message(err);
  }
}

/** Clears an area's note. Answers null on success or the refusal. */
export async function writeClearNote(id: number): Promise<string | null> {
  try {
    await clearAreaNote(id);
    return null;
  } catch (err) {
    return message(err);
  }
}

/** Removes an area. Answers null on success or the refusal. */
export async function writeRemoveArea(id: number): Promise<string | null> {
  try {
    await removeArea(id);
    return null;
  } catch (err) {
    return message(err);
  }
}
