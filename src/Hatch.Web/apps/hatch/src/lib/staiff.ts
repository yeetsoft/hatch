/* What the Chief of Staiff's page says, and in what order.

   Everything decidable lives here rather than in the components, as goose.ts
   does: the words for the part's state, why a pass was made, how it ended, what
   it cost, what it did, how a notebook changed between the start of a pass and
   its end, and how a quiet stretch reads. Each is a pure function, pinned in
   staiff.test.ts.

   "Staiff" is spelled so on purpose, everywhere. */

import { whySentence } from './attention';
import { agoWords } from './goose';
import { NO_PASSES, PASSES_TOO_OLD } from './runners';
import { toInputs } from './schedule';
import { message } from './errors';
import type {
  Part,
  PartAction,
  PartActionCounts,
  PartLevel,
  PartLook,
  PartPassDetail,
  PartPassRow,
  PartProposal,
  PartProposalPress,
  PartThread,
  PartThreadPatchRequest,
  PartWriteRequest,
  WaitingItem,
  WaitWeek,
} from '../types';

const count = (n: number, noun: string): string => `${n} ${noun}${n === 1 ? '' : 's'}`;

/** Says what the part is: shown alone while it is off, and under the state while it is on. */
export const staiffWhatItIsWords = (): string =>
  "The Chief of Staiff is the board's own part. It reads the board, keeps a notebook of what it is watching, and says what it sees and what it would propose. It does not act on anything yet.";

/** Said where the part would be, to a caller who reaches only some of the projects. */
export const staiffCoversWholeBoardWords = (): string =>
  'The Chief of Staiff covers the whole board, so it is shown only to a caller who reaches all of it.';

/**
 * What the part's own line says about whether its runner takes passes: the
 * runner-page sentence where it has not said at all, `no passes: <why>` where
 * it has said it cannot and why, and nothing where it takes them, is away, or
 * cannot with no reason given - the same silence `sessionPassesLine` in
 * `lib/runners.ts` keeps for a cannot with nothing to say.
 */
export function runnerPassesLine(part: Pick<Part, 'runnerTakes'>): string | null {
  const takes = part.runnerTakes;
  if (!takes) return null;
  if (takes.state === 'too-old') return PASSES_TOO_OLD;
  if (takes.state !== 'cannot') return null;
  return takes.why ? `${NO_PASSES}: ${takes.why}` : null;
}

/** The state at the top of the page. `danger` draws it in the danger colour. */
export interface StaiffTop {
  /** `On`, `Off` or `Stopped`. */
  headline: string;
  /** Short lines under it: the runner, the last pass, the last look. Empty while the part is off. */
  lines: string[];
  danger: boolean;
  /** A stopped part's reason, as the board said it. */
  why: string | null;
}

/**
 * The top of the page. `null` until the server has answered, or from one that
 * predates the part's state, so nothing is claimed about a part nobody has asked after.
 * A part with no runner named is off, and says only what the part is.
 */
export function staiffTop(part: Part | null | undefined, now: Date): StaiffTop | null {
  const state = part?.state;
  if (!part || !state) return null;
  if (!state.on) return { headline: 'Off', lines: [], danger: false, why: null };

  const lines: string[] = [];
  // A part whose key is gone has no name to give: say nothing of the runner rather than that none is named.
  if (part.runner) {
    lines.push(`Runner ${part.runner}`);
    const passesLine = runnerPassesLine(part);
    if (passesLine) lines.push(passesLine);
  }
  lines.push(state.lastPassAt === null ? 'No pass yet' : `Last pass ${agoWords(state.lastPassAt, now)}`);
  lines.push(state.lastLookAt === null ? 'No look yet' : `Last look ${agoWords(state.lastLookAt, now)}`);

  if (state.stopped) {
    const why = whySentence(state.why);
    return { headline: 'Stopped', lines, danger: true, why: why === '' ? null : why };
  }
  return { headline: 'On', lines, danger: false, why: null };
}

/** What woke a pass: its reasons, one after another. */
export function wakeWords(row: Pick<PartPassRow, 'wokeBy'>): string {
  const sentences = row.wokeBy.map((w) => w.sentence.trim()).filter((s) => s !== '');
  return sentences.length === 0 ? 'No reason was kept' : sentences.join('; ');
}

/** How a pass ended: `Done`, `Refused: why`, or that it is still open. */
export function outcomeWords(row: Pick<PartPassRow, 'outcome' | 'why' | 'stage'>): string {
  const why = row.why?.trim() ?? '';
  switch (row.outcome) {
    case null:
      return row.stage === 'look' ? 'Open, taking a closer look' : 'Open';
    case 'done':
      return 'Done';
    case 'refused':
      return why === '' ? 'Refused' : `Refused: ${why}`;
    case 'failed':
      return why === '' ? 'Failed' : `Failed: ${why}`;
    case 'lost':
      return why === '' ? 'Lost' : `Lost: ${why}`;
    default:
      return why === '' ? row.outcome : `${row.outcome}: ${why}`;
  }
}

/** Whole dollars and cents, or four places under a cent, so a cheap glance is not shown as nothing. */
export function dollarWords(cost: number): string {
  if (!Number.isFinite(cost) || cost <= 0) return '$0.00';
  return cost < 0.01 ? `$${cost.toFixed(4)}` : `$${cost.toFixed(2)}`;
}

/** What a pass cost, the glance and the closer look together. */
export const passCost = (row: Pick<PartPassRow, 'glanceCost' | 'lookCost'>): number =>
  (row.glanceCost || 0) + (row.lookCost || 0);

/** `$0.0042`, or `no cost` where nothing was spent. */
export function costWords(row: Pick<PartPassRow, 'glanceCost' | 'lookCost' | 'glanceTokens' | 'lookTokens'>): string {
  const cost = passCost(row);
  const tokens = (row.glanceTokens || 0) + (row.lookTokens || 0);
  if (cost <= 0 && tokens <= 0) return 'no cost';
  return `${dollarWords(cost)}, ${count(tokens, 'token')}`;
}

/** One line on what a pass did, said from the row alone: the lists carry no texts. */
export function didWords(row: Pick<PartPassRow, 'outcome' | 'stage'>): string {
  if (row.outcome === null) return row.stage === 'look' ? 'Glanced, now reading tickets closer' : 'Glancing at the board';
  if (row.outcome === 'done') return row.stage === 'look' ? 'Glanced, then read tickets closer' : 'Glanced at the board';
  return row.stage === 'look' ? 'Glanced, then asked to read closer' : 'Glanced at the board';
}

/** The pieces of a pass's row, each a short phrase the component lays out. */
export interface PassRowWords {
  when: string;
  woke: string;
  outcome: string;
  cost: string;
  did: string;
}

export function passRowWords(row: PartPassRow, now: Date): PassRowWords {
  return {
    when: agoWords(row.createdAt, now),
    woke: wakeWords(row),
    outcome: outcomeWords(row),
    cost: costWords(row),
    did: didWords(row),
  };
}

/** One quiet stretch: the looks that made no pass. */
export const quietWords = (look: Pick<PartLook, 'looks'>): string =>
  `Looked ${count(look.looks, 'time')}, nothing changed`;

/** An entry of the passes' list: a pass, or a quiet stretch standing between two. */
export type TimelineEntry =
  | { kind: 'pass'; at: string; pass: PartPassRow }
  | { kind: 'look'; at: string; look: PartLook };

/**
 * The passes and the quiet stretches in time order, newest first. A pass is
 * placed by when it was made, a stretch by when its last look was.
 */
export function timeline(passes: PartPassRow[], looks: PartLook[]): TimelineEntry[] {
  const entries: TimelineEntry[] = [
    ...passes.map((pass): TimelineEntry => ({ kind: 'pass', at: pass.createdAt, pass })),
    ...looks.map((look): TimelineEntry => ({ kind: 'look', at: look.lastAt, look })),
  ];
  const id = (e: TimelineEntry): number => (e.kind === 'pass' ? e.pass.id : e.look.id);
  return entries.sort((a, b) => Date.parse(b.at) - Date.parse(a.at) || (a.kind === b.kind ? id(b) - id(a) : a.kind === 'pass' ? -1 : 1));
}

// ---- What waits on a person ----

/** How many of what waits on the caller the page lists. */
export const WAITING_SHOWN = 5;

export const noWaitingWords = (): string => 'Nothing waits on you.';

/** The first five of the list, in the order the server gave. */
export const waitingShown = (items: WaitingItem[]): WaitingItem[] => items.slice(0, WAITING_SHOWN);

/** What an item holds and frees: `Holds 4 tickets, frees 2`. */
export const holdsWords = (item: Pick<WaitingItem, 'holds' | 'frees'>): string =>
  `Holds ${count(item.holds, 'ticket')}, frees ${item.frees}`;

// ---- The notebook ----

export const noNotebookWords = (): string => 'The notebook is empty. The Chief of Staiff is watching nothing.';
export const noPassesWords = (): string => 'The Chief of Staiff has made no pass yet.';
export const notebookNotKeptWords = (): string => 'The notebook was not kept.';

/** What a thread is about: its ticket, or the free-standing thing. */
export const threadSubject = (t: Pick<PartThread, 'ticket' | 'thing'>): string => t.ticket ?? t.thing ?? 'A thing with no name';

/** `Looks again in 12 minutes`, or that it is due. */
export function lookAtWords(at: string, now: Date): string {
  const when = Date.parse(at);
  if (Number.isNaN(when)) return 'Looks again at no time kept';
  const minutes = Math.ceil((when - now.getTime()) / 60_000);
  if (minutes <= 0) return 'Due to look again now';
  if (minutes < 60) return `Looks again in ${count(minutes, 'minute')}`;
  const hours = Math.floor(minutes / 60);
  if (hours < 24) return `Looks again in ${count(hours, 'hour')}`;
  return `Looks again in ${count(Math.floor(hours / 24), 'day')}`;
}

/** `Corrected by Ada` where a person changed what a thread says, else null. */
export const correctedWords = (t: Pick<PartThread, 'correctedBy'>): string | null =>
  t.correctedBy ? `Corrected by ${t.correctedBy}` : null;

/** One thread of a notebook as a pass kept it. */
export interface NoteThread {
  id: number;
  subject: string;
  watching: string;
  expects: string;
  lookAt: string;
  corrected: boolean;
}

const str = (v: unknown): string => (typeof v === 'string' ? v : v == null ? '' : String(v));

/**
 * A notebook kept on a pass, read from its JSON. `null` where it was never kept:
 * empty, malformed, or not a list of threads each with an id.
 */
export function parseNotebook(json: string | null | undefined): NoteThread[] | null {
  if (json == null || json.trim() === '') return null;
  try {
    const value: unknown = JSON.parse(json);
    if (!Array.isArray(value)) return null;
    const threads: NoteThread[] = [];
    for (const item of value) {
      if (item === null || typeof item !== 'object') return null;
      const o = item as Record<string, unknown>;
      if (typeof o.id !== 'number') return null;
      threads.push({
        id: o.id,
        subject: str(o.subject),
        watching: str(o.watching),
        expects: str(o.expects),
        lookAt: str(o.lookAt),
        corrected: o.corrected === true,
      });
    }
    return threads;
  } catch {
    return null;
  }
}

/** How a thread stands between the start and the end of a pass. */
export type NoteChange = 'new' | 'changed' | 'gone' | 'same';

export interface NoteDiffRow {
  change: NoteChange;
  thread: NoteThread;
  /** What it said before, for a `changed` one. */
  before: NoteThread | null;
}

const sameThread = (a: NoteThread, b: NoteThread): boolean =>
  a.subject === b.subject &&
  a.watching === b.watching &&
  a.expects === b.expects &&
  a.lookAt === b.lookAt &&
  a.corrected === b.corrected;

/**
 * The notebook after a pass, each thread marked new, changed or the same, and
 * after them those that are gone. Threads are matched between the two by `id`.
 * `null` when either side was not kept, which the page says in
 * `notebookNotKeptWords`.
 */
export function notebookDiff(beforeJson: string | null | undefined, afterJson: string | null | undefined): NoteDiffRow[] | null {
  const before = parseNotebook(beforeJson);
  const after = parseNotebook(afterJson);
  if (before === null || after === null) return null;

  const was = new Map(before.map((t) => [t.id, t]));
  const rows: NoteDiffRow[] = after.map((thread) => {
    const old = was.get(thread.id);
    if (!old) return { change: 'new', thread, before: null };
    return sameThread(old, thread) ? { change: 'same', thread, before: null } : { change: 'changed', thread, before: old };
  });

  const now = new Set(after.map((t) => t.id));
  for (const thread of before) if (!now.has(thread.id)) rows.push({ change: 'gone', thread, before: null });
  return rows;
}

/** What a mark says: the word drawn beside a changed thread. */
export const changeWords = (c: NoteChange): string => (c === 'same' ? '' : c);

// ---- What a pass said and did ----

/** One thing the part said: its words, and the ticket it is about. */
export interface SaidLine {
  text: string;
  ticket: string | null;
}

/** One thing the part proposed. */
export interface ProposedLine {
  kind: string;
  ticket: string;
  reason: string;
}

/** A stored JSON list read, or `null` where it is not one: the page then draws the raw string as text. */
function parseList(json: string | null | undefined): unknown[] | null {
  if (json == null || json.trim() === '') return null;
  try {
    const value: unknown = JSON.parse(json);
    return Array.isArray(value) ? value : null;
  } catch {
    return null;
  }
}

/** What it said, or `null` where the stored text is not a list of sayings. */
export function parseSay(json: string | null | undefined): SaidLine[] | null {
  const list = parseList(json);
  if (list === null) return null;
  const lines: SaidLine[] = [];
  for (const item of list) {
    if (item === null || typeof item !== 'object') return null;
    const o = item as Record<string, unknown>;
    if (typeof o.text !== 'string') return null;
    lines.push({ text: o.text, ticket: typeof o.ticket === 'string' && o.ticket !== '' ? o.ticket : null });
  }
  return lines;
}

/** What it proposed, or `null` where the stored text is not a list of proposals. */
export function parseProposals(json: string | null | undefined): ProposedLine[] | null {
  const list = parseList(json);
  if (list === null) return null;
  const lines: ProposedLine[] = [];
  for (const item of list) {
    if (item === null || typeof item !== 'object') return null;
    const o = item as Record<string, unknown>;
    lines.push({ kind: str(o.kind), ticket: str(o.ticket), reason: str(o.reason) });
  }
  return lines;
}

/** The tickets it asked to read, or `null` where the stored text is not a list of keys. */
export function parseRead(json: string | null | undefined): string[] | null {
  const list = parseList(json);
  if (list === null || list.some((k) => typeof k !== 'string')) return null;
  return list as string[];
}

/** The line that opens a pass's body about what it did: how many it said, proposed and read. */
export function didDetailWords(d: Pick<PartPassDetail, 'say' | 'proposals' | 'read'>): string {
  const blank = (json: string | null | undefined): boolean => json == null || json.trim() === '';
  const say = parseSay(d.say);
  const proposals = parseProposals(d.proposals);
  const read = parseRead(d.read);
  const parts: string[] = [];
  parts.push(blank(d.say) ? 'said nothing' : say === null ? 'said something' : say.length === 0 ? 'said nothing' : `said ${count(say.length, 'thing')}`);
  parts.push(
    blank(d.proposals)
      ? 'proposed nothing'
      : proposals === null
        ? 'proposed something'
        : proposals.length === 0
          ? 'proposed nothing'
          : `proposed ${count(proposals.length, 'thing')}`,
  );
  if (read !== null && read.length > 0) parts.push(`read ${count(read.length, 'ticket')} in full`);
  const line = parts.join(', ');
  return line.charAt(0).toUpperCase() + line.slice(1);
}

/** Said where the caller reads a pass that has not been read yet. */
export const readingPassWords = (): string => 'Reading the pass.';

/** Whether this caller may read the part: the page makes no calls otherwise. Read as `/goose`'s runs are. */
export { runsCoverWholeBoard as staiffCoversWholeBoard } from './goose';

// ---- What a person changes ----

/** A thread as its editor holds it: text, and the look-again time as a `datetime-local` value. */
export interface ThreadDraft {
  watching: string;
  expects: string;
  lookAt: string;
}

/** The value a `datetime-local` input shows for a stored moment, in the reader's zone; empty where there is none. */
export function lookAtInput(at: string): string {
  const { date, time } = toInputs(at);
  return date !== '' && time !== '' ? `${date}T${time}` : '';
}

/** The editor's starting point: what the thread says now. */
export const threadDraft = (t: Pick<PartThread, 'watching' | 'expects' | 'lookAt'>): ThreadDraft => ({
  watching: t.watching,
  expects: t.expects,
  lookAt: lookAtInput(t.lookAt),
});

/** Whether the draft's look-again time is a moment at all. An empty one is not, and Save waits. */
export const threadSaveable = (draft: ThreadDraft): boolean =>
  draft.lookAt !== '' && !Number.isNaN(new Date(draft.lookAt).getTime());

/**
 * What a Save sends: the fields that changed and no others, so a look-again
 * time left alone is not sent, since one already due would be refused. `null`
 * where nothing changed, and then no call is made.
 */
export function threadPatch(
  t: Pick<PartThread, 'watching' | 'expects' | 'lookAt'>,
  draft: ThreadDraft,
): PartThreadPatchRequest | null {
  const patch: PartThreadPatchRequest = {};
  if (draft.watching.trim() !== t.watching.trim()) patch.watching = draft.watching;
  if (draft.expects.trim() !== t.expects.trim()) patch.expects = draft.expects;
  if (draft.lookAt !== lookAtInput(t.lookAt) && threadSaveable(draft)) patch.lookAt = new Date(draft.lookAt).toISOString();
  return Object.keys(patch).length === 0 ? null : patch;
}

/** The settings form as typed: every field text, so an empty box is told from a zero. */
export interface SettingsDraft {
  runner: string;
  glanceModel: string;
  lookModel: string;
  gapMinutes: string;
  passesPerDay: string;
}

/** What the form shows for the part as it stands. */
export const settingsDraft = (part: Part): SettingsDraft => ({
  runner: part.runner ?? '',
  glanceModel: part.glanceModel ?? '',
  lookModel: part.lookModel ?? '',
  gapMinutes: String(part.gapMinutes),
  passesPerDay: String(part.passesPerDay),
});

const textOrNull = (text: string): string | null => (text.trim() === '' ? null : text.trim());
const numberOrNull = (text: string): number | null => (text.trim() === '' ? null : Number(text));

/** What a Save sends: empty text or number is `null`, which the server reads as none, or its default. */
export const settingsRequest = (draft: SettingsDraft): PartWriteRequest => ({
  runner: textOrNull(draft.runner),
  glanceModel: textOrNull(draft.glanceModel),
  lookModel: textOrNull(draft.lookModel),
  gapMinutes: numberOrNull(draft.gapMinutes),
  passesPerDay: numberOrNull(draft.passesPerDay),
});

/** Whether the form differs from the part as it stands. */
export const settingsChanged = (part: Part, draft: SettingsDraft): boolean => {
  const was = settingsDraft(part);
  return (Object.keys(was) as (keyof SettingsDraft)[]).some((k) => was[k].trim() !== draft[k].trim());
};

/** What is wrong with a number box before it is sent, where the server could only say "bad request". */
export function settingsProblem(draft: SettingsDraft): string | null {
  const whole = (text: string): boolean => text.trim() === '' || Number.isInteger(Number(text));
  if (!whole(draft.gapMinutes)) return 'The shortest gap is a whole number of minutes.';
  if (!whole(draft.passesPerDay)) return 'The most passes in a day is a whole number.';
  return null;
}

/** One choice of the runner list. An empty `value` is no runner, which switches the part off. */
export interface RunnerChoice {
  value: string;
  label: string;
}

/**
 * No runner, then the live runners by name, then the part's own where it is not
 * among them, so a save never switches the part off by accident.
 */
export function runnerChoices(runners: { name: string }[], current: string | null): RunnerChoice[] {
  const names = runners.map((r) => r.name);
  if (current && !names.includes(current)) names.push(current);
  return [{ value: '', label: 'No runner' }, ...names.map((value) => ({ value, label: value }))];
}

/** The settings as text, for a caller who may not change them. */
export function settingsLines(part: Part): string[] {
  return [
    // A part that is on with no name to give has a key that is gone, which is not the same as none named.
    `Runner: ${part.runner ?? (part.state?.on ? 'a key that is gone' : 'none, so the part is off')}`,
    `Glance model: ${part.glanceModel ?? 'not set'}`,
    `Look model: ${part.lookModel ?? 'not set'}`,
    `Shortest gap: ${count(part.gapMinutes, 'minute')}`,
    `Most passes in a day: ${part.passesPerDay}`,
  ];
}

/** Said under the runner box: ending the pass is what a change does, and a person should know first. */
export const runnerChangeWords = (): string => 'Changing the runner ends an open pass as lost.';

/** `Ada asked for a look 2 minutes ago` while a person's ask waits for the part's next look, else null. */
export function askedWords(part: Pick<Part, 'askedAt' | 'askedBy'>, now: Date): string | null {
  if (!part.askedAt) return null;
  return `${part.askedBy ?? 'Someone'} asked for a look ${agoWords(part.askedAt, now)}`;
}

/** What deleting a thread asks first: there is no undo button. */
export const deleteThreadQuestion = (t: Pick<PartThread, 'ticket' | 'thing'>): string =>
  `Delete the thread on ${threadSubject(t)}? The part will not open it again for a while.`;

// ---- Hours waited, week by week ----

export const weeksHeadingWords = (): string => 'Hours waited, week by week';

export const weeksWhatTheyAreWords = (): string =>
  'For the tickets finished in each week, the hours they had waited on a person. Weeks start Monday 00:00 UTC.';

const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];

/** The day a week began, "5 Jan": read in UTC, where the week is cut, not on the reader's own day. */
export function weekWords(from: string): string {
  const day = new Date(from);
  return `${day.getUTCDate()} ${MONTHS[day.getUTCMonth()]}`;
}

/** Hours to one place, "41.5 h", and none where there is nothing to say after the point: "0 h". */
export const waitedHoursWords = (hours: number): string => `${Math.round(hours * 10) / 10} h`;

export const shareWords = (share: number): string => `${Math.round(share * 100)}%`;

/** How long a week's bar is, as a percentage of the longest of them. */
export function barPercent(week: Pick<WaitWeek, 'personHours'>, weeks: Pick<WaitWeek, 'personHours'>[]): number {
  const most = Math.max(0, ...weeks.map((w) => w.personHours));
  return most === 0 ? 0 : (week.personHours / most) * 100;
}

/**
 * The tickets on the waiting list and the hours they have waited so far. An item
 * with no ticket is left out; one done in a single sitting counts each of its
 * tickets.
 */
export function openWaits(items: WaitingItem[], now: Date): { tickets: number; hours: number } {
  const since = items
    .filter((item) => item.key !== null)
    .flatMap((item) => (item.tickets ? item.tickets.map((t) => t.since ?? item.since) : [item.since]));
  const ms = since.reduce((sum, at) => sum + Math.max(0, now.getTime() - Date.parse(at)), 0);

  return { tickets: since.length, hours: ms / 3_600_000 };
}

/** What the chart leaves out: the tickets still waiting. */
export function openWaitsWords(items: WaitingItem[], now: Date): string {
  const { tickets, hours } = openWaits(items, now);
  if (tickets === 0) return 'No ticket is on the waiting list now.';

  const whose = tickets === 1 ? '1 ticket on the waiting list is' : `${tickets} tickets on the waiting list are`;
  const theyAre = tickets === 1 ? 'It is' : 'They are';
  return `${whose} still waiting, ${waitedHoursWords(hours)} so far. ${theyAre} not in the chart.`;
}

// ---- What it may do: levels, proposals and their results ----

/** The four levels, least to most. */
export const PART_LEVELS: PartLevel[] = ['say', 'propose', 'do-and-report', 'do'];

/** What a level lets the part do, as a sentence. */
export function levelWords(level: string): string {
  switch (level) {
    case 'say':
      return 'Only says what it sees. It proposes nothing.';
    case 'propose':
      return 'Proposes it and waits for a person to press.';
    case 'do-and-report':
      return 'Does it alone and says so, where a person can undo it.';
    case 'do':
      return 'Does it alone, where a person can undo it.';
    default:
      return level;
  }
}

/** The last 30 days of one kind, as the server counted them: `Pressed 3, refused 1, ran out 0, done alone 2, undone 0`. */
export const countsWords = (c: PartActionCounts): string =>
  `Pressed ${c.pressed}, refused ${c.refused}, ran out ${c.ranOut}, done alone ${c.doneAlone}, undone ${c.undone}`;

/** Who set a level and when, or that none has been set and what it reads as. */
export const levelSetWords = (a: Pick<PartAction, 'setBy' | 'setAt' | 'level'>, now: Date): string =>
  a.setBy && a.setAt ? `Set by ${a.setBy} ${agoWords(a.setAt, now)}` : `Not set, so it reads ${a.level}`;

/**
 * The levels an admin may choose for a kind. A kind with no undo is offered nothing above `propose`: the server
 * refuses it too. The level it stands at is always in the list, so the control never shows a level it is not at.
 */
export function levelChoices(action: Pick<PartAction, 'undoable' | 'level'>): PartLevel[] {
  const choices = PART_LEVELS.filter((l) => action.undoable || (l !== 'do-and-report' && l !== 'do'));
  return choices.includes(action.level) ? choices : [...choices, action.level];
}

/** Why a kind offers nothing above `propose`, or null where it has an undo. */
export const noUndoWords = (action: Pick<PartAction, 'undoable' | 'words'>): string | null =>
  action.undoable ? null : `${action.words} has no undo, so it stays at propose or below.`;

/** When an open proposal runs out: `Runs out in 2 days`, or that it has. */
export function expiresWords(at: string | null, now: Date): string {
  if (at === null) return 'Does not run out';
  const when = Date.parse(at);
  if (Number.isNaN(when)) return 'Runs out at no time kept';
  const minutes = Math.ceil((when - now.getTime()) / 60_000);
  if (minutes <= 0) return 'Has run out';
  if (minutes < 60) return `Runs out in ${count(minutes, 'minute')}`;
  const hours = Math.floor(minutes / 60);
  if (hours < 24) return `Runs out in ${count(hours, 'hour')}`;
  return `Runs out in ${count(Math.floor(hours / 24), 'day')}`;
}

export const noKindsWords = (): string => 'The part has no kind of action yet.';
export const noProposalsWords = (): string => 'No proposal waits for a press.';
export const noDoneAloneWords = (): string => 'The part did nothing alone in the last 30 days.';

/** How a proposal reads once it has left `open`. */
export function endedWords(p: Pick<PartProposal, 'state' | 'endedBy' | 'endedWhy'>): string {
  const by = p.endedBy ? ` by ${p.endedBy}` : '';
  switch (p.state) {
    case 'pressed':
      return `Done${by}.`;
    case 'declined':
      return `Said no${by}.`;
    case 'undone':
      return `Put back${by}.`;
    case 'expired':
      return p.endedWhy ?? 'It ran out.';
    case 'stale':
      return p.endedWhy ?? 'The ticket changed, so this no longer applies.';
    case 'done-alone':
      return `Done by the part${p.endedWhy ? `. ${p.endedWhy}` : ''}.`;
    default:
      return p.state;
  }
}

/** A refused press or undo, read: the sentence to show on the row, and the proposal as the server now holds it. */
export interface PressRefusal {
  sentence: string;
  /** The proposal as the server answered it, or null where the error carried none. */
  proposal: PartProposal | null;
}

const isPress = (body: unknown): body is PartProposalPress =>
  typeof body === 'object' &&
  body !== null &&
  typeof (body as { proposal?: unknown }).proposal === 'object' &&
  (body as { proposal: unknown }).proposal !== null &&
  typeof (body as { proposal: { state?: unknown } }).proposal.state === 'string';

/**
 * What a refused press says. A `403` or `409` answers `{ done, why, proposal }`, but the error's own message is
 * only a status line: the sentence is in the body. Where the body is not that shape (a `404`, a failed network)
 * the error's message stands and the proposal is unknown.
 */
export function pressRefusal(err: unknown): PressRefusal {
  const body = typeof err === 'object' && err !== null ? (err as { body?: unknown }).body : undefined;
  if (isPress(body)) {
    const why = typeof body.why === 'string' && body.why.trim() !== '' ? body.why : null;
    return { sentence: why ?? message(err), proposal: body.proposal };
  }
  return { sentence: message(err), proposal: null };
}

/** Whether a refusal ended the row: only where the server says the proposal has left the state the row was in. */
export const refusalEnded = (r: PressRefusal, from: 'open' | 'done-alone'): boolean =>
  r.proposal !== null && r.proposal.state !== from;

/** What a pass dropped, one line each, from the pass's `why`; empty where the `why` is not a dropped list. */
export function droppedLines(why: string | null | undefined): string[] {
  const prefix = 'dropped: ';
  if (!why || !why.startsWith(prefix)) return [];
  return why
    .slice(prefix.length)
    .split('; ')
    .map((l) => l.trim())
    .filter((l) => l !== '');
}
