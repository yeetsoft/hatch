import { partsIn } from './reportSchedule';
import type { ChatFlowNextPost, ChatFlowScheduleRow } from '../types';

/**
 * What a room's flow schedule fields and line need that is not drawing: the fields of one schedule
 * and whether they changed, and the sentences. Every instant is shown in a zone handed in, never the
 * process's own, so a case is worked by hand.
 *
 * Nothing here works out when a flow report posts. The "Next post" line is the server's reckoning, read
 * from `GET /api/chat/rooms/{id}/flow-schedule/next`; this file only words it.
 */

/** The periods, in hours, the server accepts. */
export const FLOW_EVERY_CHOICES: readonly number[] = [1, 2, 3, 4, 6, 8, 12, 24];

/** The fields of one room's flow schedule. */
export interface FlowFields {
  everyHours: number;
  /** `HH:mm` of the daily post, on the reader's clock. */
  from: string;
}

/** What a room scheduled for the first time starts on: the server's own defaults. */
export const DEFAULT_FLOW_FIELDS: FlowFields = { everyHours: 4, from: '09:00' };

const TWO = (n: number) => String(n).padStart(2, '0');

/** `HH:mm` to minutes since midnight. */
const minutesOf = (clock: string): number => {
  const [h, m] = clock.split(':').map(Number);
  return h * 60 + m;
};

/**
 * A room's flow schedule as the card opens it. A room with none opens on the defaults. One set in the
 * reader's own zone shows its stored fields as they are. One set in another zone is read on the
 * reader's clock off the instant it next posts: that instant's time on the schedule's own clock, less
 * its distance from the daily slot, is a daily slot, and that instant is then read in the reader's zone.
 */
export function flowFieldsFromRow(row: ChatFlowScheduleRow | null, zone: string): FlowFields {
  const schedule = row?.schedule;
  if (!schedule) return { ...DEFAULT_FLOW_FIELDS };
  if (schedule.timeZone === zone) return { everyHours: schedule.everyHours, from: schedule.startsAt };

  const next = new Date(schedule.nextPostAt);
  const there = partsIn(next, schedule.timeZone);
  const sinceDaily = (((there.hour * 60 + there.minute - minutesOf(schedule.startsAt)) % 1440) + 1440) % 1440;
  const daily = partsIn(new Date(next.getTime() - sinceDaily * 60_000), zone);

  return { everyHours: schedule.everyHours, from: `${TWO(daily.hour)}:${TWO(daily.minute)}` };
}

/** Whether the fields are not as they opened. A schedule that did not change is not written, so it
    keeps the zone it was set in. */
export const flowChanged = (initial: FlowFields, current: FlowFields): boolean =>
  initial.everyHours !== current.everyHours || initial.from !== current.from;

/** A calendar day on the clock of `zone`, as a count of days, so two can be told apart. */
function dayNumber(instant: Date, zone: string): number {
  const parts = new Intl.DateTimeFormat('en-GB', { timeZone: zone, year: 'numeric', month: 'numeric', day: 'numeric' })
    .formatToParts(instant);
  const get = (type: string) => Number(parts.find((p) => p.type === type)?.value);

  return Math.round(Date.UTC(get('year'), get('month') - 1, get('day')) / 86_400_000);
}

/** A post's time and day: "13:00 today", "13:00 tomorrow", or "13:00 on Friday 29 January" (with the
    year where it is not this one). */
export function flowWhen(instant: Date, zone: string, now: Date): string {
  const post = partsIn(instant, zone);
  const clock = `${TWO(post.hour)}:${TWO(post.minute)}`;
  const away = dayNumber(instant, zone) - dayNumber(now, zone);
  if (away === 0) return `${clock} today`;
  if (away === 1) return `${clock} tomorrow`;

  const year = post.year === partsIn(now, zone).year ? '' : ` ${post.year}`;
  return `${clock} on ${post.weekday} ${post.day} ${post.month}${year}`;
}

/** The next post in words, saying where it carries the week's chart. */
export function flowNextWords(next: ChatFlowNextPost, zone: string, now: Date): string {
  return `${flowWhen(new Date(next.nextPostAt), zone, now)}${next.nextIsDaily ? ", with the week's chart" : ''}`;
}

/** What a room's card says where no flow schedule is set. */
export const NO_FLOW_SCHEDULE = 'No flow report is scheduled.';

/** What a room's card says where the room carries no project, so there is nothing to report on. */
export const NEEDS_FLOW_PROJECT = 'A flow report needs a project, and this room carries none.';

/** What a room's card says where the flow schedules could not be read. */
export const FLOW_UNREAD = 'Could not read the flow schedule.';

/** The period in words: "every hour", "every 4 hours". */
export const everyWords = (hours: number): string => (hours === 1 ? 'every hour' : `every ${hours} hours`);

/**
 * A room's flow schedule as one line on its card: "Flow report: every 4 hours from 09:00, with the
 * week's chart at 09:00. Next post 13:00 today." Times are on the reader's clock; where the schedule
 * was set in another zone, the line says which. The next post is the server's instant, only worded here.
 */
export function flowLine(row: ChatFlowScheduleRow, zone: string, now: Date): string {
  const schedule = row.schedule;
  if (!schedule) return NO_FLOW_SCHEDULE;

  const fields = flowFieldsFromRow(row, zone);
  const elsewhere = schedule.timeZone !== zone ? ` Set in ${schedule.timeZone} time.` : '';
  const next = flowWhen(new Date(schedule.nextPostAt), zone, now);

  return `Flow report: ${everyWords(fields.everyHours)} from ${fields.from}, with the week's chart at ${fields.from}.${elsewhere} Next post ${next}.`;
}

/** Where the "Next post" read stands. */
export type FlowNextState =
  | { kind: 'loading' }
  | { kind: 'failed' }
  | { kind: 'invalid' }
  | { kind: 'ready'; next: ChatFlowNextPost };

/** The whole "Next post" line for a state. The failing sentence says Save still works. */
export function nextFlowLine(state: FlowNextState, zone: string, now: Date): string {
  switch (state.kind) {
    case 'loading':
      return 'Next post: working it out…';
    case 'failed':
      return 'Could not work out the next post. You can still save.';
    case 'invalid':
      return 'Next post: choose a time of day.';
    case 'ready':
      return `Next post: ${flowNextWords(state.next, zone, now)}.`;
  }
}
