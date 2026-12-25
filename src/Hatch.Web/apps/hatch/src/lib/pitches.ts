/* Proposals' reads and sentences: which pitch is on the card, the
   requests that fetch the waiting and the decided, and what a press leaves
   behind. Pure, so each can be read without a page to render. */

import type { Pitch, PitchArea, PitchAgents, PitchOrder, PitchSourceCount, PitchSourceKind, PitchVerdict, PitchVerdictRequest } from '../types';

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

/** The request for the waiting pitches of one choice, in one order: all of them the server will give at once. */
export function waitingRequest(ids: number[], choice: Choice, order: PitchOrder): URLSearchParams {
  const params = new URLSearchParams({ state: 'waiting', limit: String(WAITING_LIMIT) });
  if (choice.kind === 'own') for (const kind of OWN_KINDS) params.append('sourceKind', kind);
  else {
    params.set('sourceKind', 'outside');
    params.set('source', choice.source);
  }
  if (order !== 'oldest') params.set('order', order);
  return scoped(params, ids);
}

/** The request for the waiting pitches counted by source, in each scoped project. */
export function tallyRequest(ids: number[]): URLSearchParams {
  return scoped(new URLSearchParams({ state: 'waiting' }), ids);
}

// ---- Whose pitches ----

/** The kinds a person or a session on this project filed: everything but outside. */
export const OWN_KINDS: PitchSourceKind[] = ['brainstorm', 'person', 'key'];

/** Whose waiting pitches the queue shows: the project's own, or one outside source's. */
export type Choice = { kind: 'own' } | { kind: 'outside'; source: string };

export const OWN: Choice = { kind: 'own' };

const OUTSIDE_PREFIX = 'outside:';

/** A choice as the `from` in the address: `own`, or the bare source name - and
    `outside:<name>` for a source that is itself called `own`. */
export function choiceParam(choice: Choice): string {
  if (choice.kind === 'own') return 'own';
  return choice.source === 'own' ? `${OUTSIDE_PREFIX}own` : choice.source;
}

/** A `from` read back: `own`, `outside:<name>`, or a bare source name. Null where there is none. */
export function parseChoice(value: string | null): Choice | null {
  if (!value) return null;
  if (value === 'own') return OWN;
  const source = value.startsWith(OUTSIDE_PREFIX) ? value.slice(OUTSIDE_PREFIX.length) : value;
  return source ? { kind: 'outside', source } : null;
}

export const sameChoice = (a: Choice | null, b: Choice | null): boolean =>
  a !== null && b !== null && choiceParam(a) === choiceParam(b);

const isOwn = (s: PitchSourceCount): boolean => s.sourceKind !== 'outside';

/** How many pitches wait under a choice. */
export function countFor(sources: PitchSourceCount[], choice: Choice): number {
  return sources
    .filter((s) => (choice.kind === 'own' ? isOwn(s) : !isOwn(s) && s.source === choice.source))
    .reduce((sum, s) => sum + s.count, 0);
}

/** Every waiting pitch, the header's count. */
export const tallyTotal = (sources: PitchSourceCount[]): number => sources.reduce((sum, s) => sum + s.count, 0);

/** The outside sources with something waiting, most first, ties by name. */
export function outsideSources(sources: PitchSourceCount[]): { source: string; count: number }[] {
  const by = new Map<string, number>();
  for (const s of sources) if (!isOwn(s) && s.source) by.set(s.source, (by.get(s.source) ?? 0) + s.count);
  return [...by.entries()]
    .filter(([, count]) => count > 0)
    .map(([source, count]) => ({ source, count }))
    .sort((a, b) => b.count - a.count || a.source.localeCompare(b.source));
}

/** Where the page starts: the own pitches if any wait, else the outside source with most waiting. */
export function defaultChoice(sources: PitchSourceCount[]): Choice {
  if (countFor(sources, OWN) > 0) return OWN;
  const top = outsideSources(sources)[0];
  return top ? { kind: 'outside', source: top.source } : OWN;
}

/**
 * The choice in force. `held` is what this page chose already - it stays, even
 * emptied, or finishing the last pitch of a queue would jump to another. An
 * address `from` that is the held choice, or has something waiting, wins over
 * the default; one that names a source with nothing waiting is not taken.
 */
export function resolveChoice(from: string | null, sources: PitchSourceCount[], held: Choice | null): Choice {
  const asked = parseChoice(from);
  if (asked && (sameChoice(asked, held) || countFor(sources, asked) > 0)) return asked;
  return held ?? defaultChoice(sources);
}

/** One button of the source switch. */
export interface SourceItem {
  choice: Choice;
  label: string;
  count: number;
}

/** The source switch's buttons: own, then each outside source. The chosen one
    stays where it is emptied, with a count of 0. */
export function sourceItems(sources: PitchSourceCount[], chosen: Choice): SourceItem[] {
  const items: SourceItem[] = [{ choice: OWN, label: 'Own pitches', count: countFor(sources, OWN) }];
  for (const { source, count } of outsideSources(sources)) items.push({ choice: { kind: 'outside', source }, label: `From ${source}`, count });
  if (chosen.kind === 'outside' && !items.some((i) => sameChoice(i.choice, chosen)))
    items.push({ choice: chosen, label: `From ${chosen.source}`, count: 0 });
  return items;
}

// ---- In what order ----

/** The orders on the switch, with the words each is pressed by. */
export const ORDERS: { order: PitchOrder; label: string }[] = [
  { order: 'oldest', label: 'Oldest first' },
  { order: 'agents', label: "Agents' pick" },
  { order: 'asked', label: 'Most asked for' },
];

/** Where the tab keeps the order. */
export const ORDER_KEY = 'hatch.pitches.order';

/** A stored order; null where there is none or the word is unknown, so the queue's own starting order stands. */
export const parseOrder = (raw: string | null | undefined): PitchOrder | null =>
  ORDERS.find((o) => o.order === raw)?.order ?? null;

type OrderStorage = Pick<Storage, 'getItem' | 'setItem'>;

/** The order this tab last chose, or null where it has chosen none. Reading can throw where storage is locked. */
export function readOrder(storage: OrderStorage | null): PitchOrder | null {
  try {
    return parseOrder(storage?.getItem(ORDER_KEY));
  } catch {
    return null;
  }
}

/** Keeps the order for the tab. A tab that cannot store it just forgets it. */
export function saveOrder(storage: OrderStorage | null, order: PitchOrder): void {
  try {
    storage?.setItem(ORDER_KEY, order);
  } catch {
    // The order still holds for this page.
  }
}

/** The order as it ends the position line: "3 of 8, agents' pick". */
export const orderWords = (order: PitchOrder): string =>
  order === 'agents' ? "agents' pick" : order === 'asked' ? 'most asked for' : 'oldest first';

/** The order a queue starts in until the person picks one: the agents' pick for an outside source, oldest first for the project's own. */
export const startingOrder = (choice: Choice): PitchOrder => (choice.kind === 'outside' ? 'agents' : 'oldest');

/** How many of these pitches every agent that called on said no to. A pitch no agent called on counts as none. */
export const agentsSaidNo = (pitches: Pitch[]): number =>
  pitches.filter((p) => p.agents !== null && p.agents.no > 0 && p.agents.yes === 0 && p.agents.yesDesign === 0).length;

/** The position line: "3 of 8, agents' pick", ending ", 2 the agents said no to" where any did. `pitches` is the whole loaded list, skipped ones included. */
export function positionWords(pitches: Pitch[], current: Pitch, order: PitchOrder): string {
  const noes = agentsSaidNo(pitches);
  const base = `${pitches.findIndex((p) => p.id === current.id) + 1} of ${pitches.length}, ${orderWords(order)}`;
  return noes > 0 ? `${base}, ${noes} the agents said no to` : base;
}

// ---- What an outside pitch says ----

/** Where a proposal came from, as text: for a row that is pressed whole, so holds no link of its own. */
export function sourceWords({ sourceKind, source }: Pick<Pitch, 'sourceKind' | 'source'>): string {
  if (sourceKind === 'brainstorm') return `from brainstorm ${source}`;
  return sourceKind === 'key' ? `from ${source} (key)` : `from ${source}`;
}

/** The keys' reads as one line, `Agents: 2 yes, 1 yes with design, 1 no`; a part at zero is left out, and null where there are none. */
export function agentsWords(agents: PitchAgents | null): string | null {
  if (!agents) return null;
  const parts = [
    agents.yes > 0 ? `${agents.yes} yes` : null,
    agents.yesDesign > 0 ? `${agents.yesDesign} yes with design` : null,
    agents.no > 0 ? `${agents.no} no` : null,
  ].filter((p): p is string => p !== null);
  return parts.length === 0 ? null : `Agents: ${parts.join(', ')}`;
}

/** How often the idea was put, said only for a repeat. */
export const askedWords = (asked: number): string | null => (asked > 1 ? `asked for ${asked} times` : null);

/** What sent an outside pitch, and that its words are shown as they came. */
export const outsideWords = (source: string): string => `Sent from outside by ${source}. Shown as sent, as plain text.`;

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
    pitch has said whether the caller may file it. A project with a ladder makes
    an area, and one without an epic. */
export function yesWords(canFile: boolean | null, hasLadder: boolean | null | undefined): string {
  if (canFile === null) return '';
  if (!canFile) return 'Your yes will not file this. It is recorded, and an owner or approver files it.';
  return hasLadder
    ? 'Yes makes this an area on Portfolio and sets its first goal, in your name. With design aims at the first level with the design mark.'
    : 'Yes files this as an epic, pre-approved in your name. With design also puts the design mark on it.';
}

/** A call, as a clause. */
export const callWords = (call: Call): string =>
  call === 'yes' ? 'said yes' : call === 'yes_design' ? 'said yes, with design' : 'said no';

/** A verdict as one line: who, whether a key, the call, whether it started the pitch, and the reason after it. */
export function verdictLine(v: PitchVerdict): string {
  const who = v.byKey ? `${v.actor} (key)` : v.actor;
  const said = `${who} ${callWords(v.call)}${v.started ? ', and started it' : ''}`;
  return v.reason ? `${said}: ${v.reason}` : said;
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
  /** The area the press made, or null where it made none. */
  area: PitchArea | null;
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
  const filed = pitch.state === 'filed';
  return {
    pitch,
    filed: filed ? pitch.issueKey : null,
    area: filed ? (pitch.area ?? null) : null,
    stillWaiting: pitch.state === 'waiting',
  };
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
export const pitchEmptyWords = (choice: Choice = OWN): string =>
  choice.kind === 'own'
    ? 'No pitch is waiting. The ones already decided are in the decided list.'
    : `No pitch from ${choice.source} is waiting. The ones already decided are in the decided list.`;

/** An area a yes made, open on Portfolio. */
export const areaPath = (id: number): string => `/portfolio?area=${id}`;

/** The waiting proposals, on Portfolio. */
export const proposalsPath = '/portfolio?filter=has-proposal';

/** Where a pitch points: the Proposals view with that one open. */
export const pitchPath = (id: number): string => `${proposalsPath}&pitch=${id}`;
