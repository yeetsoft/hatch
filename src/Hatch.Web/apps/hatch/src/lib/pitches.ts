/* The Pitches page's reads and sentences: which pitch is on the card, the
   requests that fetch the waiting and the decided, and what a press leaves
   behind. Pure, so each can be read without a page to render. */

import type { Pitch, PitchVerdict, PitchVerdictRequest } from '../types';

/** How many decided pitches one page of the decided list holds. */
export const DECIDED_PAGE = 20;

/** The most one call may read: the server's own cap on `limit`. */
export const WAITING_LIMIT = 200;

/** The longest reason the server takes. */
export const REASON_MAX = 500;

type Call = PitchVerdict['call'];

/**
 * The waiting pitches in the order the cards come: those not skipped, oldest
 * first as the server ranked them, then those skipped, in the order they were
 * skipped. A skipped id the server no longer lists - decided elsewhere - is
 * dropped.
 */
export function pitchQueue(pitches: Pitch[], skipped: number[]): Pitch[] {
  const byId = new Map(pitches.map((p) => [p.id, p]));
  const later = skipped.flatMap((id) => byId.get(id) ?? []);
  const skippedIds = new Set(skipped);
  return [...pitches.filter((p) => !skippedIds.has(p.id)), ...later];
}

/** A `projectId` per id in scope, and nothing where the scope is every project. */
function scoped(params: URLSearchParams, ids: number[]): URLSearchParams {
  for (const id of ids) params.append('projectId', String(id));
  return params;
}

/** The request for the waiting pitches: all of them the server will give at once. */
export function waitingRequest(ids: number[]): URLSearchParams {
  const params = new URLSearchParams({ state: 'waiting', limit: String(WAITING_LIMIT) });
  return scoped(params, ids);
}

/**
 * The request for the `n`th decided pitch onward. The server lists the waiting
 * first and the decided after, newest decision first, and `state` takes one
 * value - so a list of both decided states is the whole list read past the
 * waiting ones.
 */
export function decidedRequest(ids: number[], waitingTotal: number, n: number): URLSearchParams {
  const params = new URLSearchParams({ limit: String(DECIDED_PAGE), offset: String(waitingTotal + n) });
  return scoped(params, ids);
}

/** `more` appended to `held`, leaving out any pitch already held and any still waiting. */
export function appendDecided(held: Pitch[], more: Pitch[]): Pitch[] {
  const seen = new Set(held.map((p) => p.id));
  const fresh = more.filter((p) => p.state !== 'waiting' && !seen.has(p.id));
  return [...held, ...fresh];
}

/** The reason a person gave when turning a pitch down - the newest such verdict
    - or null where none was given. A key's no is advice and is not the reason. */
export function turnedDownReason(verdicts: PitchVerdict[] | null): string | null {
  const no = verdicts?.find((v) => v.call === 'no' && !v.byKey);
  return no?.reason ? no.reason : null;
}

/** What the caller's yes will do, said before they press it. Empty until the
    pitch has said whether the caller may file it. */
export function yesWords(canFile: boolean | null): string {
  if (canFile === null) return '';
  return canFile
    ? 'Yes files this as an epic, pre-approved in your name. With design also puts the design mark on it.'
    : 'Your yes will not file this. It is recorded, and an owner or approver files it.';
}

/** A call, as a clause. */
export const callWords = (call: Call): string =>
  call === 'yes' ? 'said yes' : call === 'yes_design' ? 'said yes, with design' : 'said no';

/** A verdict as one line: who, whether a key, the call, and the reason after it. */
export function verdictLine(v: PitchVerdict): string {
  const who = v.byKey ? `${v.actor} (key)` : v.actor;
  return v.reason ? `${who} ${callWords(v.call)}: ${v.reason}` : `${who} ${callWords(v.call)}`;
}

/** The request a press sends: the reason trimmed, and left out where blank. */
export function verdictRequest(call: Call, reason: string): PitchVerdictRequest {
  const trimmed = reason.trim();
  return trimmed ? { call, reason: trimmed } : { call };
}

/** What a press left behind. */
export interface VerdictOutcome {
  /** The pitch as it now stands. */
  pitch: Pitch;
  /** The key of the epic the press filed, or null where it filed none. */
  filed: string | null;
  /** Whether the pitch still waits, so the queue sends it to the back. */
  stillWaiting: boolean;
}

/**
 * Gives a call and says what it left. A key's call, and a yes from a person who
 * may not pre-approve, leave the pitch waiting - so the card must not come back
 * as if nothing happened.
 */
export async function giveVerdict(
  send: (id: number, request: PitchVerdictRequest) => Promise<Pitch>,
  id: number,
  call: Call,
  reason: string,
): Promise<VerdictOutcome> {
  const pitch = await send(id, verdictRequest(call, reason));
  return { pitch, filed: pitch.state === 'filed' ? pitch.issueKey : null, stillWaiting: pitch.state === 'waiting' };
}

/** The sentence a press that filed nothing leaves on the card, or null where
    the press did what it said (a no turned it down, a yes filed it). */
export function afterWords(call: Call, state: Pitch['state']): string | null {
  if (state === 'waiting') return call === 'no' ? 'Recorded. This pitch is still waiting.' : 'Your call is recorded. This pitch is still waiting for an owner or approver.';
  if (state === 'turned_down' && call !== 'no') return 'Your yes is recorded. An owner or approver files it.';
  return null;
}

/** The count under the title. */
export const waitingCountWords = (total: number): string =>
  total === 0 ? 'No pitch is waiting' : `${total} ${total === 1 ? 'pitch' : 'pitches'} waiting`;

/** The empty state: nothing waits, and where the rest are. */
export const pitchEmptyWords = (): string => 'No pitch is waiting. The ones already decided are in the decided list.';

/** Where a pitch points: the page showing just that one. */
export const pitchPath = (id: number): string => `/pitches?pitch=${id}`;
