import { STAGES } from './trl';
import type { LadderCapability, LadderDocument, LadderLevel, LadderProposal, ProjectLadder } from '../types';

/**
 * What the project ladder screen works out: a level as a form holds it, the body one level's save sends, where
 * each of the server's refusals belongs, and what a proposal would change. Plain functions, so the screen's
 * words are checked without rendering it. The nine numbers and four ranges are the scale's and are not here
 * to edit; only the words a project puts on them are.
 */

/** The levels a ladder may say something about. */
export const LEVELS = [1, 2, 3, 4, 5, 6, 7, 8, 9] as const;

/** The longest a level's name, a level's meaning, a level's brief and a stage name may be: the server's own limits. */
export const MAX_NAME = 40;
export const MAX_MEANING = 300;
export const MAX_BRIEF = 8_000;

/** The house word for each level, which stands where a ladder writes none. Mirrors the server's scale. */
export const HOUSE_LEVEL_NAMES: Record<number, string> = {
  1: 'Basic principles',
  2: 'Concept',
  3: 'Proof of concept',
  4: 'Works in the lab',
  5: 'Works in a relevant setting',
  6: 'Shown in a relevant setting',
  7: 'Shown in operation',
  8: 'Complete and qualified',
  9: 'Proven in operation',
};

/** The levels a stage covers, in words: "Levels 1 to 3", "Levels 4 and 5", "Level 6". */
export function rangeWords(from: number, to: number): string {
  if (from === to) return `Level ${from}`;
  return to - from === 1 ? `Levels ${from} and ${to}` : `Levels ${from} to ${to}`;
}

/** What raising a goal to a level files. */
export type FilesChoice = 'none' | 'epic' | 'ambition';
export const FILES_CHOICES: readonly FilesChoice[] = ['none', 'epic', 'ambition'];

/** One capability as its three boxes hold it. */
export interface CapabilityDraft {
  name: string;
  statement: string;
  howToTell: string;
}

/** One level as its form holds it: every box a string, so a half-typed field is not lost. */
export interface LevelDraft {
  name: string;
  meaning: string;
  files: FilesChoice;
  design: boolean;
  preApproved: boolean;
  brief: string;
  capabilities: CapabilityDraft[];
}

/** The server's refusals, put where each was caused. */
export interface RoutedFaults {
  /** By level number. */
  byLevel: Record<number, string[]>;
  /** By stage id (concept, prototype, beta, live). */
  byStage: Record<string, string[]>;
  /** Whatever names neither: shown at the top. */
  other: string[];
}

const asChoice = (files: string | null | undefined): FilesChoice =>
  files === 'epic' || files === 'ambition' ? files : 'none';

/** A level as a form holds it; a level the ladder says nothing of is a blank form. */
export function draftOf(level: LadderLevel | undefined): LevelDraft {
  return {
    name: level?.name ?? '',
    meaning: level?.meaning ?? '',
    files: asChoice(level?.files),
    design: level?.design === true,
    preApproved: level?.preApproved === true,
    brief: level?.brief ?? '',
    capabilities: (level?.capabilities ?? []).map((c) => ({
      name: c.name ?? '',
      statement: c.statement ?? '',
      howToTell: c.howToTell ?? '',
    })),
  };
}

/** The four stage names as their boxes hold them, by stage id. */
export function stageDraftOf(ladder: ProjectLadder): Record<string, string> {
  return Object.fromEntries(STAGES.map((s) => [s.id, ladder.stages[s.id] ?? '']));
}

const trimmed = (value: string) => value.trim();

/** A level as the server takes it: trimmed, blanks and defaults left out. Null where nothing is left to say. */
export function levelOf(draft: LevelDraft): LadderLevel | null {
  const level: LadderLevel = {};
  if (trimmed(draft.name)) level.name = trimmed(draft.name);
  if (trimmed(draft.meaning)) level.meaning = trimmed(draft.meaning);
  if (draft.files !== 'none') level.files = draft.files;
  if (draft.design) level.design = true;
  if (draft.preApproved) level.preApproved = true;
  if (trimmed(draft.brief)) level.brief = trimmed(draft.brief);
  // A capability with a name or a way to tell but no statement is sent, so the server's refusal reaches its card.
  const caps: LadderCapability[] = draft.capabilities
    .filter((c) => trimmed(c.name) || trimmed(c.statement) || trimmed(c.howToTell))
    .map((c) => {
      const out: LadderCapability = { statement: trimmed(c.statement) };
      if (trimmed(c.name)) out.name = trimmed(c.name);
      if (trimmed(c.howToTell)) out.howToTell = trimmed(c.howToTell);
      return out;
    });
  if (caps.length > 0) level.capabilities = caps;
  return Object.keys(level).length > 0 ? level : null;
}

/**
 * The body of a save of one level: the ladder as the server holds it now, with that level swapped for the
 * draft. Every other level and every stage name goes back as it is, so editing one level never touches another.
 */
export function bodyFor(
  ladder: ProjectLadder,
  level: number,
  draft: LevelDraft,
): { stages: Record<string, string>; levels: Record<string, LadderLevel> } {
  const levels = { ...ladder.levels };
  const next = levelOf(draft);
  if (next === null) delete levels[String(level)];
  else levels[String(level)] = next;
  return { stages: { ...ladder.stages }, levels };
}

/** The body of a save of the stage names: the ladder as the server holds it, with the four names swapped. */
export function stagesBodyFor(
  ladder: ProjectLadder,
  names: Record<string, string>,
): { stages: Record<string, string>; levels: Record<string, LadderLevel> } {
  const stages: Record<string, string> = {};
  for (const stage of STAGES) {
    const name = trimmed(names[stage.id] ?? '');
    if (name) stages[stage.id] = name;
  }
  return { stages, levels: { ...ladder.levels } };
}

/** Whether a level's form differs from the ladder's own level, so Save has something to say. */
export function levelDirty(ladder: ProjectLadder, level: number, draft: LevelDraft): boolean {
  return JSON.stringify(levelOf(draft)) !== JSON.stringify(levelOf(draftOf(ladder.levels[String(level)])));
}

/** Puts each of the server's refusals on the level or stage it names, and the rest in `other`. */
export function routeFaults(faults: string[]): RoutedFaults {
  const routed: RoutedFaults = { byLevel: {}, byStage: {}, other: [] };
  for (const fault of faults) {
    const level = /^level (\d)/.exec(fault);
    const stage = /^the stage (\w+)/.exec(fault);
    // A stage the server does not know ("x" is not a stage) names no card, so it stays in `other`.
    if (level) {
      const n = Number(level[1]);
      (routed.byLevel[n] ??= []).push(fault);
    } else if (stage) {
      (routed.byStage[stage[1]] ??= []).push(fault);
    } else {
      routed.other.push(fault);
    }
  }
  return routed;
}

/** What raising a goal to a level files, in words: "Files an epic, with design, pre-approved". */
export function filesLine(level: LadderLevel | undefined): string {
  const files = asChoice(level?.files);
  const what = files === 'epic' ? 'an epic' : files === 'ambition' ? 'an ambition' : 'nothing';
  const parts = [`Files ${what}`];
  if (level?.design === true) parts.push('with design');
  if (level?.preApproved === true) parts.push('pre-approved');
  return parts.join(', ');
}

const keyOf = (c: LadderCapability) => (c.name?.trim() || c.statement.trim()).toLowerCase();
const same = (a: LadderCapability, b: LadderCapability) =>
  (a.name ?? '') === (b.name ?? '') && a.statement === b.statement && (a.howToTell ?? '') === (b.howToTell ?? '');

const capabilities = (n: number) => `${n} ${n === 1 ? 'capability' : 'capabilities'}`;

function levelChanges(before: LadderLevel | undefined, after: LadderLevel | undefined): string[] {
  const b = draftOf(before);
  const a = draftOf(after);
  const parts: string[] = [];
  const said = (word: string, was: string, now: string) => {
    if (was === now) return;
    if (was && now) parts.push(`${word} ${was} to ${now}`);
    else if (now) parts.push(`${word} set to ${now}`);
    else parts.push(`${word} cleared`);
  };
  said('name', trimmed(b.name), trimmed(a.name));
  if (trimmed(b.meaning) !== trimmed(a.meaning)) parts.push('meaning changed');
  if (b.files !== a.files) parts.push(`files ${b.files} to ${a.files}`);
  if (b.design !== a.design) parts.push(`design ${a.design ? 'on' : 'off'}`);
  if (b.preApproved !== a.preApproved) parts.push(`pre-approved ${a.preApproved ? 'on' : 'off'}`);
  if (trimmed(b.brief) !== trimmed(a.brief)) parts.push('brief changed');

  const was = before?.capabilities ?? [];
  const now = after?.capabilities ?? [];
  const wasKeys = new Map(was.map((c) => [keyOf(c), c]));
  const nowKeys = new Map(now.map((c) => [keyOf(c), c]));
  const added = now.filter((c) => !wasKeys.has(keyOf(c))).length;
  const removed = was.filter((c) => !nowKeys.has(keyOf(c))).length;
  const changed = now.filter((c) => {
    const old = wasKeys.get(keyOf(c));
    return old !== undefined && !same(old, c);
  }).length;
  if (added > 0) parts.push(`${capabilities(added)} added`);
  if (removed > 0) parts.push(`${capabilities(removed)} removed`);
  if (changed > 0) parts.push(`${capabilities(changed)} changed`);
  return parts;
}

const EMPTY: LadderDocument = { stages: {}, levels: {} };

/**
 * One line for each stage name or level a proposal would change, lowest level first - the stage names, then
 * "Level 3: name Shipped to Featured, brief changed, 2 capabilities added". Empty where it changes nothing.
 */
export function changesOf(proposal: Pick<LadderProposal, 'proposed' | 'before'>): string[] {
  const before = proposal.before ?? EMPTY;
  const after = proposal.proposed ?? EMPTY;
  const lines: string[] = [];
  for (const stage of STAGES) {
    const was = trimmed(before.stages?.[stage.id] ?? '');
    const now = trimmed(after.stages?.[stage.id] ?? '');
    if (was === now) continue;
    if (was && now) lines.push(`Stage ${stage.id}: renamed ${was} to ${now}`);
    else if (now) lines.push(`Stage ${stage.id}: named ${now}`);
    else lines.push(`Stage ${stage.id}: name cleared`);
  }
  for (const level of LEVELS) {
    const parts = levelChanges(before.levels?.[String(level)], after.levels?.[String(level)]);
    if (parts.length > 0) lines.push(`Level ${level}: ${parts.join(', ')}`);
  }
  return lines;
}
