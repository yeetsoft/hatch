/* The proposals on the Steer list: what the address says of them, the old Pitches page's address turned into it, and the
   words of their head and of a refused batch. Nothing here touches React or the DOM. */

import { rowKey } from './areaSelection';
import type { VerdictCall } from './areaBulk';
import { scopeSearch } from './scope';
import type { SteerView } from './steerView';
import type { ReadinessAreaRow } from '../types';

/** The open pitch, the decided list, and the rows on a phone. */
const PITCH = 'pitch';
const DECIDED = 'decided';
const LIST = 'list';
const KEYS = [PITCH, DECIDED, LIST] as const;

/** The narrowing to proposals, which is the Proposals view. */
export const isProposalsView = (view: Pick<SteerView, 'filters'>): boolean => view.filters.includes('has-proposal');

/** The pitch the address holds open, or null. */
export function openPitchId(params: URLSearchParams): number | null {
  const id = Number(params.get(PITCH));
  return Number.isInteger(id) && id > 0 ? id : null;
}

/** What the Proposals view shows: the cards one at a time, the waiting rows, or the decided list. */
export type ProposalsPane = 'one' | 'rows' | 'decided';

/** The pane the address names. A desk has no one-at-a-time view; a phone starts on it. */
export function paneShown(params: URLSearchParams, phone: boolean): ProposalsPane {
  if (params.get(DECIDED) === '1') return 'decided';
  return phone && params.get(LIST) !== '1' ? 'one' : 'rows';
}

/** A copy of `params` that says nothing of proposals: what a change of view leaves behind. */
export function withoutProposalKeys(params: URLSearchParams): URLSearchParams {
  const next = new URLSearchParams(params);
  for (const key of KEYS) next.delete(key);
  return next;
}

/** A copy of `params` on `pane`, with no pitch open. */
export function withPane(params: URLSearchParams, pane: ProposalsPane, phone: boolean): URLSearchParams {
  const next = withoutProposalKeys(params);
  if (pane === 'decided') next.set(DECIDED, '1');
  if (pane === 'rows' && phone) next.set(LIST, '1');
  return next;
}

/** A copy of `params` with pitch `id` open, or none where `id` is null. */
export function withPitch(params: URLSearchParams, id: number | null): URLSearchParams {
  const next = new URLSearchParams(params);
  if (id === null) next.delete(PITCH);
  else next.set(PITCH, String(id));
  return next;
}

/** The query `/portfolio` takes for an old `/pitches` address: its scope, queue and pitch kept, and its decided list. */
export function pitchesRedirect(search: string): string {
  const old = new URLSearchParams(search);
  const next = new URLSearchParams();
  const scope = old.get('scope');
  if (scope !== null) next.set('scope', scope);
  next.set('filter', 'has-proposal');
  for (const key of ['from', PITCH]) {
    const value = old.get(key);
    if (value !== null) next.set(key, value);
  }
  if (old.get('view') === 'decided') next.set(DECIDED, '1');
  return scopeSearch(next);
}

const count = (n: number): string => n.toLocaleString('en-GB');

/** The head over the waiting rows: `Proposals · 3 waiting`. */
export const proposalsHead = (waiting: number): string => `Proposals \u00b7 ${count(waiting)} waiting`;

/** The press that opens the Proposals view while area pages are still to come. */
export const proposalsPressWords = (waiting: number): string =>
  `${count(waiting)} ${waiting === 1 ? 'proposal' : 'proposals'} waiting`;

/** A batch the server refused for one of its pitches, so nothing was written. */
export interface RefusedBatch {
  /** The proposal the refusal names. */
  refused: ReadinessAreaRow;
  /** Why, in the server's words. */
  sentence: string;
  /** The rows as they were sent. */
  sent: ReadinessAreaRow[];
  call: VerdictCall;
}

/** The refusal of a batch read back. The server starts it `verdict N: `, where N counts the rows as sent; null for any
    other failure. */
export function refusedBatch(failure: string | null, sent: ReadinessAreaRow[], call: VerdictCall): RefusedBatch | null {
  const found = failure === null ? null : /^verdict (\d+): ([\s\S]+)$/.exec(failure);
  const refused = found ? sent[Number(found[1]) - 1] : undefined;
  return found && refused ? { refused, sentence: found[2], sent, call } : null;
}

export const refusedWords = (batch: Pick<RefusedBatch, 'refused' | 'sentence'>): string =>
  `Nothing was written. \u201c${batch.refused.name}\u201d: ${batch.sentence}`;

/** The rows of the batch that can be sent again: every one but the refused, still ticked. */
export const othersOf = (batch: RefusedBatch, selected: ReadonlySet<string>): ReadinessAreaRow[] =>
  batch.sent.filter((row) => row !== batch.refused && selected.has(rowKey(row)));

export const othersWords = (others: number): string => `Decide the other ${count(others)}`;
