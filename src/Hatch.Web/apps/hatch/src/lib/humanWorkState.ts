/* Whether open human work can be started, and the words for why not. The board,
   the issue page and the peek all say it, so the words live here and no screen
   writes them again.

   The server does the judging and sends null for anything that is not open
   human work, so nothing here looks at the column or at who works the issue. */

import { parseMoment, type Moment } from './schedule';
import type { Issue, IssueCard } from '../types';

export type HumanWorkSubject = Pick<IssueCard, 'humanWorkState' | 'parked' | 'fromBeyondScope'>;

export type BlockedKind = 'paused' | 'starts' | 'waits' | 'beyond';

export interface BlockedReason {
  kind: BlockedKind;
  text: string;
  /** The ancestor the sentence names, to link to; otherwise null. */
  from: string | null;
}

export function isReadyHumanWork(card: Pick<IssueCard, 'humanWorkState'>): boolean {
  return card.humanWorkState?.ready === true;
}

export function isBlockedHumanWork(card: Pick<IssueCard, 'humanWorkState'>): boolean {
  return card.humanWorkState != null && !card.humanWorkState.ready;
}

function pausedReason(parked: HumanWorkSubject['parked']): BlockedReason | null {
  if (!parked) return null;

  const reason = (text: string, from: string | null = null): BlockedReason => ({ kind: 'paused', text, from });
  switch (parked.pause) {
    case 'own':
      return reason('Paused: a person set this aside.');
    case 'project':
      return reason('Paused: its project is paused.');
    case 'ancestor':
      return parked.from === null
        ? reason('Paused: a ticket above this is paused.')
        : reason(`Paused: ${parked.from} above this is paused.`, parked.from);
  }
}

/** A date-only start is read in UTC, where its day is the one that was typed - see lib/schedule.ts. */
function dayWords({ at, hasTime }: Moment): string {
  return at.toLocaleDateString('en-GB', {
    day: 'numeric',
    month: 'short',
    year: 'numeric',
    timeZone: hasTime ? undefined : 'UTC',
  });
}

/** Every reason blocked human work cannot start, in the order they are said.
    Empty for ready work and for anything that is not open human work. */
export function blockedReasons(card: HumanWorkSubject): BlockedReason[] {
  const state = card.humanWorkState;
  if (!state || state.ready) return [];

  const reasons: BlockedReason[] = [];

  const paused = pausedReason(card.parked);
  if (paused) reasons.push(paused);

  const starts = parseMoment(state.startsAt);
  if (starts) reasons.push({ kind: 'starts', text: `Starts on ${dayWords(starts)}.`, from: null });

  const count = state.waitsOn.length;
  if (count > 0) {
    // A holder the reader may not see has no key, and is named only as being above.
    const holder =
      state.waitsOnFrom ?? (card.fromBeyondScope?.includes('humanWorkWaitsOn') ? 'A ticket' : null);
    const waits = holder === null ? 'Waits on' : `${holder} above this waits on`;
    const tickets = count === 1 ? '1 ticket that is' : `${count} tickets that are`;
    reasons.push({ kind: 'waits', text: `${waits} ${tickets} not done.`, from: state.waitsOnFrom });
  }

  if (state.waitsOnBeyondScope) {
    reasons.push({ kind: 'beyond', text: 'Waits on an issue in a project outside your scope', from: null });
  }

  return reasons;
}

/** `AER-1`, `AER-1 and AER-2`, `AER-1, AER-2 and AER-3`. */
const namedKeys = (keys: string[]) =>
  keys.length === 1 ? keys[0] : `${keys.slice(0, -1).join(', ')} and ${keys[keys.length - 1]}`;

/** Why blocked work cannot start, as the clauses of one sentence: the order of
    `blockedReasons`, but naming the tickets where that counts them. A key comes
    only from `waitsOn` and `waitsOnFrom`, which the server limits to what the
    reader may see. */
function blockedClauses(card: Pick<IssueCard, 'humanWorkState' | 'parked'>): string[] {
  const state = card.humanWorkState;
  if (!state || state.ready) return [];

  const clauses: string[] = [];

  switch (card.parked?.pause) {
    case 'own':
      clauses.push('paused');
      break;
    case 'project':
      clauses.push('its project is paused');
      break;
    case 'ancestor':
      clauses.push(`${card.parked.from ?? 'a ticket'} above this is paused`);
      break;
  }

  const starts = parseMoment(state.startsAt);
  if (starts) clauses.push(`starts on ${dayWords(starts)}`);

  if (state.waitsOn.length > 0) {
    const through = state.waitsOnFrom ? ` through ${state.waitsOnFrom} above this` : '';
    clauses.push(`waits on ${namedKeys(state.waitsOn)}${through}`);
  }

  if (state.waitsOnBeyondScope) clauses.push('waits on an issue in a project outside your scope');

  return clauses;
}

/** The tooltip on a card's human-work mark. Work with no state is done or
    deferred, and is neither ready nor blocked. */
export function humanWorkTitle(
  card: Pick<IssueCard, 'humanWork' | 'humanWorkFrom' | 'humanWorkState' | 'parked'>,
): string {
  const inherited = card.humanWorkFrom ? `, inherited from ${card.humanWorkFrom}` : '';

  if (isReadyHumanWork(card)) {
    return `Human work, ready - a person does this one now, and no runner picks it up${inherited}`;
  }
  if (isBlockedHumanWork(card)) {
    const clauses = blockedClauses(card).join('; ');
    const why = clauses ? ` - ${clauses}` : '';
    return `Human work, blocked${why}. No runner picks it up${inherited || '.'}`;
  }
  return `Human work - a person does this one, and no runner picks it up${inherited}`;
}

/** What ready human work says, counting the tickets the issue itself waited on;
    null for anything that is not ready. */
export function readyReason(issue: Pick<Issue, 'humanWorkState' | 'dependsOnKeys'>): string | null {
  if (!isReadyHumanWork(issue)) return null;

  const count = issue.dependsOnKeys.length;
  if (count === 0) return 'It waits on no other ticket.';
  return count === 1 ? 'The ticket it waits on is done.' : `All ${count} tickets it waits on are done.`;
}
