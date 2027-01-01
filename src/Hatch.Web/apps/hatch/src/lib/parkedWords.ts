/*
  What a parked ticket says about why it is parked: the few words on its card,
  the sentence under the mark, and the line the peek and the issue page carry.

  Pure, and it reads `parked.pause` rather than working out a reason of its own:
  the server already said which of the three pauses holds the ticket.
*/
import { formatSpan } from './cardAge';
import { agoPhrase } from './claim';
import { day } from './splitLineage';
import type { IssueCard, Parked } from '../types';

/** Today's date in UTC as `yyyy-MM-dd` - the server's own "today", and the earliest day it takes. */
export const todayUtc = (): string => new Date().toISOString().slice(0, 10);

export interface ParkedWords {
  /** The first words on the card, after the pause glyph: `12d`, `with AER-12`, `with its project`. */
  mark: string;
  /** The whole sentence, for the mark's title, with no full stop. */
  hover: string;
  /** The sentence and what brings the ticket back, for the peek and the issue page. */
  line: string;
  /**
   * Present only where the ticket waits for a question: the parts of `line`, so a screen can link the question.
   * `lead` is the line before the clause; `label` is what introduces it; `body` and `key` are the question and
   * the ticket it is asked on, both null where the reader may not see that ticket. `answered` is the whole
   * answer sentence and what brings the ticket back, present only where the question has been answered.
   */
  waits?: { lead: string; label: string; body: string | null; key: string | null; answered?: string };
  /** Present only where a day to look again is set: `3 March`, with no year. `hover` and `line` already say it. */
  lookAgain?: string;
}

const DAY = 86_400_000;

/** `agoPhrase` up to two weeks, then weeks up to two months, then months. */
export function parkedAgo(since: string, now: Date): string {
  const at = Date.parse(since);
  if (Number.isNaN(at)) return agoPhrase(since, now);
  const days = Math.floor(Math.max(0, now.getTime() - at) / DAY);
  if (days <= 14) return agoPhrase(since, now);
  if (days < 60) return `${Math.floor(days / 7)} weeks ago`;
  return `${Math.floor(days / 30)} months ago`;
}

const WAITS_HIDDEN = 'Waiting for a decision on a ticket you cannot see.';

/** Adds the wait to the sentence and the line, and leaves both alone where the ticket waits for nothing. */
function withWait(words: ParkedWords, waitsFor: Parked['waitsFor'], now: Date): ParkedWords {
  if (!waitsFor) return words;

  const body = waitsFor.body?.trim() || null;
  const label = body ? 'Waiting for:' : WAITS_HIDDEN;
  const clause = body ? `${label} ${body}` : label;
  const answered = waitsFor.answered;

  if (!answered) {
    return {
      ...words,
      hover: `${words.hover}. ${clause}`,
      line: `${words.line} ${clause}`,
      waits: { lead: words.line, label, body, key: body ? (waitsFor.issueKey ?? null) : null },
    };
  }

  const ago = parkedAgo(answered.at, now);
  const sentence = answered.body ? `Answered ${ago} by ${answered.by}: ${answered.body}` : `Answered ${ago}`;
  const seconds = Math.max(0, (now.getTime() - Date.parse(answered.at)) / 1000);
  const span = formatSpan(Number.isNaN(seconds) ? 0 : seconds).split(' ')[0];
  const clauseEnd = clause.endsWith('.') ? clause : `${clause}.`;
  return {
    ...words,
    mark: `answered ${span}`,
    hover: `${words.hover}. ${clauseEnd} ${sentence}`,
    line: `${words.line} ${clause}`,
    waits: { lead: words.line, label, body, key: body ? (waitsFor.issueKey ?? null) : null, answered: `${sentence}. It comes back when its pause is lifted.` },
  };
}

/** What separates a sentence from the one after it: a space where it already ends in a stop, a full stop and a space where not. */
export function stopAfter(text: string): string {
  return /[.?!]$/.test(text) ? ' ' : '. ';
}

/** Adds the day to look again to the sentence and the line, and leaves both alone where none is set. */
function withLookAgain(words: ParkedWords, on: Parked['lookAgainOn']): ParkedWords {
  if (!on) return words;

  const lookAgain = day(on);
  const sentence = `Look again on ${lookAgain}`;
  return {
    ...words,
    hover: `${words.hover}${stopAfter(words.hover)}${sentence}`,
    line: `${words.line}${stopAfter(words.line)}${sentence}.`,
    lookAgain,
  };
}

/** Null where the card is not parked. */
export function parkedWords(
  card: Pick<IssueCard, 'parked' | 'projectKey'>,
  now: Date = new Date(),
): ParkedWords | null {
  const parked = card.parked;
  if (!parked) return null;
  return withLookAgain(withWait(pauseWords(parked, card.projectKey, now), parked.waitsFor, now), parked.lookAgainOn);
}

function pauseWords(parked: Parked, projectKey: string, now: Date): ParkedWords {
  const ago = parkedAgo(parked.since, now);
  const by = parked.by ? ` by ${parked.by}` : '';

  if (parked.pause === 'own') {
    const seconds = Math.max(0, (now.getTime() - Date.parse(parked.since)) / 1000);
    const hover = `Parked ${ago}${by}`;
    return {
      mark: formatSpan(Number.isNaN(seconds) ? 0 : seconds).split(' ')[0],
      hover,
      line: `${hover}. Set its priority to bring it back.`,
    };
  }

  if (parked.pause === 'ancestor') {
    const above = parked.from ?? 'a ticket above it';
    const hover = `Parked with ${above}, ${ago}${by}`;
    const resume = parked.from ? parked.from : 'that ticket';
    return {
      mark: parked.from ? `with ${parked.from}` : 'with a ticket above it',
      hover,
      line: `${hover}. Resume ${resume} to bring back everything under it, or give this ticket a level of its own to run it alone.`,
    };
  }

  const hover = `Parked with project ${projectKey}, ${ago}${by}`;
  return {
    mark: 'with its project',
    hover,
    line: `${hover}. An owner resumes the project.`,
  };
}
