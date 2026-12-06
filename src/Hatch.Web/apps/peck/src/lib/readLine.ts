import type { HeardName, ListMember } from '../keep/types';
import { fold } from './findPeople';

/** Who asked, as the line sets it: the name, and the login behind it where the name is a member's. */
export type ReadAsker = { name: string; personId?: string };

/** What a line says once its marks are read. Only what the line sets is present. */
export type Reading = {
  /** The line less its marks, the rest joined by single spaces. */
  title: string;
  askedBy?: ReadAsker;
  /** Who does it: always a member. */
  assignee?: { personId: string; name: string };
  /** `!` on its own. */
  today: boolean;
  /** `#` on its own. */
  needsTicket: boolean;
  /** `YYYY-MM-DD`, from `^`. */
  dueAt?: string;
};

const DAYS = ['sunday', 'monday', 'tuesday', 'wednesday', 'thursday', 'friday', 'saturday'];
const MONTHS = ['january', 'february', 'march', 'april', 'may', 'june', 'july', 'august', 'september', 'october', 'november', 'december'];

/** The index of `word` in `names`, as the whole name or its first three letters; -1 for neither. */
const nameIndex = (names: readonly string[], word: string): number => (word.length < 3 ? -1 : names.findIndex((one) => one === word || (word.length === 3 && one.slice(0, 3) === word)));

const pad = (n: number, width: number) => String(n).padStart(width, '0');

/** `YYYY-MM-DD` from the local year, month and day of `day`, never through UTC. */
export function isoDay(day: Date): string {
  return `${pad(day.getFullYear(), 4)}-${pad(day.getMonth() + 1, 2)}-${pad(day.getDate(), 2)}`;
}

/** The day `y`-`m`-`d` if it is a real one (`m` from 0), else null. */
function realDay(y: number, m: number, d: number): Date | null {
  const day = new Date(y, m, d);
  return day.getFullYear() === y && day.getMonth() === m && day.getDate() === d ? day : null;
}

/** How many years ahead to look for a day and month: far enough to find the next 29 February. */
const YEARS_AHEAD = 8;

/** The next `d` of month `m` (from 0) that is not before `from`, or null for a day no month has. */
function nextDate(from: Date, m: number, d: number): Date | null {
  for (let year = from.getFullYear(); year <= from.getFullYear() + YEARS_AHEAD; year += 1) {
    const day = realDay(year, m, d);
    if (day && day.getTime() >= from.getTime()) return day;
  }
  return null;
}

/**
 * What `^when` asks for, as a day, or null where it cannot be read. `word` is
 * what follows the caret; `after` is the word after that, for a day and month
 * said in two words. `used` is how many words after the caret were read.
 */
function readWhen(word: string, after: string | undefined, today: Date): { day: Date; used: number } | null {
  const from = new Date(today.getFullYear(), today.getMonth(), today.getDate());
  const lower = fold(word);

  if (lower === 'today') return { day: from, used: 1 };
  if (lower === 'tomorrow') return { day: new Date(from.getFullYear(), from.getMonth(), from.getDate() + 1), used: 1 };

  const weekday = nameIndex(DAYS, lower);
  if (weekday >= 0) return { day: new Date(from.getFullYear(), from.getMonth(), from.getDate() + ((weekday - from.getDay() + 7) % 7)), used: 1 };

  const iso = /^(\d{4})-(\d{2})-(\d{2})$/.exec(word);
  if (iso) {
    const day = realDay(Number(iso[1]), Number(iso[2]) - 1, Number(iso[3]));
    return day ? { day, used: 1 } : null;
  }

  if (after !== undefined) {
    const isNumber = (text: string) => /^\d{1,2}$/.test(text);
    const other = fold(after);
    const [number, month] = isNumber(lower) ? [Number(lower), nameIndex(MONTHS, other)] : isNumber(other) ? [Number(other), nameIndex(MONTHS, lower)] : [0, -1];
    if (month >= 0) {
      const day = nextDate(from, month, number);
      return day ? { day, used: 2 } : null;
    }
  }
  return null;
}

type Known = { name: string; member: ListMember | null };

/**
 * The longest known name the words from `at` begin with, with `first` (the
 * word less its mark) standing for the first of them, and how many words it
 * took; null where none is.
 */
function knownNameAt(known: readonly Known[], first: string, words: readonly string[], at: number): { one: Known; used: number } | null {
  const typed = [first, ...words.slice(at + 1)].map(fold);
  let best: { one: Known; used: number } | null = null;
  for (const one of known) {
    const parts = one.name.split(/\s+/).filter((part) => part !== '').map(fold);
    if (parts.length === 0 || parts.length > typed.length || (best && parts.length <= best.used)) continue;
    if (parts.every((part, index) => part === typed[index])) best = { one, used: parts.length };
  }
  return best;
}

/**
 * Reads a line typed into the capture bar: the marks that set a todo's fields,
 * and the title left when they are gone. Each mark is read only at the start of
 * a word, so `Send it!`, `#123` and `a@b` are text.
 *
 * - `@name` who asked (a member's login goes behind it); `>name` or `→name`
 *   who does it, only for a member, else the word stays in the title.
 * - `!` alone is today; `#` alone needs a ticket.
 * - `^when` the due date: `today`, `tomorrow`, a day's name (the next, today
 *   counted), a day and month either way round, or `2026-12-12`. A `^` that
 *   cannot be read stays in the title.
 *
 * A name is one word, unless the words that follow begin a known name (a name
 * the list has heard, or a member), when the whole of it is taken. A mark
 * repeated: the last one wins. `today` is the moment the line is read at.
 */
export function readLine(line: string, names: readonly HeardName[], members: readonly ListMember[], today: Date): Reading {
  const memberFor = (name: string) => members.find((member) => fold(member.name) === fold(name)) ?? null;
  const everyone: Known[] = [...names.map((one) => one.name), ...members.map((member) => member.name)].map((name) => ({ name, member: memberFor(name) }));
  const onlyMembers: Known[] = members.map((member) => ({ name: member.name, member }));

  const words = line.split(/\s+/).filter((word) => word !== '');
  const kept: string[] = [];
  const reading: Reading = { title: '', today: false, needsTicket: false };

  for (let at = 0; at < words.length; at += 1) {
    const word = words[at];
    const mark = word[0];

    if (word === '!') {
      reading.today = true;
    } else if (word === '#') {
      reading.needsTicket = true;
    } else if (word.length > 1 && (mark === '@' || mark === '>' || mark === '→')) {
      const first = word.slice(1);
      const found = knownNameAt(mark === '@' ? everyone : onlyMembers, first, words, at);
      if (mark === '@') {
        const name = found ? found.one.name : first;
        const member = found ? found.one.member : memberFor(first);
        reading.askedBy = member ? { name, personId: member.personId } : { name };
        at += (found?.used ?? 1) - 1;
      } else {
        const member = found?.one.member ?? memberFor(first);
        if (!member) {
          kept.push(word);
          continue;
        }
        reading.assignee = { personId: member.personId, name: member.name };
        at += (found?.used ?? 1) - 1;
      }
    } else if (word.length > 1 && mark === '^') {
      const when = readWhen(word.slice(1), words[at + 1], today);
      if (!when) {
        kept.push(word);
        continue;
      }
      reading.dueAt = isoDay(when.day);
      at += when.used - 1;
    } else {
      kept.push(word);
    }
  }

  reading.title = kept.join(' ');
  return reading;
}
