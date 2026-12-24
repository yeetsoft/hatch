/* Writing capabilities into an area from the Readiness page: the words the forms
   show and the writes they make, apart from the components that draw them, as
   capabilityEdit.ts is for an ambition's page.

   These go by the capability's id and the project's own route, so they reach a
   capability whether or not an ambition drives it. Every write answers null on
   success or the server's own refusal sentence, never throwing. */

import { addProjectCapability, editCapabilityById, removeCapabilityById } from '../api/client';
import type { Capability, ReadinessLevel } from '../types';
import type { ScaleLevel } from './readinessLadder';
import { message } from './errors';

/** The levels a capability may be written at: every one but 0, where nothing holds yet. */
export function levelChoices<L extends ReadinessLevel>(levels: readonly L[]): L[] {
  return levels.filter((level) => level.level > 0);
}

/** A level as a select shows it. */
export function levelLabel(level: ReadinessLevel): string {
  return `${level.level} · ${level.name}`;
}

/** What stands under a level select, in the scale's own words: the level and its stage, what it means and what
    proves it. */
export function meansOf(level: ScaleLevel): { head: string; meaning: string; proof: string } {
  return { head: `${level.label ?? 'TRL'} ${level.level}, ${level.stageName ?? level.stage}.`, meaning: level.meaning, proof: level.proof };
}

/** The capabilities in no area: what may be brought into one. */
export function unplaced(capabilities: readonly Capability[]): Capability[] {
  return capabilities.filter((capability) => capability.areaId == null);
}

async function refusalOf(write: () => Promise<unknown>): Promise<string | null> {
  try {
    await write();
    return null;
  } catch (err) {
    return message(err);
  }
}

/** Adds a capability to an area at a level. No ambition drives it, so it has no position. */
export function writeAddHere(
  projectId: number,
  areaId: number,
  level: number,
  statement: string,
  howToTell: string,
  name: string,
): Promise<string | null> {
  return refusalOf(() =>
    addProjectCapability(projectId, {
      statement: statement.trim(),
      howToTell: howToTell.trim(),
      name: name.trim(),
      areaId,
      level,
    }),
  );
}

/** Writes both lines, the name and the level at once. An empty name clears it. */
export function writeEditHere(
  id: number,
  areaId: number,
  level: number,
  statement: string,
  howToTell: string,
  name: string,
): Promise<string | null> {
  return refusalOf(() =>
    editCapabilityById(id, {
      statement: statement.trim(),
      howToTell: howToTell.trim(),
      name: name.trim(),
      areaId,
      level,
    }),
  );
}

/** Puts a capability in an area at a level: how one is brought in, and how one moves between levels. */
export function writePlace(id: number, areaId: number, level: number): Promise<string | null> {
  return refusalOf(() => editCapabilityById(id, { areaId, level }));
}

/** Takes a capability out of its area. The server takes the two together. */
export function writeTakeOut(id: number): Promise<string | null> {
  return refusalOf(() => editCapabilityById(id, { areaId: null, level: null }));
}

export function writeRemoveHere(id: number): Promise<string | null> {
  return refusalOf(() => removeCapabilityById(id));
}
