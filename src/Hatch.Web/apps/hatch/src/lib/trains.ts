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
import type { FlowBandKind } from './queue';
import type {
  IssueCard,
  ProjectTrainAct,
  Train,
  TrainArrival,
  TrainAside,
  TrainChosen,
  TrainDriver,
  TrainRestart,
  TrainRow,
  TrainRunner,
  TrainTrunk,
  TrainWatch,
} from '../types';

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

/** A project is a line when something is approved, parked or in review; the read's order is kept. */
export function lines(trains: readonly Train[]): Train[] {
  return trains.filter((t) => !isFolded(t));
}

/** The projects with nothing approved, parked or in review, in the read's order. */
export function folded(trains: readonly Train[]): Train[] {
  return trains.filter(isFolded);
}

function isFolded(train: Train): boolean {
  return train.approvedCount === 0 && train.reviewCount === 0 && (train.parked?.length ?? 0) === 0;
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

/** The fourteen states of a ticket on a train or in review, each as the words its chip wears and the flow view's colour it borrows. */
export const STATE_CHIPS: Record<string, { words: string; kind: FlowBandKind }> = {
  ready: { words: 'Ready to merge', kind: 'clear' },
  'bringing-current': { words: 'Bringing current', kind: 'working' },
  'waiting-on-checks': { words: 'Waiting on checks', kind: 'working' },
  'in-line': { words: 'In line', kind: 'turn' },
  'held-person': { words: 'Held, needs you', kind: 'person' },
  'held-trunk': { words: 'Held for the trunk', kind: 'other' },
  'going-back': { words: 'Going back', kind: 'other' },
  rides: { words: 'Rides another ticket', kind: 'family' },
  boarding: { words: 'Boarding', kind: 'clear' },
  'needs-approval': { words: 'Needs approval', kind: 'person' },
  'being-fixed': { words: 'Being fixed', kind: 'working' },
  'pull-request-waiting': { words: 'Pull request waiting', kind: 'working' },
  blocked: { words: 'Blocked', kind: 'other' },
  parked: { words: 'Parked', kind: 'other' },
};

/** The chip a state wears. A state this build does not know is drawn as it came, in the quiet colour. */
export function stateChip(state: string): { words: string; kind: FlowBandKind } {
  return STATE_CHIPS[state] ?? { words: state, kind: 'other' };
}

/** The seven who-moves-it-next answers: the letter in the ring, and the words beside it where the read names none. */
export const MOVERS: Record<string, { letter: string; words: string }> = {
  driver: { letter: 'D', words: 'the driver' },
  forge: { letter: 'F', words: 'the forge' },
  runner: { letter: 'R', words: 'a runner' },
  turn: { letter: '#', words: 'its turn' },
  ticket: { letter: 'T', words: 'another ticket' },
  person: { letter: 'P', words: 'a person' },
  nobody: { letter: '!', words: 'nobody' },
};

/** A mover as the letter and words it is drawn with. The read's own words win; a kind this build does not know is drawn as it came. */
export function moverChip(mover: { kind: string; words: string }): { letter: string; words: string } {
  const known = MOVERS[mover.kind];
  return { letter: known?.letter ?? mover.kind.charAt(0).toUpperCase(), words: mover.words || known?.words || mover.kind };
}

/** `!!` for emergency, `!` for expedited, `-` for low, `~` for economy, `paused` for paused, null for normal - as `queueMarker` says it. */
export function priorityMark(priority: string): string | null {
  switch (priority) {
    case 'emergency':
      return '!!';
    case 'expedited':
      return '!';
    case 'low':
      return '-';
    case 'economy':
      return '~';
    case 'paused':
      return 'paused';
    default:
      return null;
  }
}

/** The word a priority label above a run of tickets carries. */
export function priorityLabel(priority: string): string {
  return priority.charAt(0).toUpperCase() + priority.slice(1);
}

/** The Approved section's heading: `1 ticket`, or `3 tickets, in the order they merge`. */
export function approvedHeading(count: number): string {
  return count === 1 ? '1 ticket' : `${count} tickets, in the order they merge`;
}

/** The Parked section's heading: a count, and no order, since a parked ticket is in no line. */
export function parkedHeading(count: number): string {
  return `${count} ticket${count === 1 ? '' : 's'}, not in the line`;
}

/** What stands over the tickets in review: a count, or for a project that lands on its trunk, why there is no train. */
export function reviewHeading(count: number, landsOnTrunk: boolean): string {
  const tickets = `${count} ticket${count === 1 ? '' : 's'} in review`;
  return landsOnTrunk
    ? `${tickets}: this project lands on its trunk, so it has no pull request, no approved column and no train`
    : tickets;
}

/** The sentence between Approved and In review: how a ticket boards the train here, one clause for each way the read names. */
export function gateWords(boards: readonly string[]): string {
  if (boards.length === 0) return 'No way of boarding the train is set for this project.';
  const clauses = boards.map((how) => {
    switch (how) {
      case 'person':
        return 'an owner or approver moves it';
      case 'pre-approved':
        return 'the board carries it where it is pre-approved';
      case 'check':
        return "the project's passing check approves it";
      default:
        return how;
    }
  });
  return `A ticket boards here when ${clauses.join(', or when ')}.`;
}

/** A row's tags that name something on the line: the head of the train, a fix for the trunk, a pre-approval. */
export function isHead(row: TrainRow): boolean {
  return row.tags.includes('head');
}

/** Whether a row hangs off the rail on a spur: it is held, and waits for someone or something. */
export function isSpur(row: TrainRow): boolean {
  return row.state === 'held-person' || row.state === 'held-trunk';
}

/** A length of time in the words a rule uses: `90 seconds`, `10 minutes`. Whole minutes from a minute up; anything else in seconds. */
export function secondsWords(seconds: number): string {
  if (seconds >= 60 && seconds % 60 === 0) {
    const minutes = seconds / 60;
    return minutes === 1 ? '1 minute' : `${minutes} minutes`;
  }
  return seconds === 1 ? '1 second' : `${seconds} seconds`;
}

/** The shortest and longest wait between looks that the named drivers said, or null where none said. */
export function driverIntervals(trains: readonly Train[]): { min: number; max: number } | null {
  const said = trains.flatMap((t) => {
    const n = t.driver.name === null ? null : t.driver.mergeIntervalSeconds;
    return typeof n === 'number' && n > 0 ? [n] : [];
  });
  return said.length === 0 ? null : { min: Math.min(...said), max: Math.max(...said) };
}

/** How often the drivers look, as `every 5 seconds` or `every 5 to 30 seconds`; null where no driver said. */
export function intervalWords(trains: readonly Train[]): string | null {
  const bounds = driverIntervals(trains);
  if (bounds === null) return null;
  if (bounds.min === bounds.max) return `every ${secondsWords(bounds.min)}`;
  if (bounds.max < 60) return `every ${bounds.min} to ${bounds.max} seconds`;
  return `every ${secondsWords(bounds.min)} to ${secondsWords(bounds.max)}`;
}

/** One cell of the who-may-drive table: the mark drawn, the words a screen reader hears, and the tone it wears. */
export function checkCell(check: string): { mark: string; words: string; tone: 'success' | 'danger' | 'muted' } {
  switch (check) {
    case 'passed':
      return { mark: '\u2713', words: 'passed', tone: 'success' };
    case 'failed':
      return { mark: '\u2717', words: 'failed', tone: 'danger' };
    case 'not-reached':
      return { mark: '\u2013', words: 'not reached', tone: 'muted' };
    default:
      return { mark: '?', words: check, tone: 'muted' };
  }
}

const WEEKDAYS = ['Sunday', 'Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday'];
const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
const DAY_MS = 24 * 60 * 60 * 1000;

/** Since when, in the day a person says it in: `today`, a weekday inside the last six days, else `12 Dec`. UTC, so it reads the same everywhere. */
export function sinceWords(iso: string, now: Date): string {
  const when = new Date(iso);
  if (Number.isNaN(when.getTime())) return iso;
  const day = (d: Date) => Math.floor(d.getTime() / DAY_MS);
  const days = day(now) - day(when);
  if (days === 0) return 'today';
  if (days > 0 && days <= 6) return WEEKDAYS[when.getUTCDay()];
  return `${when.getUTCDate()} ${MONTHS[when.getUTCMonth()]}`;
}

/** A time of day the way the read's own sentences say it: `12:21 UTC`. */
export function timeWords(iso: string): string {
  const when = new Date(iso);
  if (Number.isNaN(when.getTime())) return iso;
  const two = (n: number) => String(n).padStart(2, '0');
  return `${two(when.getUTCHours())}:${two(when.getUTCMinutes())} UTC`;
}

/** Under a runner's name: `running since Monday`, or `heard from 4 minutes ago` for one not heard from within the read's gone-after. */
export function runnerLine(runner: TrainRunner, readAt: Date, goneSeconds: number): string {
  if (runner.lastHeardAt === null) return 'never heard from';
  const silent = (readAt.getTime() - Date.parse(runner.lastHeardAt)) / 1000;
  if (silent > goneSeconds || runner.runningSince === null) return `heard from ${readAge(runner.lastHeardAt, readAt)}`;
  return `running since ${sinceWords(runner.runningSince, readAt)}`;
}

/** The board's watch as one sentence: the read's own, and where the board will pass the driver over, when it will. Where it watches no head, the read's alone. */
export function watchWords(watch: TrainWatch): string {
  if (!watch.watching || watch.nextPassOverAt === null) return watch.sentence;
  return `${watch.sentence} It passes the driver over ${watch.passOvers > 0 ? 'again ' : ''}at ${timeWords(watch.nextPassOverAt)}.`;
}

/** A length of time in the unit a person says it in: whole minutes where it is one, seconds otherwise. */
function span(seconds: number, of: number): string {
  if (of % 60 === 0) {
    const minutes = of / 60;
    return `${Math.min(Math.floor(seconds / 60), minutes)} of ${minutes === 1 ? '1 minute' : `${minutes} minutes`}`;
  }
  return `${seconds} of ${of} seconds`;
}

/**
 * How far the board is through its wait on the head, as of the moment the read was made - never the ticking
 * clock, so the meter stands still between reads. Null where there is no head to wait on.
 */
export function watchMeter(
  watch: TrainWatch,
  readAt: Date,
): { elapsed: number; bound: number; words: string; percent: number } | null {
  if (!watch.watching || watch.nextPassOverAt === null || watch.boundSeconds <= 0) return null;
  const left = (Date.parse(watch.nextPassOverAt) - readAt.getTime()) / 1000;
  const bound = watch.boundSeconds;
  const elapsed = Math.round(Math.min(bound, Math.max(0, bound - left)));
  return { elapsed, bound, words: span(elapsed, bound), percent: (elapsed / bound) * 100 };
}

/** What stands under the who-may-drive table. */
export const PICK_RULE =
  'Of the runners with every tick, the one running longest drives. The tests are asked left to right and stop at the first that fails.';

/** Shown in red before the press that would leave a project with nobody to drive it. */
export const LEAVES_NONE_WARNING = 'Nobody else can drive this project right now, so its train would stand with no driver.';

/** Where a runner stands on every test: the rule the board re-checks on a choice, and answers 409 to otherwise. */
export function canChoose(runner: TrainRunner): boolean {
  return runner.checks.length > 0 && runner.checks.every((c) => c === 'passed');
}

/** The runners a person may choose. */
export function ableRunners(runners: readonly TrainRunner[]): TrainRunner[] {
  return runners.filter(canChoose);
}

/** What the Choose button says where it cannot be pressed for want of a choice, or null where it can. */
export function chooseLabel(runners: readonly TrainRunner[]): string | null {
  const able = ableRunners(runners);
  if (able.length === 0) return 'No runner is able';
  if (able.length === 1) return `${able[0].name} is the only one able`;
  return null;
}

/** The sentence the confirmation asks before a restart. */
export function restartAsk(project: string, driverName: string | null, hearSeconds: number): string {
  const hears =
    driverName === null
      ? 'Nobody can drive it now, so nobody will hear it until a runner can.'
      : hearSeconds > 0
        ? `${driverName} hears it within ${hearSeconds} seconds.`
        : `${driverName} hears it on its next beat.`;
  return `Restart ${project}'s train? ${hears} Nothing is merged by this press.`;
}

/** The sentence the confirmation asks before a runner is set aside. */
export function asideAsk(project: string, runner: string): string {
  return `Set ${runner} aside from ${project}? It stops driving ${project} until somebody puts it back.`;
}

/**
 * What came of the newest restart, as the furthest stage it has reached: `asked`, `heard` by the driver,
 * `next` once the driver acted, or `silent` once the board has stopped waiting. `lead` is the part a person reads
 * first; `words` is the whole line. As of `now`, so a line stands still between reads.
 */
export function restartLine(
  restart: TrainRestart,
  driverName: string | null,
  hearSeconds: number,
  now: Date,
): { state: 'asked' | 'heard' | 'next' | 'silent'; lead: string; words: string } {
  const asked = `Restart asked ${readAge(restart.at, now)}, by ${restart.by || 'a person'}.`;
  const heard = driverName === null ? undefined : restart.heard.find((h) => h.runner === driverName);
  const done = (state: 'asked' | 'heard' | 'next' | 'silent', lead: string, rest: string) => ({
    state,
    lead,
    words: rest ? `${lead} ${rest}` : lead,
  });

  if (restart.driverSilent) {
    return done(
      'silent',
      asked,
      `${driverName ?? 'The driver'} has not heard it, and the board has stopped waiting. Its loop may be down.`,
    );
  }
  if (heard !== undefined && restart.next) {
    const lead = restart.next.kind === 'comment' ? `${driverName} restarted its train ${readAge(heard.at, now)}.` : `${restart.next.text} ${readAge(restart.next.at, now)}.`;
    const rest = restart.next.kind === 'comment' ? `Its newest word on the head, ${readAge(restart.next.at, now)}: ${restart.next.text}` : `${driverName} heard the restart ${readAge(heard.at, now)}.`;
    return done('next', lead, rest);
  }
  if (heard !== undefined) {
    return done('heard', `${driverName} restarted its train ${readAge(heard.at, now)}.`, 'It has not acted since.');
  }
  const within = hearSeconds > 0 ? `, within ${hearSeconds} seconds` : '';
  return done('asked', asked, driverName === null ? 'Nobody is driving, so nobody can hear it.' : `Waiting for ${driverName}'s loop to hear it${within}.`);
}

/** Who chose a runner, and when. */
export function chosenWho(chosen: TrainChosen, now: Date): string {
  return `${chosen.runner} was chosen by ${chosen.by}, ${readAge(chosen.at, now)}.`;
}

/** Where the chosen runner is not driving: who is chosen, why it does not drive, and who drives instead. Null where it drives. */
export function chosenLine(chosen: TrainChosen | null | undefined): string | null {
  if (!chosen || chosen.drives) return null;
  const instead = chosen.instead ? ` ${chosen.instead} drives instead.` : ' Nobody drives.';
  return `${chosen.runner} is chosen to drive, but does not. ${chosen.result}${instead}`;
}

/** Who set a runner aside, and when. */
export function asideLine(aside: TrainAside, now: Date): string {
  return `Set aside by ${aside.by}, ${readAge(aside.at, now)}`;
}

/** A 1-based position as the word it is read as: `1st`, `2nd`, `3rd`, `11th`-`13th`, `21st`... */
export function ordinal(n: number): string {
  const hundred = n % 100;
  if (hundred >= 11 && hundred <= 13) return `${n}th`;
  switch (n % 10) {
    case 1:
      return `${n}st`;
    case 2:
      return `${n}nd`;
    case 3:
      return `${n}rd`;
    default:
      return `${n}th`;
  }
}

/** A question's status as the mark its row wears and the words a screen reader hears for it. An unknown
    status is drawn as it came, in both. */
export function questionMark(status: string): { mark: string; words: string } {
  switch (status) {
    case 'answered':
      return { mark: '✓', words: 'Answered' };
    case 'decided':
      return { mark: '●', words: 'Where it stands' };
    case 'not-reached':
      return { mark: '', words: 'Not reached' };
    default:
      return { mark: status, words: status };
  }
}

/** A row's own open key after a press on `key`: closes it if it was already open, else opens it - closing
    whatever else was open, since only one panel stands at a time. No DOM, so this is what a press is tested
    against. */
export function openKeyAfterPress(open: string | null, key: string): string | null {
  return open === key ? null : key;
}

/** The board's own card for a trains row, found by key rather than cast, as `queueCard` finds one for a
    queue entry: a row's `TrainRow` is not the `IssueCard` "Show it on the board" wants, and the two reads
    are a moment apart, so a row's ticket may not be among `cards` at all. */
export function cardFor(key: string, cards: readonly IssueCard[]): IssueCard | undefined {
  return cards.find((c) => c.key === key);
}
