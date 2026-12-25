/* The words and arithmetic of an open area's detail, apart from the components that draw it. Nothing here touches
   React or the DOM, and nothing here asks the server: the detail's own fetch of the area's events is the component's. */

import { dayOf, dayWords as shortDayWords } from './ambitionLanes';
import { dotsByLevel, goalDay, levelOf } from './readiness';
import type { LevelLabel, ScaleLevel } from './readinessLadder';
import { TOP_LEVEL } from './trl';
import type { CapabilityVerdict, ProjectEvent, ReadinessArea, ReadinessCapability } from '../types';

/** One level of an area's capabilities, for the detail: the level's own number and name, and every capability
    written there, in the read's order. */
export interface LevelGroup {
  level: number;
  name: string;
  caps: ReadinessCapability[];
}

/** An area's capabilities grouped by level, highest first - the reverse of `dotsByLevel`'s order - with each
    group's name from the scale `levels` names. A level with no capability is left out. */
export function byLevelDescending(area: Pick<ReadinessArea, 'capabilities'>, levels: readonly ScaleLevel[]): LevelGroup[] {
  return dotsByLevel(area)
    .map(({ level, caps }) => ({ level, name: levelOf(levels, level)?.name ?? '', caps }))
    .reverse();
}

/** The line above the highest level something is written at, saying what is missing - or null where the area has
    no capability, or something is written at level 9. */
export function missingAbove(area: Pick<ReadinessArea, 'capabilities'>): string | null {
  if (area.capabilities.length === 0) return null;

  const highest = Math.max(...area.capabilities.map((c) => c.level));
  if (highest >= TOP_LEVEL) return null;

  const missing = Array.from({ length: TOP_LEVEL - highest }, (_, i) => highest + 1 + i);
  const list =
    missing.length === 1 ? `${missing[0]}` : `${missing.slice(0, -1).join(', ')} or ${missing[missing.length - 1]}`;

  return `Nothing is written at ${list}. A goal above ${highest} needs a capability there first.`;
}

const VERDICT_WORD: Record<CapabilityVerdict['verdict'], string> = {
  holds: 'Holds',
  does_not_hold: 'Does not hold',
  cannot_tell: 'Could not be told',
};

/** `today`, or `12 Dec` on the reader's day, in UTC - the day `readWords` in `lib/readiness.ts` would show, without
    its "read" and its time. */
function dayWords(at: number, now: Date): string {
  if (dayOf(at, 0) === dayOf(now.getTime(), 0)) return 'today';
  return new Date(at).toLocaleDateString('en-GB', { day: 'numeric', month: 'short', timeZone: 'UTC' });
}

/** A capability's newest verdict, said the way the detail shows it: its word, who looked, the day, and the sha's
    first seven characters - or that it has never been checked. With `offsetMinutes` the day is the reader's, in
    their offset, and never *today*: that is how a page kept on paper says it. */
export function verdictWords(verdict: CapabilityVerdict | null, now: Date, offsetMinutes?: number): string {
  if (verdict === null) return 'Not checked yet';

  const day =
    offsetMinutes === undefined
      ? dayWords(Date.parse(verdict.at), now)
      : shortDayWords(dayOf(Date.parse(verdict.at), offsetMinutes), dayOf(now.getTime(), offsetMinutes));

  return `${VERDICT_WORD[verdict.verdict]}, ${verdict.author}, ${day}, ${verdict.sha.slice(0, 7)}`;
}

/** The capability `event` is about, by `capabilityId`, from `capsById` - or `A capability` where the capability
    has since been removed, or the event names none. */
function capabilityWords(event: ProjectEvent, capsById: ReadonlyMap<number, ReadinessCapability>): string {
  const cap = event.capabilityId === null ? undefined : capsById.get(event.capabilityId);
  return cap?.shortName ?? 'A capability';
}

/** One line saying what an area event did - area_added, area_renamed, area_moved, area_removed, capability_added,
    capability_edited, capability_named, capability_removed, capability_judged, capability_placed, level_changed, goal_set, goal_cleared,
    goal_slotted, climb_started, level_filed, climb_waiting, climb_ended, shaping_asked, shaping_filed,
    shaping_withdrawn. An unknown kind prints its own name, as `kindBadge` does for an issue's. A level change
    names its day, on the clock `offsetMinutes` east of UTC, with the year where it is not `now`'s. */
export function areaEventWords(
  event: ProjectEvent,
  capsById: ReadonlyMap<number, ReadinessCapability>,
  offsetMinutes = 0,
  now = new Date(),
  label: LevelLabel = 'TRL',
): string {
  const payload = (event.payload ?? {}) as Record<string, any>;
  const name = capabilityWords(event, capsById);

  switch (event.kind) {
    case 'area_added':
      return typeof payload.pitchId === 'number' ? `Added from pitch ${payload.pitchId}.` : 'Added.';
    case 'area_renamed': {
      const from = payload.from as { name: string } | undefined;
      const to = payload.to as { name: string } | undefined;
      if (from && to && from.name !== to.name) return `Renamed to "${to.name}".`;
      return 'Its summary changed.';
    }
    case 'area_moved': {
      const from = payload.from as { parentId: number | null } | undefined;
      const to = payload.to as { parentId: number | null } | undefined;
      if (from && to && from.parentId !== to.parentId) return to.parentId === null ? 'Moved to the top level.' : 'Moved under another area.';
      return 'Reordered.';
    }
    case 'area_removed':
      return 'Removed.';
    // The one pair of kinds that names the person: a note is signed, so its history is too.
    case 'note_set':
      return typeof payload.to === 'string' ? `Note set by ${event.actor}: "${payload.to}".` : `Note set by ${event.actor}.`;
    case 'note_cleared':
      return `Note cleared by ${event.actor}.`;
    case 'level_changed': {
      const from = payload.from as number | null;
      const to = payload.to as number;
      const day = shortDayWords(dayOf(Date.parse(event.at), offsetMinutes), dayOf(now.getTime(), offsetMinutes));
      if (from === null) return `Level started at ${to} · ${day}`;
      return `Level ${to > from ? 'rose' : 'fell'} from ${from} to ${to} · ${day}`;
    }
    case 'capability_added':
      return `${name} added.`;
    case 'capability_edited':
      return `${name} edited.`;
    case 'capability_named': {
      const to = payload.to;
      return typeof to === 'string' ? `Renamed to "${to}".` : `${name} renamed.`;
    }
    case 'capability_removed':
      return `${name} removed.`;
    case 'capability_judged': {
      if (payload.verdict === 'holds') return `${name} now holds.`;
      if (payload.verdict === 'does_not_hold') return `${name} does not hold.`;
      if (payload.verdict === 'cannot_tell') return `${name} could not be told.`;
      return `${name} judged.`;
    }
    case 'capability_placed': {
      const from = payload.from as { areaId: number | null } | undefined;
      const to = payload.to as { areaId: number | null; level: number } | undefined;
      if (to === undefined) return `${name} placed.`;
      if (to.areaId === null) return `${name} taken out of this area.`;
      if (from?.areaId === null) return `${name} placed here at level ${to.level}.`;
      if (from && from.areaId !== to.areaId) return `${name} moved here at level ${to.level}.`;
      return `${name} moved to level ${to.level}.`;
    }
    case 'goal_set': {
      const from = payload.from as { level: number; by: string | null } | null | undefined;
      const to = payload.to as { level: number; by: string | null } | undefined;
      /* A key set it on an owner's agent allowance: say which key, and whose. */
      const whose = typeof payload.onAllowanceOf === 'string' ? ` By ${event.actor}, on ${payload.onAllowanceOf}'s allowance.` : '';
      if (to === undefined) return `Goal set.${whose}`;
      if (from && from.level !== to.level) return `Goal changed from ${label} ${from.level} to ${label} ${to.level}.${whose}`;
      if (from) return to.by === null ? `Goal ${label} ${to.level} no longer has a day.` : `Goal ${label} ${to.level} moved to ${goalDay(to.by, true)}.`;
      return `Goal set to ${label} ${to.level}${to.by === null ? '' : ` by ${goalDay(to.by, true)}`}.${whose}`;
    }
    case 'goal_cleared': {
      const from = payload.from as { level: number } | undefined;
      return from === undefined ? 'Goal cleared.' : `Goal ${label} ${from.level} cleared.`;
    }
    case 'goal_slotted':
      return `Goal put on the board as ${payload.ambition}.`;
    case 'climb_started':
      return typeof payload.goal === 'number' ? `Climb started to ${label} ${payload.goal}.` : 'Climb started.';
    case 'level_filed': {
      const level = typeof payload.level === 'number' ? `${label} ${payload.level}` : typeof payload.level === 'string' ? payload.level : null;
      return level !== null && typeof payload.issueKey === 'string' ? `${level} filed as ${payload.issueKey}.` : 'A level was filed.';
    }
    case 'climb_waiting':
      return typeof payload.reason === 'string' ? `Climb waiting. ${payload.reason}` : 'Climb waiting.';
    case 'climb_ended':
      if (payload.why === 'lowered') return 'Climb ended: the goal was lowered.';
      if (payload.why === 'cleared') return 'Climb ended: the goal was cleared.';
      if (payload.why === 'met') return 'Climb ended: the goal was met.';
      if (payload.why === 'no_ladder') return 'Climb ended: the project has no ladder now.';
      if (payload.why === 'heading') return 'Climb ended: the area is a heading now.';
      if (payload.why === 'nothing_left') return 'Climb ended: no level up to the goal files anything more.';
      if (payload.why === 'restarted') return 'Climb ended: the goal was sent again.';
      return 'Climb ended.';
    case 'shaping_asked':
      return `Next levels asked for by ${event.actor}.`;
    case 'shaping_filed':
      return typeof payload.issueKey === 'string' ? `Next levels filed as ${payload.issueKey}.` : 'Next levels filed.';
    case 'shaping_withdrawn':
      return payload.why === 'nothing_left'
        ? 'Ask for next levels dropped: nothing is left above its level.'
        : 'Ask for next levels withdrawn.';
    default:
      return event.kind;
  }
}

/** `open` with `areaId` toggled: closed where it was open, open where it was closed. */
export function toggle(open: ReadonlySet<number>, areaId: number): Set<number> {
  const next = new Set(open);
  if (next.has(areaId)) next.delete(areaId);
  else next.add(areaId);
  return next;
}

/** Opening `areaId` (if it is not already) and asking to scroll `capabilityId` into view, for pressing a dot. */
export interface Reveal {
  open: Set<number>;
  scrollTo: number;
}

export function reveal(open: ReadonlySet<number>, areaId: number, capabilityId: number): Reveal {
  const next = new Set(open);
  next.add(areaId);
  return { open: next, scrollTo: capabilityId };
}

/** The area a link to Readiness asks to have open (`?area=7`), or undefined where the address names none. Only a positive
    whole number is one. */
export function areaInAddress(params: URLSearchParams): number | undefined {
  const value = params.get('area');
  return value !== null && /^[1-9]\d*$/.test(value) ? Number(value) : undefined;
}

/** The project a link to Readiness asks to have its pace open (`?pace=AER`), or undefined where the address names none. */
export function paceInAddress(params: URLSearchParams): string | undefined {
  return params.get('pace') || undefined;
}

/** The address's parameters once the pace dialog has closed: everything but `pace`. */
export function withoutPace(params: URLSearchParams): URLSearchParams {
  const next = new URLSearchParams(params);
  next.delete('pace');
  return next;
}
