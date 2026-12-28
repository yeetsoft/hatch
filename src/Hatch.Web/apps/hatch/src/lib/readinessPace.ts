/* The Pace dialog on Readiness: the three numbers that set how fast a project moves. What was typed against what the
   project holds, the writes, and the sentences beside each one. No DOM. */

import { message } from './errors';
import type {
  Project,
  ProjectAgentAllowanceWriteRequest,
  ProjectClimbsWriteRequest,
  ProjectShapingWriteRequest,
  ReadinessProject,
} from '../types';

/** The three settings, in the order the dialog draws them. */
export type PaceSetting = 'climbs' | 'allowance' | 'shaping';

/** What was typed in each box; null where the box is untouched. */
export type PaceTyped = Record<PaceSetting, string | null>;

export const UNTOUCHED: PaceTyped = { climbs: null, allowance: null, shaping: null };

/** How many areas climb at once until an owner sets it; a server that predates the field reads as this. */
export const DEFAULT_AREAS_CLIMBING_AT_ONCE = 3;

/** What a project files a day until an owner sets it; a server that predates the field reads as this. */
export const DEFAULT_SHAPING_DAILY_LIMIT = 5;

/** Text that is no whole number, a blank box included, is sent as 0, which the server refuses in its own sentence. */
function wholeNumber(trimmed: string): number {
  const parsed = Number(trimmed);
  return Number.isInteger(parsed) ? parsed : 0;
}

/** How many areas climb at once, or null when it was not changed. */
export function projectClimbsDiff(
  project: Pick<Project, 'areasClimbingAtOnce'>,
  typed: string | null,
): ProjectClimbsWriteRequest | null {
  if (typed === null) return null;
  const atOnce = wholeNumber(typed.trim());
  return atOnce === (project.areasClimbingAtOnce ?? DEFAULT_AREAS_CLIMBING_AT_ONCE) ? null : { atOnce };
}

/** The shaping daily limit, or null when it was not changed. */
export function projectShapingDiff(
  project: Pick<Project, 'shapingDailyLimit'>,
  typed: string | null,
): ProjectShapingWriteRequest | null {
  if (typed === null) return null;
  const dailyLimit = wholeNumber(typed.trim());
  return dailyLimit === (project.shapingDailyLimit ?? DEFAULT_SHAPING_DAILY_LIMIT) ? null : { dailyLimit };
}

/**
 * How many pitches a day an agent's yes may start, or null when it was not changed. 0 is a real setting, so text that
 * is no whole number, a blank box included, is sent as -1, which the server refuses in its own sentence. Where the
 * allowance holds nothing the box opens blank: a blank one is left alone, and any number typed, the old one included,
 * sets it again.
 */
export function projectAgentAllowanceDiff(
  project: Pick<Project, 'agentAllowancePerDay' | 'agentAllowanceHoldsNothing'>,
  typed: string | null,
): ProjectAgentAllowanceWriteRequest | null {
  if (typed === null) return null;
  const trimmed = typed.trim();
  const holdsNothing = project.agentAllowanceHoldsNothing ?? false;
  if (trimmed === '' && holdsNothing) return null;
  const parsed = Number(trimmed);
  const perDay = trimmed !== '' && Number.isInteger(parsed) ? parsed : -1;
  return perDay === (project.agentAllowancePerDay ?? 0) && !holdsNothing ? null : { perDay };
}

/** What a box shows before anything is typed. */
export function savedText(project: Project, setting: PaceSetting): string {
  if (setting === 'climbs') return String(project.areasClimbingAtOnce ?? DEFAULT_AREAS_CLIMBING_AT_ONCE);
  if (setting === 'shaping') return String(project.shapingDailyLimit ?? DEFAULT_SHAPING_DAILY_LIMIT);
  return project.agentAllowanceHoldsNothing ? '' : String(project.agentAllowancePerDay ?? 0);
}

/** Whether Save has anything to write. */
export function paceChanged(project: Project, typed: PaceTyped): boolean {
  return (
    projectClimbsDiff(project, typed.climbs) !== null ||
    projectAgentAllowanceDiff(project, typed.allowance) !== null ||
    projectShapingDiff(project, typed.shaping) !== null
  );
}

export interface PaceWrites {
  climbs: (id: number, request: ProjectClimbsWriteRequest) => Promise<unknown>;
  allowance: (id: number, request: ProjectAgentAllowanceWriteRequest) => Promise<unknown>;
  shaping: (id: number, request: ProjectShapingWriteRequest) => Promise<unknown>;
}

export interface PaceSaved {
  saved: PaceSetting[];
  /** The server's sentence for each setting it refused. */
  refused: Partial<Record<PaceSetting, string>>;
}

/** Writes each changed setting by itself, so one refusal does not lose the others. */
export async function savePace(project: Project, typed: PaceTyped, writes: PaceWrites): Promise<PaceSaved> {
  const result: PaceSaved = { saved: [], refused: {} };
  const climbs = projectClimbsDiff(project, typed.climbs);
  const allowance = projectAgentAllowanceDiff(project, typed.allowance);
  const shaping = projectShapingDiff(project, typed.shaping);

  const write = async (setting: PaceSetting, send: () => Promise<unknown>) => {
    try {
      await send();
      result.saved.push(setting);
    } catch (err) {
      result.refused[setting] = message(err);
    }
  };

  if (climbs !== null) await write('climbs', () => writes.climbs(project.id, climbs));
  if (allowance !== null) await write('allowance', () => writes.allowance(project.id, allowance));
  if (shaping !== null) await write('shaping', () => writes.shaping(project.id, shaping));

  return result;
}

/** What stays typed once a save has answered: only what was refused. */
export function keptAfterSave(typed: PaceTyped, refused: PaceSaved['refused']): PaceTyped {
  return {
    climbs: refused.climbs === undefined ? null : typed.climbs,
    allowance: refused.allowance === undefined ? null : typed.allowance,
    shaping: refused.shaping === undefined ? null : typed.shaping,
  };
}

/** What the climbs setting does, and what happens at its limit. */
export function climbsSentence(project: Pick<Project, 'areasClimbingAtOnce'>): string {
  const atOnce = project.areasClimbingAtOnce ?? DEFAULT_AREAS_CLIMBING_AT_ONCE;
  return `Up to ${atOnce} ${atOnce === 1 ? 'area climbs' : 'areas climb'} at once. Past that, an area waits in line for a place.`;
}

export const CLIMBS_NEED_A_LADDER = 'Climbs need a ladder.';

/** Where the project's climbs stand: the areas climbing, those waiting for a place, and any waiting for something else. */
export function climbsStanding(project: Pick<ReadinessProject, 'areas'>): string {
  let climbing = 0;
  let inLine = 0;
  let held = 0;
  for (const { climb } of project.areas) {
    if (climb?.state === 'climbing') climbing += 1;
    else if (climb?.state === 'waiting') {
      if (climb.place != null) inLine += 1;
      else held += 1;
    }
  }

  const places = `${climbing} climbing now, ${inLine} waiting for a place.`;
  return held === 0 ? places : `${places} ${held} more ${held === 1 ? 'waits' : 'wait'} for another reason.`;
}

/** What the dialog says where the owner who set the agent allowance no longer owns the project. */
export const AGENT_ALLOWANCE_HOLDS_NOTHING = 'The allowance holds nothing until an owner sets it again.';

/** What the agent allowance does, and what happens at its limit. */
export function allowanceSentence(project: Pick<Project, 'agentAllowancePerDay' | 'agentAllowanceHoldsNothing'>): string {
  if (project.agentAllowanceHoldsNothing) return AGENT_ALLOWANCE_HOLDS_NOTHING;
  const perDay = project.agentAllowancePerDay ?? 0;
  if (perDay === 0) return "Agents only advise: an agent's yes starts no pitch.";
  return `Agents may start up to ${perDay} of this project's own pitches a day. Past that, an agent's yes only advises, and the pitch waits.`;
}

export const ALLOWANCE_NEEDS_A_LADDER = 'It acts only in a project with a ladder.';

/** What an owner is told before they set the allowance. */
export const ALLOWANCE_ON_THE_OWNER = "A start is on the owner's authority.";

/** The pitches agents started in the last day and those waiting, or null where the read says nothing of them. */
export function allowanceStanding(
  project: Pick<ReadinessProject, 'allowance' | 'proposals' | 'proposalsMore'>,
): string | null {
  if (!project.allowance) return null;
  const waiting = (project.proposals?.length ?? 0) + (project.proposalsMore ?? 0);
  return `${project.allowance.startedInDay} started in the last 24 hours, ${waiting} ${waiting === 1 ? 'pitch' : 'pitches'} waiting.`;
}

/** What the shaping limit does, and what happens at its limit. */
export function shapingSentence(project: Pick<Project, 'shapingDailyLimit'>): string {
  const limit = project.shapingDailyLimit ?? DEFAULT_SHAPING_DAILY_LIMIT;
  return `Hatch files up to ${limit} shaping ${limit === 1 ? 'ticket' : 'tickets'} a day. Past that, an ask waits, and is filed oldest first as room opens, on a look every 15 minutes.`;
}

/** The shaping tickets filed in the last day and the asks waiting, or null where the read says nothing of them. */
export function shapingStanding(project: Pick<ReadinessProject, 'shaping'>): string | null {
  const shaping = project.shaping;
  if (!shaping) return null;
  return `${shaping.filedInDay} filed in the last 24 hours, ${shaping.waiting} ${shaping.waiting === 1 ? 'ask' : 'asks'} waiting.`;
}
