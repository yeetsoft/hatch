/* A project's own level and stage names on the Readiness page and its file, apart from the components that draw them.
   Nothing here touches React or the DOM. The server has already put the ladder's names on each area's `levelName`,
   `stageName` and goal; what is left is the scale's own parts - the column heads, the stage bands, the pickers, About -
   and the word the page calls a level by. */

import type { ReadinessLadder, ReadinessLevel, ReadinessStage } from '../types';

/** What the page calls a level: the house scale's *TRL*, or *Level* wherever a project has a ladder. */
export type LevelLabel = 'TRL' | 'Level';

/** A level of the scale as one project reads it. `label` and `stageName` are left off where the project has no
    ladder, so a reader of the house scale sees exactly what it always did. `stage` stays the house word, which is
    what a stage's colour is keyed by. */
export interface ScaleLevel extends ReadinessLevel {
  label?: LevelLabel;
  /** The stage as the ladder names it. */
  stageName?: string;
}

/** A ladder as the read may carry it: none, or a cleared one, is no ladder. */
type MaybeLadder = ReadinessLadder | null | undefined;

/** *Level* with any ladder, even one that renames nothing: it is the project's own scale, not NASA's. */
export const labelOf = (ladder: MaybeLadder): LevelLabel => (ladder ? 'Level' : 'TRL');

/** A stage as the ladder names it, or the house word where the ladder leaves it. */
export const stageNameOf = (word: string, ladder: MaybeLadder): string =>
  ladder?.stages.find((s) => s.stage === word)?.name ?? word;

/** The scale's levels as a project reads them. With no ladder, the levels themselves. With one, each level's name and
    meaning from the ladder, and no proof line where the meaning is the ladder's: the house's proof would speak for
    words it was not written for. A level with only its name changed keeps the proof. */
export function levelsOf(levels: readonly ReadinessLevel[], ladder: MaybeLadder): ScaleLevel[] {
  if (!ladder) return [...levels];

  return levels.map((level) => {
    const own = ladder.levels.find((l) => l.level === level.level);
    const stageName = stageNameOf(level.stage, ladder);
    if (!own) return { ...level, label: 'Level', stageName };

    return {
      ...level,
      name: own.name,
      meaning: own.meaning,
      proof: own.meaningFromLadder ? '' : level.proof,
      label: 'Level',
      stageName,
    };
  });
}

/** The scale's stages as a project reads them: the ladder's name, and no house summary where the name is the ladder's -
    the summary was written for the house word. `name` of a stage the ladder leaves is the house word. */
export function stagesOf(stages: readonly ReadinessStage[], ladder: MaybeLadder): ReadinessStage[] {
  if (!ladder) return [...stages];

  return stages.map((stage) => {
    const name = stageNameOf(stage.name, ladder);
    return name === stage.name ? { ...stage } : { ...stage, name, summary: '' };
  });
}

/** How many of the nine levels the ladder gives a name of its own. */
export const renamedCount = (ladder: MaybeLadder): number => ladder?.levels.filter((l) => l.nameFromLadder).length ?? 0;

/** The label the levels of a scale carry, for a part that is handed levels and not the ladder. */
export const labelOfLevels = (levels: readonly ScaleLevel[]): LevelLabel => levels.find((l) => l.label)?.label ?? 'TRL';
