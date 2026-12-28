import { reportTitle } from './ambitionReport';
import type { ChatReportLastPost, ChatReportNextPost, ChatReportScheduleRow, Me } from '../types';

/**
 * What the report's schedule dialog and a room's own schedule fields need that is not drawing: who
 * may set a schedule, the fields of one row and whether they changed, and the sentences. Every
 * instant is shown in a zone handed in, never the process's own, so a case is worked by hand.
 *
 * Nothing here works out when a report posts. The "Next post" line is the server's reckoning, read
 * from `GET /api/chat/rooms/{id}/report-schedule/next`; this file only words it.
 */

export type Weekday = 'sunday' | 'monday' | 'tuesday' | 'wednesday' | 'thursday' | 'friday' | 'saturday';

export const WEEKDAYS: readonly Weekday[] = [
  'sunday',
  'monday',
  'tuesday',
  'wednesday',
  'thursday',
  'friday',
  'saturday',
];

/** The weeks between posts the server accepts. */
export const EVERY_CHOICES: readonly number[] = [1, 2, 4];

/** The fields of one room's schedule, and whether the room is ticked: a ticked room is
    scheduled. */
export interface RowFields {
  ticked: boolean;
  every: number;
  weekday: Weekday;
  /** `HH:mm`, on the reader's clock. */
  at: string;
  written: 'client' | 'team';
  /** Whether each post also attaches the report as a PDF. */
  attachPdf: boolean;
}

/** What a room ticked for the first time starts on: the mock's, and Client is the report's own default. */
export const DEFAULT_FIELDS: RowFields = {
  ticked: false,
  every: 2,
  weekday: 'friday',
  at: '09:00',
  written: 'client',
  attachPdf: false,
};

/** The weekday's name as a person reads it. */
export const weekdayLabel = (day: Weekday): string => day[0].toUpperCase() + day.slice(1);

/**
 * Whether the caller may set a schedule. The server decides, with a `403` on the write for anyone
 * else; this only keeps the menu from naming what most readers can never use. An admin may, and so
 * may the local person of a host with no sign-in, which has no role at all. A key never sees the
 * page.
 */
export function canSetSchedule(me: Me | null): boolean {
  return me !== null && (me.kind === 'local' || me.role === 'admin');
}

/** The reader's own time zone, as the browser names it. */
export const readerZone = (): string => Intl.DateTimeFormat().resolvedOptions().timeZone || 'UTC';

const TWO = (n: number) => String(n).padStart(2, '0');

/** An instant on the clock of `zone`. */
interface ZonedParts {
  weekday: string;
  day: number;
  month: string;
  year: number;
  hour: number;
  minute: number;
}

/** The calendar and the clock of `zone` at `instant`, with English names. */
export function partsIn(instant: Date, zone: string): ZonedParts {
  const parts = new Intl.DateTimeFormat('en-GB', {
    timeZone: zone,
    weekday: 'long',
    day: 'numeric',
    month: 'long',
    year: 'numeric',
    hour: '2-digit',
    minute: '2-digit',
    hourCycle: 'h23',
  }).formatToParts(instant);
  const get = (type: string) => parts.find((p) => p.type === type)?.value ?? '';

  return {
    weekday: get('weekday'),
    day: Number(get('day')),
    month: get('month'),
    year: Number(get('year')),
    hour: Number(get('hour')) % 24,
    minute: Number(get('minute')),
  };
}

/** The fields a stored schedule carries that both the progress report's and the readiness schedule's share. */
export interface StoredWhen {
  every: number;
  weekday: string;
  at: string;
  timeZone: string;
  written: 'client' | 'team';
  nextPostAt: string;
}

/**
 * A stored schedule's day and time as the reader's fields. A schedule set in another zone is read off the instant it
 * next posts, on the reader's clock. In the reader's own zone the stored fields are shown as they are.
 */
export function whenFromSchedule(schedule: StoredWhen, zone: string): Pick<RowFields, 'every' | 'weekday' | 'at' | 'written'> {
  const stored = (WEEKDAYS as readonly string[]).includes(schedule.weekday);
  if (schedule.timeZone === zone || !stored) {
    return {
      every: schedule.every,
      weekday: stored ? (schedule.weekday as Weekday) : DEFAULT_FIELDS.weekday,
      at: schedule.at,
      written: schedule.written,
    };
  }

  const when = partsIn(new Date(schedule.nextPostAt), zone);
  return {
    every: schedule.every,
    weekday: when.weekday.toLowerCase() as Weekday,
    at: `${TWO(when.hour)}:${TWO(when.minute)}`,
    written: schedule.written,
  };
}

/**
 * A room's row as the dialog opens it. A room with a schedule is ticked, and shows it at the reader's
 * own weekday and time: a schedule set in another zone is read off the instant it next posts, on the
 * reader's clock. In the reader's own zone the stored fields are shown as they are.
 */
export function rowFromRoom(row: ChatReportScheduleRow, zone: string): RowFields {
  const schedule = row.schedule;
  if (!schedule) return { ...DEFAULT_FIELDS };

  return { ticked: true, ...whenFromSchedule(schedule, zone), attachPdf: schedule.attachPdf };
}

/** Whether `at` is a time the server will take. */
export const validTime = (at: string): boolean => /^([01]\d|2[0-3]):[0-5]\d$/.test(at);

/** Whether a ticked row can be sent: an unticked row has nothing to check. */
export const rowValid = (row: RowFields): boolean => !row.ticked || validTime(row.at);

/**
 * Whether a row is not as it opened. A row that did not change is not written, so a room nobody
 * touched keeps the zone it was set in. Fields of an unticked row that had no schedule do not count.
 */
export function rowChanged(initial: RowFields, current: RowFields): boolean {
  if (initial.ticked !== current.ticked) return true;
  if (!current.ticked) return false;

  return (
    initial.every !== current.every ||
    initial.weekday !== current.weekday ||
    initial.at !== current.at ||
    initial.written !== current.written ||
    initial.attachPdf !== current.attachPdf
  );
}

/** What a room is, "#spotlite-updates", for the labels and the heading of its row. */
export const roomLabel = (channelName: string): string =>
  channelName.startsWith('#') ? channelName : `#${channelName}`;

/**
 * What a room carries and which of its switches are on, as one line: "Carries Spotlite · Changelog
 * on". `nameOf` turns a project key into its name where it is known. Where the room carries
 * projects the reader may not see, the line says it carries others.
 */
export function carriesLine(row: ChatReportScheduleRow, nameOf: (key: string) => string = (key) => key): string {
  const names = row.projects.map(nameOf);
  const carried =
    names.length === 0
      ? 'others'
      : row.carriesOthers
        ? `${names.join(', ')} and others`
        : names.join(', ');
  const switches = [
    row.changelog ? 'Changelog on' : null,
    row.questions ? 'Questions on' : null,
    row.problems ? 'Problems on' : null,
  ].filter((part): part is string => part !== null);

  return [`Carries ${carried}`, ...switches].join(' · ');
}

/** A day on the clock of `zone`, with the year where it is not the year of `now`. */
export function dayWords(parts: ZonedParts, nowYear: number): string {
  const day = `${parts.day} ${parts.month}`;
  return parts.year === nowYear ? day : `${day} ${parts.year}`;
}

/** A period in words, saying once what both ends share: "16 – 29 January", "26 January – 8 February",
    and both years where it crosses one. One day is that day alone. */
export function coversWords(from: Date, to: Date, zone: string, now: Date): string {
  const a = partsIn(from, zone);
  const b = partsIn(to, zone);
  const nowYear = partsIn(now, zone).year;

  if (a.year === b.year && a.month === b.month && a.day === b.day) return dayWords(b, nowYear);
  if (a.year !== b.year) return `${a.day} ${a.month} ${a.year} – ${b.day} ${b.month} ${b.year}`;
  if (a.month !== b.month) return `${a.day} ${a.month} – ${dayWords(b, nowYear)}`;

  return `${a.day} – ${dayWords(b, nowYear)}`;
}

/** The server's answer in words, on the reader's clock: "Friday 29 January at 09:00, covering 16 – 29
    January". */
export function nextPostWords(next: ChatReportNextPost, zone: string, now: Date): string {
  const post = partsIn(new Date(next.nextPostAt), zone);
  const nowYear = partsIn(now, zone).year;
  const covering = coversWords(new Date(next.nextCovers.from), new Date(next.nextCovers.to), zone, now);

  return `${post.weekday} ${dayWords(post, nowYear)} at ${TWO(post.hour)}:${TWO(post.minute)}, covering ${covering}`;
}

/** What a room's card says where no schedule is set. */
export const NO_SCHEDULE = 'No progress report is scheduled.';

/** What a room's card says where the room carries no project, so there is nothing to report on. */
export const NEEDS_PROJECT = 'A progress report needs a project, and this room carries none.';

/** What a room's card says where the schedules could not be read. */
export const SCHEDULE_UNREAD = 'Could not read the report schedule.';

/**
 * A room's schedule as one line on its card: "Progress report: every 2 weeks on Friday at 09:00,
 * written for the client. Next post Friday 29 January." Where the schedule attaches the PDF, the
 * sentence ends "written for the client, with the PDF." Day and time are on the reader's clock; where
 * the schedule was set in another zone, the line says which. The next post is the server's instant,
 * only worded here.
 */
export function scheduleLine(row: ChatReportScheduleRow, zone: string, now: Date): string {
  const schedule = row.schedule;
  if (!schedule) return NO_SCHEDULE;

  const fields = rowFromRoom(row, zone);
  const every = fields.every === 1 ? 'every week' : `every ${fields.every} weeks`;
  const post = partsIn(new Date(schedule.nextPostAt), zone);
  const next = `${post.weekday} ${dayWords(post, partsIn(now, zone).year)}`;
  const elsewhere = schedule.timeZone !== zone ? ` Set in ${schedule.timeZone} time.` : '';

  const pdf = fields.attachPdf ? ', with the PDF' : '';

  return `Progress report: ${every} on ${weekdayLabel(fields.weekday)} at ${fields.at}, written for the ${fields.written}${pdf}.${elsewhere} Next post ${next}.`;
}

/** The last scheduled post that went out, and what it covered: "Last post 15 January, covering 2 – 15
    January." */
export function lastPostLine(lastPost: ChatReportLastPost, zone: string, now: Date): string {
  const sent = partsIn(new Date(lastPost.at), zone);
  const covering = coversWords(new Date(lastPost.covers.from), new Date(lastPost.covers.to), zone, now);

  return `Last post ${dayWords(sent, partsIn(now, zone).year)}, covering ${covering}.`;
}

/** Where the "Next post" read stands. */
export type NextPostState =
  | { kind: 'loading' }
  | { kind: 'failed' }
  | { kind: 'invalid' }
  | { kind: 'ready'; next: ChatReportNextPost };

/** The whole "Next post" line for a state. The failing sentence says Save still works. */
export function nextPostLine(state: NextPostState, zone: string, now: Date): string {
  switch (state.kind) {
    case 'loading':
      return 'Next post: working it out…';
    case 'failed':
      return 'Could not work out the next post. You can still save.';
    case 'invalid':
      return 'Next post: choose a time of day.';
    case 'ready':
      return `Next post: ${nextPostWords(state.next, zone, now)}.`;
  }
}

/** A sentence with the words "Chat screen" in it, split around them so the caller can make them a link:
    `lead` + "Chat screen" + `tail`. */
export interface ChatScreenSentence {
  lead: string;
  tail: string;
}

/**
 * The sentence under the dialog's heading: what the report is, in the scope the tab holds, and where the
 * rooms come from. A room is listed for the projects in the tab.
 */
export function scopeSentence(projects: readonly { name: string }[], isScoped: boolean): ChatScreenSentence {
  const { title } = reportTitle(projects, isScoped);
  const whole = !isScoped && projects.length !== 1;
  const report = whole ? 'The report for every project' : `The ${title} report`;
  const carrying = whole ? 'any project' : projects.length === 1 ? title : `any of ${title}`;

  return {
    lead: `${report}, as it stands when each post goes out, covering the time since the last one. Rooms come from the `,
    tail: `; a room carrying ${carrying} is listed here.`,
  };
}

/** What the dialog says when no room carries a project in scope. */
export const NO_ROOMS: ChatScreenSentence = {
  lead: 'No room carries a project in this report yet. Rooms are set up on the ',
  tail: ', where each is given the projects it carries.',
};

/** The sentence a post-now answer is shown as. */
export function postedSentence(answer: { queued: boolean; reason?: string }): string {
  if (answer.queued) return 'Queued';
  return answer.reason && answer.reason !== '' ? answer.reason : 'Nothing was queued.';
}
