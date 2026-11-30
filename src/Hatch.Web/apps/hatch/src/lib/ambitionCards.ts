/* What a report card says, apart from the component that draws it. Nothing here
   touches React or the DOM, and nothing here asks the server: a card is drawn
   from the row the report already read. */

import { SEGMENTS } from '../components/AmbitionHeader';
import { epicChip, epicStand } from './ambitionEpics';
import { isComplete, shortRange } from './ambitionForecast';
import { dayOf, dayWords, finishedWords, holdsVerb } from './ambitionLanes';
import { spentWords } from './budget';
import type { Reader } from './reportSettings';
import type {
  AmbitionCapabilityCounts,
  AmbitionProgressCapability,
  AmbitionProgressEpic,
  AmbitionReportRow,
  CapabilityState,
  Status,
} from '../types';

type Segment = (typeof SEGMENTS)[number];

/** Each state's capability-bar class: the dot is the colour the bar gives it. */
const CLASS_OF: Record<CapabilityState, Segment['cls']> = {
  delivered: 'holds',
  'in-progress': 'in-flight',
  waiting: 'waiting',
  'not-started': 'not-started',
};

const segment = (state: CapabilityState): Segment => SEGMENTS.find((s) => s.cls === CLASS_OF[state]) as Segment;

const capital = (words: string): string => words.charAt(0).toUpperCase() + words.slice(1);

/** What a dot's state is called to a reader, from the bar's own words: the
    client's "Delivered", "In progress", "Waiting on a decision", "Not started",
    or the board's "Holds", "In flight", "Waiting on a person", "Not started". */
export function stateWords(state: CapabilityState, reader: Reader): string {
  const s = segment(state);

  if (reader === 'client') return capital(s.client);

  return capital(s.cls === 'holds' ? holdsVerb(1, reader) : s.label);
}

/** The words after a full stop: not stopped twice where they end in one. */
const sentence = (words: string): string => (/[.!?…]$/.test(words) ? words : `${words}.`);

/** A capability's written name, or null where the read stands the start of the
    statement in for one: it is the whole statement, or it is the statement's
    start cut with an ellipsis. */
export function writtenName(capability: Pick<AmbitionProgressCapability, 'shortName' | 'statement'>): string | null {
  const name = capability.shortName.trim();
  const statement = capability.statement.trim();

  if (name === '' || name === statement) return null;
  if (name.endsWith('…') && statement.startsWith(name.slice(0, -1).trimEnd())) return null;

  return name;
}

/** One numbered dot of a card. */
export interface CapabilityDot {
  id: number;
  /** The number inside it: the capability's position. */
  number: number;
  /** The capability bar's class for its colour: `holds`, `in-flight`, `waiting` or `not-started`. */
  tone: Segment['cls'];
  state: CapabilityState;
  /** The state, in the reader's words. */
  stateWords: string;
  /** The written name, or null. */
  name: string | null;
  statement: string;
  /** The tooltip's heading: the name, or the statement where there is none. */
  heading: string;
  /** What the tooltip says under the heading: the statement under a name, then the state. */
  body: string[];
  /** The dot's accessible name, the same words as its tooltip. */
  label: string;
}

/** A card's dots, one for each capability, in position order. */
export function capabilityDots(row: AmbitionReportRow, reader: Reader): CapabilityDot[] {
  return [...row.progress.capabilities]
    .sort((a, b) => a.position - b.position)
    .map((capability) => {
      const name = writtenName(capability);
      const words = stateWords(capability.state, reader);
      const statement = capability.statement.trim();

      return {
        id: capability.id,
        number: capability.position,
        tone: CLASS_OF[capability.state],
        state: capability.state,
        stateWords: words,
        name,
        statement,
        heading: name ?? statement,
        body: name === null ? [words] : [statement, words],
        label: [`Capability ${capability.position}.`, ...(name === null ? [] : [sentence(name)]), sentence(statement), sentence(words)]
          .join(' '),
      };
    });
}

/**
 * "7 of 9: 7 delivered · 1 in progress · 1 waiting on a decision". A state that
 * counts none is left out. The board's words agree with the number: "1 holds",
 * "7 hold". With no capability at all it says so.
 */
export function countLine(counts: AmbitionCapabilityCounts, reader: Reader): string {
  if (counts.total === 0) return 'No capabilities yet';

  const parts = SEGMENTS.flatMap((s) => {
    const n = s.count(counts);
    if (n === 0) return [];

    const word = s.cls === 'holds' ? holdsVerb(n, reader) : reader === 'client' ? s.client : s.label;

    return [`${n} ${word}`];
  });

  return `${counts.holds} of ${counts.total}: ${parts.join(' · ')}`;
}

/** Where the ambition stands on its finish: "Complete", the day it finished, the
    likely range, or that it is too early to say. */
export function likelyDone(row: AmbitionReportRow, now: Date, offsetMinutes: number): string {
  if (isComplete(row)) return 'Complete';

  const finished = finishedWords(row, now, offsetMinutes);
  if (finished !== null) return finished;

  const { likely } = row.progress.now;

  return likely === null ? 'Too early to say' : shortRange(likely, now, offsetMinutes);
}

/** How many capabilities were delivered in the period: "+3 delivered", the
    board's "+3 hold", or "No change". */
export function sinceStart(row: AmbitionReportRow, reader: Reader): string {
  const n = row.progress.period.delivered.length;

  return n === 0 ? 'No change' : `+${n} ${holdsVerb(n, reader)}`;
}

/** The day the ambition started, "3 Nov", or that none is recorded. */
export function startedWords(row: AmbitionReportRow, now: Date, offsetMinutes: number): string {
  const { startedAt } = row.progress;
  if (startedAt === null) return 'Not recorded';

  return dayWords(dayOf(Date.parse(startedAt), offsetMinutes), dayOf(now.getTime(), offsetMinutes));
}

/** The card's third fact: when it started for a client, what it has cost the
    team. The label and the words go together. */
export function lastFact(
  row: AmbitionReportRow,
  reader: Reader,
  now: Date,
  offsetMinutes: number,
): { label: string; words: string } {
  return reader === 'client'
    ? { label: 'Started', words: startedWords(row, now, offsetMinutes) }
    : { label: 'Spent', words: spentWords(row.budget) };
}

/** The reason its scope moved, as one sentence; null where it did not. */
export function reasonLine(row: AmbitionReportRow): string | null {
  const reason = row.reason?.trim();

  return reason ? sentence(reason) : null;
}

/** An open epic's chip in the Now list. */
export interface NowChip {
  words: string;
  waiting: boolean;
}

/**
 * The chip beside an open epic: the chart's own. The client's words need the
 * board's columns to tell building from up next, so without them an epic that is
 * not waiting has no chip rather than a wrong one. The team's is the column's
 * own name and needs none.
 */
export function nowChip(epic: AmbitionProgressEpic, statuses: readonly Status[], reader: Reader): NowChip | null {
  const stand = epicStand(epic, statuses);
  if (stand !== 'waiting' && reader === 'client' && statuses.length === 0) return null;

  return { words: epicChip(epic, stand, reader), waiting: stand === 'waiting' };
}
