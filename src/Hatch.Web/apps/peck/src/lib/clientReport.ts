/**
 * The report as it is written for the client: a sentence or two made from the counts, what was delivered by who asked,
 * and what engineering shipped. One function, and no drawing: the page draws its answer, and so will the copied text and
 * the print, so the three cannot disagree. It is given the read written for the client (`written=client`), which holds
 * nothing of a todo left out.
 */
import type { ListReport } from '../keep/report';
import { periodWords, thisWeek, type Period } from './reportPeriod';
import { timeWords } from './timeWords';

/** `1 thing`, `2 things`, `0 things`. */
export const plural = (count: number, one: string, many: string): string => `${count} ${count === 1 ? one : many}`;

/** What stands over the todos nobody asked, or the reader did. */
export const ALSO_DONE = 'Also done';

/** A todo as the client's version names it: its own title, as written. */
export type DeliveredTodo = { key: string; title: string };

/** The todos done for one name; `name` is null on the group headed "Also done". */
export type DeliveredGroup = { heading: string; name: string | null; todos: DeliveredTodo[] };

export type ShippedList = {
  /** Tickets the reader may see, by key and title. */
  named: { key: string; title: string }[];
  /** How many more shipped that the reader may not see: drawn "and N more". */
  more: number;
  /** The whole section where none is named: "3 tickets shipped." Null where some are. */
  line: string | null;
};

export type ClientReport = {
  /** One or two sentences, each whole. */
  sentences: string[];
  delivered: DeliveredGroup[];
  /** Null where nothing shipped. */
  shipped: ShippedList | null;
  /** The seconds that went into the work, where the person chose to include them and some were kept; else null. */
  hours: number | null;
  /** Whether the person can be offered the choice of hours: only where the read holds some. */
  offered: boolean;
};

/** What the panel says of the todos left out: how many, and with the hours on, how much time they had. */
export function leftOutWords(leftOut: ListReport['leftOut'], hoursOn: boolean): string {
  if (leftOut.todos === 0) return 'Nothing was left out.';
  const todos = `${plural(leftOut.todos, 'todo', 'todos')} ${leftOut.todos === 1 ? 'was' : 'were'} left out`;
  return hoursOn && leftOut.countedSeconds > 0 ? `${todos}, with ${timeWords(leftOut.countedSeconds)} between them.` : `${todos}.`;
}

const capital = (text: string): string => text.charAt(0).toUpperCase() + text.slice(1);

/** The period as a phrase that follows or leads a sentence: `this week`, `in the week of 30 Nov`, `in November`, `from 3 to 14 Nov`, `on 30 Nov`. */
export function periodPhrase(period: Period, now: Date): string {
  if (period.kind === 'week' && period.first === thisWeek(now).first) return 'this week';
  const words = periodWords(period, now);
  if (period.kind === 'week') return `in the ${words.charAt(0).toLowerCase()}${words.slice(1)}`;
  if (period.kind === 'month') return `in ${words}`;
  return period.first === period.last ? `on ${words}` : `from ${words}`;
}

function deliveredOf(report: ListReport, ownerName: string | undefined): DeliveredGroup[] {
  const done = report.wentOut.filter((todo) => todo.state === 'done').sort((a, b) => Date.parse(a.at) - Date.parse(b.at));
  const byName = new Map<string, DeliveredTodo[]>();
  const also: DeliveredTodo[] = [];
  for (const todo of done) {
    const name = todo.askedBy?.name;
    const line = { key: todo.key, title: todo.title };
    if (!name || name === ownerName) {
      also.push(line);
    } else {
      byName.set(name, [...(byName.get(name) ?? []), line]);
    }
  }
  const groups = [...byName].map(([name, todos]): DeliveredGroup => ({ heading: `For ${name} · ${todos.length}`, name, todos }));
  groups.sort((a, b) => b.todos.length - a.todos.length || (a.name as string).localeCompare(b.name as string));
  // Whatever its size, "Also done" is last: a report sent to the client would otherwise lead with its sender's own asks.
  if (also.length > 0) groups.push({ heading: ALSO_DONE, name: null, todos: also });
  return groups;
}

function shippedOf(report: ListReport): ShippedList | null {
  if (report.shipped.length === 0) return null;
  const named = report.shipped.filter((ticket) => ticket.key !== '').map(({ key, title }) => ({ key, title }));
  const more = report.shipped.length - named.length;
  return { named, more, line: named.length === 0 ? `${plural(more, 'ticket', 'tickets')} shipped.` : null };
}

function sentencesOf(report: ListReport, delivered: number, phrase: string, hours: number | null): string[] {
  const first = delivered > 0 ? `${capital(phrase)}, ${plural(delivered, 'thing', 'things')} ${delivered === 1 ? 'was' : 'were'} done.` : `Nothing was delivered ${phrase}.`;

  const { cameIn } = report.totals;
  const sent = report.sent.length;
  const landed = report.sent.filter((ticket) => ticket.landed).length;
  const parts = [
    cameIn > 0 ? `${plural(cameIn, 'new ask', 'new asks')} ${cameIn === 1 ? 'was' : 'were'} taken in` : null,
    sent > 0 ? `${sent} went to engineering` : null,
    landed > 0 ? `${landed} of those ${landed === 1 ? 'has' : 'have'} shipped` : null,
    hours !== null ? `${timeWords(hours)} went into the work` : null,
  ].filter((part): part is string => part !== null);
  if (parts.length === 0) return [first];

  const joined = parts.length === 1 ? parts[0] : `${parts.slice(0, -1).join(', ')} and ${parts[parts.length - 1]}`;
  return [first, `${capital(joined)}.`];
}

/**
 * What the client's version says. `ownerName` is the reader's own name: a todo they asked is "Also done", not a group
 * headed with their name. `hours` is whether the person chose to include them.
 */
export function clientReport({
  report,
  period,
  now,
  ownerName,
  hours,
}: {
  report: ListReport;
  period: Period;
  now: Date;
  ownerName: string | undefined;
  hours: boolean;
}): ClientReport {
  const delivered = deliveredOf(report, ownerName);
  const count = delivered.reduce((sum, group) => sum + group.todos.length, 0);
  const offered = report.time.countedSeconds > 0;
  const counted = hours && offered ? report.time.countedSeconds : null;
  return {
    sentences: sentencesOf(report, count, periodPhrase(period, now), counted),
    delivered,
    shipped: shippedOf(report),
    hours: counted,
    offered,
  };
}
