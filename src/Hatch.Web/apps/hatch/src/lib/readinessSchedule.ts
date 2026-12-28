import { deleteReadinessSchedule, postReadinessNow, putReadinessSchedule } from '../api/client';
import { reportTitle } from './ambitionReport';
import { message } from './errors';
import { tick, untick } from './readinessAreaTicks';
import {
  DEFAULT_FIELDS,
  dayWords,
  partsIn,
  postedSentence,
  rowChanged,
  weekdayLabel,
  whenFromSchedule,
  type ChatScreenSentence,
  type RowFields,
} from './reportSchedule';
import type { ChatReadinessNextPost, ChatReadinessScheduleRow, ReadinessProject } from '../types';

/**
 * What a room's readiness schedule needs that is not drawing: the fields of one schedule, the areas it leaves out,
 * whether the fields changed, the sentences, and the three calls. Every instant is shown in a zone handed in, never the
 * process's own, so a case is worked by hand. The Readiness page's dialog reuses it.
 *
 * Nothing here works out when a readiness post goes. The "Next post" line is the server's reckoning, read from
 * `GET /api/chat/rooms/{id}/readiness-schedule/next`; this file only words it.
 */

/** The fields of one room's readiness schedule: the report's own, and the ids of the areas a post leaves out, ascending. */
export interface ReadinessFields extends RowFields {
  leaveOut: number[];
}

/** What a room with no schedule opens on: Client, every 2 weeks, every area. */
export const DEFAULT_READINESS_FIELDS: ReadinessFields = { ...DEFAULT_FIELDS, leaveOut: [] };

const ascending = (ids: Iterable<number>): number[] => [...new Set(ids)].sort((a, b) => a - b);

/** Every area of the projects, in one list. */
const areasOf = (projects: readonly ReadinessProject[]) => projects.flatMap((p) => p.areas);

/**
 * The areas a schedule leaves out as the editor opens them: the stored ids, and every area under one, of the projects the
 * room carries. An id of an area no longer carried is dropped, so a save never sends one.
 */
export function leaveOutFrom(stored: readonly number[], projects: readonly ReadinessProject[]): number[] {
  const areas = areasOf(projects);
  const left = new Set(stored.filter((id) => areas.some((a) => a.id === id)));
  for (const area of areas) if (area.parentId !== null && left.has(area.parentId)) left.add(area.id);

  return ascending(left);
}

/**
 * A room's readiness schedule as the editor opens it. A room with none opens on the defaults, unticked until the editor
 * is opened. One with a schedule shows its day and time on the reader's clock, as the progress report does.
 */
export function readinessFieldsFromRow(
  row: ChatReadinessScheduleRow | null,
  zone: string,
  projects: readonly ReadinessProject[],
): ReadinessFields {
  const schedule = row?.schedule;
  if (!schedule) return { ...DEFAULT_READINESS_FIELDS };

  return {
    ticked: true,
    ...whenFromSchedule(schedule, zone),
    attachPdf: schedule.attachPdf,
    leaveOut: leaveOutFrom(schedule.leaveOut, projects),
  };
}

/** Whether the fields are not as they opened. A schedule that did not change is not written, so it keeps the zone it was
    set in. */
export function readinessChanged(initial: ReadinessFields, current: ReadinessFields): boolean {
  if (rowChanged(initial, current)) return true;
  if (!current.ticked) return false;

  return initial.leaveOut.length !== current.leaveOut.length || initial.leaveOut.some((id, i) => id !== current.leaveOut[i]);
}

/** The areas of a project that a post would carry: every one not left out. */
export const tickedIn = (project: ReadinessProject, leaveOut: readonly number[]): Set<number> =>
  new Set(project.areas.filter((a) => !leaveOut.includes(a.id)).map((a) => a.id));

/** `leaveOut` after one area of `project` is ticked or unticked, by the rules the dialog follows: unticking takes the
    areas under it, ticking an area under an unticked one ticks that too. The other projects' ids are kept. */
export function leaveOutAfterTick(
  project: ReadinessProject,
  leaveOut: readonly number[],
  id: number,
  on: boolean,
): number[] {
  const here = new Set(project.areas.map((a) => a.id));
  const ticked = on ? tick(project, tickedIn(project, leaveOut), id) : untick(project, tickedIn(project, leaveOut), id);
  const others = leaveOut.filter((x) => !here.has(x));

  return ascending([...others, ...project.areas.filter((a) => !ticked.has(a.id)).map((a) => a.id)]);
}

/** Whether there are areas and every one is left out: nothing would be posted, so Save and Post one now are off. A
    project with no area does not block, and nor do projects with none between them. */
export function nothingTicked(projects: readonly ReadinessProject[], leaveOut: readonly number[]): boolean {
  const areas = areasOf(projects);
  return areas.length > 0 && areas.every((a) => leaveOut.includes(a.id));
}

/** What the editor says while every area is unticked. */
export const TICK_ONE = 'Tick at least one area.';

/** What a room's card says where no readiness schedule is set. */
export const NO_READINESS_SCHEDULE = 'No readiness post is scheduled.';

/** What a room's card says where the room carries no project, so there is nothing to post on. */
export const NEEDS_READINESS_PROJECT = 'A readiness post needs a project, and this room carries none.';

/** What a room's card says where the readiness schedules could not be read. */
export const READINESS_UNREAD = 'Could not read the readiness schedule.';

/** What a room's card says while the readiness schedules are being read. */
export const READINESS_READING = 'Reading the readiness schedule…';

/** What the editor says where the areas could not be read, and so it does not open. */
export const AREAS_UNREAD = 'Could not read the areas.';

const TWO = (n: number) => String(n).padStart(2, '0');

/** "1 area left out", "2 areas left out". */
const leftOut = (count: number): string => (count === 1 ? '1 area left out' : `${count} areas left out`);

/**
 * A room's schedule as one line on its card: "Readiness: every 2 weeks on Friday at 09:00, written for the client, 2 areas
 * left out, with the PDF. Next post Friday 29 January." With none left out, or no PDF, that clause is absent. Day and
 * time are on the reader's clock; where the schedule was set in another zone, the line says which. The count is the
 * number saved.
 */
export function readinessLine(row: ChatReadinessScheduleRow, zone: string, now: Date): string {
  const schedule = row.schedule;
  if (!schedule) return NO_READINESS_SCHEDULE;

  const fields = whenFromSchedule(schedule, zone);
  const every = fields.every === 1 ? 'every week' : `every ${fields.every} weeks`;
  const post = partsIn(new Date(schedule.nextPostAt), zone);
  const next = `${post.weekday} ${dayWords(post, partsIn(now, zone).year)}`;
  const elsewhere = schedule.timeZone !== zone ? ` Set in ${schedule.timeZone} time.` : '';
  const left = schedule.leaveOut.length > 0 ? `, ${leftOut(schedule.leaveOut.length)}` : '';
  const pdf = schedule.attachPdf ? ', with the PDF' : '';

  return `Readiness: ${every} on ${weekdayLabel(fields.weekday)} at ${fields.at}, written for the ${fields.written}${left}${pdf}.${elsewhere} Next post ${next}.`;
}

/** Where the "Next post" read stands. */
export type ReadinessNextState =
  | { kind: 'loading' }
  | { kind: 'failed' }
  | { kind: 'invalid' }
  | { kind: 'ready'; next: ChatReadinessNextPost };

/** The editor's "Next post" line: "Next post: Friday 29 January at 09:00, covering what moved since 15 January." */
export function nextReadinessLine(state: ReadinessNextState, zone: string, now: Date): string {
  switch (state.kind) {
    case 'loading':
      return 'Next post: working it out…';
    case 'failed':
      return 'Could not work out the next post. You can still save.';
    case 'invalid':
      return 'Next post: choose a time of day.';
    case 'ready': {
      const year = partsIn(now, zone).year;
      const post = partsIn(new Date(state.next.nextPostAt), zone);
      const since = partsIn(new Date(state.next.since), zone);

      return `Next post: ${post.weekday} ${dayWords(post, year)} at ${TWO(post.hour)}:${TWO(post.minute)}, covering what moved since ${dayWords(since, year)}.`;
    }
  }
}

/** Writes the room's readiness schedule. A taken write answers the row; a refused one throws, with the server's sentence. */
export const saveReadiness = (roomId: number, fields: ReadinessFields, zone: string) =>
  putReadinessSchedule(roomId, {
    every: fields.every,
    weekday: fields.weekday,
    at: fields.at,
    timeZone: zone,
    written: fields.written,
    leaveOut: fields.leaveOut,
    attachPdf: fields.attachPdf,
  });

/** Removes the room's readiness schedule, and nothing else of the room's. */
export const removeReadiness = (roomId: number) => deleteReadinessSchedule(roomId);

/** Queues one readiness post now and answers the sentence to show: "Queued", or why nothing was, or the error's own
    message. The schedule is not touched. */
export async function postReadiness(roomId: number, fields: ReadinessFields, zone: string): Promise<string> {
  try {
    return postedSentence(
      await postReadinessNow(roomId, {
        written: fields.written,
        every: fields.every,
        timeZone: zone,
        leaveOut: fields.leaveOut,
        attachPdf: fields.attachPdf,
      }),
    );
  } catch (err) {
    return message(err);
  }
}

/**
 * The sentence under the Readiness page's dialog heading: what a post is, in the scope the page holds, and where the rooms
 * come from. A room is listed for the projects in scope.
 */
export function readinessScopeSentence(projects: readonly { name: string }[], isScoped: boolean): ChatScreenSentence {
  const { title } = reportTitle(projects, isScoped);
  const whole = !isScoped && projects.length !== 1;
  const where = whole ? 'every project' : title;
  const carrying = whole ? 'any project' : projects.length === 1 ? title : `any of ${title}`;

  return {
    lead: `Where the areas of ${where} stand when each post goes out, and what moved since the last one. Rooms come from the `,
    tail: `; a room carrying ${carrying} is listed here.`,
  };
}

/** What the dialog says when no room carries a project in scope. */
export const NO_READINESS_ROOMS: ChatScreenSentence = {
  lead: 'No room carries a project on this page yet. Rooms are set up on the ',
  tail: ', where each is given the projects it carries.',
};

/** What a room carries, as one line: "Carries Spotlite and others". Where the reader may see none of the room's projects,
    it carries "others". `nameOf` turns a project key into its name where it is known. */
export function readinessCarriesLine(
  row: Pick<ChatReadinessScheduleRow, 'projects' | 'carriesOthers'>,
  nameOf: (key: string) => string = (key) => key,
): string {
  const names = row.projects.map(nameOf);
  if (names.length === 0) return 'Carries others';

  return `Carries ${names.join(', ')}${row.carriesOthers ? ' and others' : ''}`;
}
