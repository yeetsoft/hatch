/* The board's filter, written as HQL for the Search page's box.

   The board filters in the browser, Search asks the server, and the two do not
   speak the same language - so this is a translation with stated losses, not a
   mirror. What it can say, it writes as a query; what Search cannot ask
   (`LeftValue`) it names and leaves behind, and the page says so out loud.
   Nothing here touches React or the DOM, as lib/filter.ts does not. */

import { UNASSIGNED, assigneeToken } from './assignee';
import type { CardFilter } from './filter';
import type { LeftValue } from './search';
import { ISSUE_TYPES } from '../types';
import type { IssueCard } from '../types';

/** One issue key as typed: letters, then digits, a dash, a number. */
const ISSUE_KEY = /^[A-Za-z][A-Za-z0-9]*-\d+$/;

/** A word term has to hold a letter or a digit to be worth asking for. */
const HAS_WORD = /[\p{L}\p{N}]/u;

/** An HQL string: double quotes, a backslash before an inner `"` or `\` (the
    lexer takes the next character literally). */
export const quote = (text: string): string => `"${text.replace(/[\\"]/g, '\\$&')}"`;

/** The words box as a clause, or null when it says nothing to Search. */
function queryClause(query: string, cards: IssueCard[]): string | null {
  const trimmed = query.trim();
  if (ISSUE_KEY.test(trimmed)) {
    const wanted = trimmed.toLowerCase();
    for (const card of cards) {
      const key = [card.key, card.parentKey].find((k) => k !== null && k.toLowerCase() === wanted);
      if (key) return `(key = ${key} or parent = ${key})`;
    }
  }

  const terms = trimmed.split(/\s+/).filter((term) => HAS_WORD.test(term));
  return terms.length === 0 ? null : `title ~ ${quote(terms.join(' '))}`;
}

/** The assignee choice as a clause, or null for everybody's - and for a token
    no card carries, which has no name to write. */
function assigneeClause(token: string, cards: IssueCard[]): string | null {
  if (token === '') return null;
  if (token === UNASSIGNED) return 'assignee is empty';

  const card = cards.find((c) => c.assignee !== null && assigneeToken(c.assignee) === token);
  return card?.assignee ? `assignee = ${quote(card.assignee.name)}` : null;
}

/** The board's filter as `{ q, left }`: the query, and the parts of the filter
    it could not say. Clauses are joined by ` and ` in a fixed order, so the
    same filter is always the same link. `cards` is the whole board, which
    names the key and the assignee; `doneHorizonHours` is the board's Done
    fold (null when it has none). */
export function boardSearch(
  filter: CardFilter,
  cards: IssueCard[],
  doneHorizonHours: number | null,
): { q: string; left: LeftValue[] } {
  const clauses: (string | null)[] = [];

  clauses.push(filter.project !== '' ? `project = ${filter.project}` : null);

  const types = ISSUE_TYPES.filter((type) => filter.types.includes(type));
  if (types.length === 1) clauses.push(`type = ${types[0]}`);
  else if (types.length > 0 && types.length < ISSUE_TYPES.length) clauses.push(`type in (${types.join(', ')})`);

  if (filter.category !== '') clauses.push(`category = ${filter.category}`);

  clauses.push(queryClause(filter.query, cards));
  clauses.push(assigneeClause(filter.assignee, cards));

  if (filter.filedBy !== null && filter.filedBy.length === 1) clauses.push(`creator = ${quote(filter.filedBy[0])}`);
  else if (filter.filedBy !== null && filter.filedBy.length > 1) {
    clauses.push(`creator in (${filter.filedBy.map(quote).join(', ')})`);
  }

  if (filter.contributions === 'only') clauses.push('contribution is not empty');
  else if (filter.contributions === 'hidden') clauses.push('contribution is empty');

  if (doneHorizonHours !== null) clauses.push(`(closed is empty or closed >= -${doneHorizonHours}h)`);

  const left: LeftValue[] = [];
  if (filter.needsPerson) left.push('needs-person');

  return { q: clauses.filter((c): c is string => c !== null).join(' and '), left };
}
