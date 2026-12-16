/**
 * The words the merge trains dialog says, and nothing else.
 *
 * The board works out each train's lamp, order, sentence and driver on the server (`GET /api/trains`).
 * Nothing here recomputes one: these are the small turns of phrase that put a number, a build word or a
 * time into a sentence, and the two cuts the dialog draws - the lines, and the projects folded into the
 * foot row. A word this build does not know is drawn as it came.
 */
import { agoPhrase } from './claim';
import { actPhrase } from './queue';
import type { ProjectTrainAct, Train, TrainArrival, TrainDriver, TrainTrunk } from '../types';

/** The four lamps in the order the read gives them: the most pressing first. */
export const LAMPS = ['standing', 'waiting', 'moving', 'empty'] as const;
export type Lamp = (typeof LAMPS)[number];

/** How many lines stand under each lamp, for the chips at the top. Only a lamp that has a line is listed. */
export function lampCounts(trains: readonly Train[]): { lamp: Lamp; count: number; words: string }[] {
  return LAMPS.flatMap((lamp) => {
    const count = trains.filter((t) => t.lamp === lamp).length;
    return count === 0 ? [] : [{ lamp, count, words: `${count} ${lamp}` }];
  });
}

/** What the train button says while trains stand, after its own label: `1 train is standing`. */
export function standingWords(count: number): string {
  return count === 1 ? '1 train is standing' : `${count} trains are standing`;
}

/**
 * Brings one project's line into view and gives it focus: the dialog opened at that line. Looked up by the
 * `data-train` each line wears, so a project not drawn as a line - folded, or unknown - finds nothing and the
 * dialog is left as it opened. Scrolls first and focuses without scrolling again, so the two cannot disagree
 * about where the line is. Answers whether the line was there.
 */
export function arriveAtLine(root: Pick<ParentNode, 'querySelectorAll'> | null, project: string): boolean {
  const line = [...(root?.querySelectorAll<HTMLElement>('[data-train]') ?? [])].find((el) => el.dataset.train === project);
  if (!line) return false;

  line.scrollIntoView({ block: 'start' });
  line.focus({ preventScroll: true });
  return true;
}

/** The lamp as the one word the heading wears: `Standing`. */
export function lampWord(lamp: string): string {
  return lamp.charAt(0).toUpperCase() + lamp.slice(1);
}

/** A project is a line when something is approved or in review; the read's order is kept. */
export function lines(trains: readonly Train[]): Train[] {
  return trains.filter((t) => !isFolded(t));
}

/** The projects with neither approved nor in review, in the read's order. */
export function folded(trains: readonly Train[]): Train[] {
  return trains.filter(isFolded);
}

function isFolded(train: Train): boolean {
  return train.approvedCount === 0 && train.reviewCount === 0;
}

/** The projects no runner can drive, in the read's order. */
export function undrivable(trains: readonly Train[]): Train[] {
  return trains.filter((t) => t.driver.name === null);
}

/** How long ago, to the second under a minute - `3 seconds ago` - where `agoPhrase` says `just now` under ten. */
export function readAge(at: string | number | null | undefined, now: Date): string {
  const iso = typeof at === 'number' ? new Date(at).toISOString() : at;
  const when = iso ? Date.parse(iso) : Number.NaN;
  if (Number.isNaN(when)) return 'never';
  const seconds = Math.floor(Math.max(0, now.getTime() - when) / 1000);
  if (seconds < 60) return seconds === 1 ? '1 second ago' : `${seconds} seconds ago`;
  return agoPhrase(iso, now);
}

/** The line the dialog's head carries: how old the picture is, and how often it is made again. */
export function readLine(readAt: number, everySeconds: number, now: Date): string {
  return `Read ${readAge(readAt, now)}. Reads again every ${everySeconds} seconds while this is open.`;
}

/** What a read that failed says, with the picture it kept. */
export function failedLine(readAt: number, now: Date): string {
  return `The last read failed. This picture is from ${readAge(readAt, now)}.`;
}

/** The trunk's build as a word, and the badge tone it wears. */
export function buildWord(build: string): { words: string; tone: 'success' | 'danger' | 'primary' | 'muted' } {
  switch (build) {
    case 'passes':
      return { words: 'passing', tone: 'success' };
    case 'fails':
      return { words: 'failing', tone: 'danger' };
    case 'runs':
      return { words: 'running', tone: 'primary' };
    default:
      return { words: 'not known', tone: 'muted' };
  }
}

/** A trunk's last arrival: `OPS-3, merged by Britta 2 hours ago`. Where nobody is named the ticket simply arrived. */
export function arrivalWords(arrival: TrainArrival, now: Date): string {
  const how = arrival.mergedBy ? `merged by ${arrival.mergedBy}` : 'arrived';
  return `${how} ${readAge(arrival.at, now)}`;
}

/** The checks that fail on a trunk, as the one list `api, web`. */
export function failingWords(trunk: TrainTrunk): string {
  return trunk.failing.join(', ');
}

/** The driver's last act: `last acted 2 hours ago: merged OPS-3`; `has not acted` for none. */
export function actClause(act: ProjectTrainAct | null, now: Date): string {
  if (act === null) return 'has not acted';
  return `last acted ${readAge(act.at, now)}: ${actPhrase(act.act, act.issueKey)}`;
}

/** When the driver was last heard from: `heard from 20 seconds ago`. */
export function heardClause(driver: TrainDriver, now: Date): string {
  return driver.lastHeardAt === null ? 'not heard from yet' : `heard from ${readAge(driver.lastHeardAt, now)}`;
}

/** The driver's last words on the head ticket, as the line that introduces them. */
export function lastWordsLead(driver: TrainDriver, headKey: string | null, now: Date): string {
  const who = driver.name ?? 'The driver';
  const on = headKey ? ` on ${headKey}` : '';
  return `${who}'s last word${on}, ${readAge(driver.lastWords?.at, now)}:`;
}

/** The foot row's right side: who cannot be driven, or that every project has a driver. */
export function footWords(foldedTrains: readonly Train[], name: (key: string) => string): string {
  const stuck = undrivable(foldedTrains);
  if (stuck.length === 0) {
    return `${foldedTrains.length} project${foldedTrains.length === 1 ? '' : 's'}, each with a driver`;
  }
  return `No runner can drive ${stuck.map((t) => name(t.project)).join(', ')}`;
}
