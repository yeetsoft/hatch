/* Drawing a pass over the queue: the sentence each row says, the marker it
   carries, and the tally a header line reads off. */

import type { IssueCard, ProjectTrainAct, QueueEntry, Runner } from '../types';
import { agoPhrase } from './claim';
import { conflictedChecks } from './mergeCheck';
import { failedBuilds } from './buildCheck';
import { HttpError } from './errors';

/** The sentence a queue row says, in the order `BoardCommands.Draw` picks
    one: the reason it is blocked, why it is clear despite carrying none,
    which dispatch it is, or where it is headed. Mirrors `Draw`'s `?:` chain
    exactly - the order is the rule, not a style choice. A row the server
    judged takers for ends with the `takersWords` clause in a second
    parenthesis, where one runner or none can take it. */
export function queueWords(entry: QueueEntry): string {
  const words = rowWords(entry);
  const takers = takersWords(entry);
  return takers ? `${words}  (${takers})` : words;
}

/** Who can take a clear row's step, where that is worth saying: one live runner
    alone, or none. Empty where two or more can, or where the server did not
    judge. Mirrors `BoardCommands.TakersWords`. */
export function takersWords(entry: QueueEntry): string {
  const takers = entry.takers;
  if (!takers) return '';
  if (takers.length === 1) return `only ${takers[0]} can take this`;
  if (takers.length > 0) return '';
  const untaken = entry.untaken ?? [];
  if (untaken.length === 0) return 'no live runner can take this';
  return `no live runner can take this: ${untaken.map((u) => `${u.runner}: ${u.reason}`).join('; ')}`;
}

function rowWords(entry: QueueEntry): string {
  if (entry.blocked) return entry.blocked;
  if (entry.clearNote) {
    return `clear for ${entry.fromStatus.name} -> ${entry.toStatus?.name ?? '?'} - ${entry.clearNote}`;
  }
  if (entry.kind === 'conflicts') {
    const trunk = conflictedChecks(entry.issue.mergeChecks)[0]?.trunk ?? 'the trunk';
    return `resolving conflicts with ${trunk}`;
  }
  if (entry.kind === 'build') {
    // failedBuilds also admits a pending check that already carries a failed
    // check, which the CLI's Builds.Of does not - the same widening belongs
    // here too, for the same reason: a check that has failed counts while
    // the rest of the build is still running.
    const names = [...new Set(failedBuilds(entry.issue.buildChecks).flatMap((c) => c.failing.map((f) => f.name)))];
    return names.length === 0 ? 'fixing its failing build' : `fixing its failing build (${names.join(', ')})`;
  }
  if (entry.hop) {
    return `-> ${entry.toStatus?.name ?? '?'}  (${hopReason(entry.hopKind, entry.hopUnder)})`;
  }
  return `-> ${entry.toStatus?.name ?? '?'}`;
}

/** The eight bands `FlowBand` can draw - the four house-accent kinds a
    blocked row already had a word for, and the four HA-967 added tokens
    for. */
export type FlowBandKind = 'clear' | 'working' | 'wip' | 'dependency' | 'turn' | 'family' | 'person' | 'other';

/** The band a card wears for its place in the work queue, or null where it
    wears none: the queue does not read this card at all, or the row in hand
    describes a column the card has already left - a drop paints the card in
    its new column before the reload lands (`BoardPage.tsx`'s `setBoard({
    ...board, issues: placed.issues })`), and the row still held is the one
    for the column the card just left, not the one it is now in. A row whose
    `blockedKind` is null because it came from a server older than HA-937
    reads as `other`, the same as an unnamed block, rather than as no band at
    all. A clear or in-line row the server judged takers for (HA-2308) and
    found none live for wears `other` too - `takers` empty and not merely
    absent, so a server that did not judge (`takers` null or missing) still
    keeps the band its `blockedKind` alone would give it. */
export function flowBand(row: QueueEntry | undefined, card: IssueCard): { kind: FlowBandKind; words: string } | null {
  if (!row || row.fromStatus.id !== card.statusId) return null;
  if ((row.blocked === null || row.blockedKind === 'turn') && row.takers?.length === 0) {
    return { kind: 'other', words: 'Blocked' };
  }
  if (row.blocked === null) return { kind: 'clear', words: 'Clear' };
  switch (row.blockedKind) {
    case 'working':
      // Only a row in the merge column carries `mergeWork`: there a live runner
      // is driving the train's head, which reads Building.
      return { kind: 'working', words: row.issue.mergeWork ? 'Building' : 'Working' };
    case 'wip':
      return { kind: 'wip', words: 'WIP full' };
    case 'usage':
      // A heavy row waiting out a used session window: it resumes by itself,
      // so it shares the WIP band and is never counted as stuck.
      return { kind: 'wip', words: 'Saving usage' };
    case 'dependency':
      return { kind: 'dependency', words: 'Dependency' };
    case 'turn':
      return { kind: 'turn', words: 'In line' };
    case 'family':
      return { kind: 'family', words: 'Family' };
    case 'person':
      return { kind: 'person', words: 'Needs you' };
    case 'other':
    case null:
      return { kind: 'other', words: 'Blocked' };
  }
}

/** Whether the work queue says no pass and no live runner will move this
    card: its row is for the column it is in, and is either deadlocked or
    wears the `other` band - `flowBand` decides that, so the Needs a person
    switch and the band can never disagree on the takers rule. A deadlocked row
    is in on its own, since it keeps its fold's `blockedKind`. Never parses the
    sentence. */
export function isBlocked(row: QueueEntry | undefined, card: IssueCard): boolean {
  if (!row || row.fromStatus.id !== card.statusId) return false;
  return row.deadlocked === true || flowBand(row, card)?.kind === 'other';
}

/** Whether the work queue says only a person can move this card: its row is
    blocked (`isBlocked`) or wears the `person` band. Dependency, WIP, usage,
    turn, family and working bands are not a person's to move. A row for
    another column never counts, since `isBlocked` and `flowBand` both refuse
    it. */
export function needsPerson(row: QueueEntry | undefined, card: IssueCard): boolean {
  return isBlocked(row, card) || flowBand(row, card)?.kind === 'person';
}

/** The sentence the flow-viz callout carries for a card, or null where the
    card wears no band - `flowBand` is the one place that decides a row is
    stale or absent, so a callout can never open over a card with no band.
    Never composes words of its own: it is `queueWords`, the same line the
    work-queue modal prints on that row. */
export function flowSentence(row: QueueEntry | undefined, card: IssueCard): string | null {
  return row && flowBand(row, card) ? queueWords(row) : null;
}

/** The word a hop row prints, naming which of the six reasons carried it -
    mirrors the CLI's `Picker.HopWord` exactly. */
export function hopWord(hopKind: QueueEntry['hopKind'], hopUnder: string | null): string {
  if (hopKind === 'parent') return 'parent pulled';
  if (hopKind === 'epic') return 'epic';
  if (hopKind === 'under') return `under ${hopUnder}`;
  if (hopKind === 'approve') return 'approved in advance';
  if (hopKind === 'close') return 'closed in advance';
  return 'express';
}

/** `hopWord`, plus the reason nothing was spawned - mirrors `Picker.HopReason`. */
export function hopReason(hopKind: QueueEntry['hopKind'], hopUnder: string | null): string {
  return `${hopWord(hopKind, hopUnder)}, no session`;
}

/** `!!` for emergency, `!` for expedited, `-` for low, `~` for economy, null
    for normal - the marker a row carries. Unlike the CLI's
    `"!!"`/`"! "`/`"- "`/`"~ "`, not padded to a fixed width: that padding
    exists only to keep a monospace column aligned, which a modal row does
    with CSS instead. */
export function queueMarker(entry: QueueEntry): '!!' | '!' | '-' | '~' | null {
  if (entry.issue.priority === 'emergency') return '!!';
  if (entry.issue.priority === 'expedited') return '!';
  if (entry.issue.priority === 'low') return '-';
  if (entry.issue.priority === 'economy') return '~';
  return null;
}

/** Whether any row in the pass carries a marker at all - `Draw`'s
    `anyFirst`, which is what decides whether the column is drawn in the
    first place. */
export function anyAboveNormal(queue: readonly QueueEntry[]): boolean {
  return queue.some((q) => q.issue.priority !== 'normal');
}

/** Whether any row's own issue is claimed right now - the same idiom as
    `anyAboveNormal`, read once for the pass so the robot column is either
    drawn on every row or not drawn at all. A column drawn only on the
    claimed rows would shift the key, badge and pill of those rows out of
    line with the rest.

    A relative's claim does not count: this reads `issue.claim`, never the
    row's `blocked` sentence, so a row folded because an ancestor or a
    descendant is claimed does not by itself draw the column. */
export function anyClaimed(queue: readonly QueueEntry[]): boolean {
  return queue.some((q) => q.issue.claim !== null);
}

/** How many rows the pass looked at, and how many of them are clear (carry
    no `blocked`) - the tally a modal's header line reads off, computed once
    rather than recounted by every consumer. */
export function queueTally(queue: readonly QueueEntry[]): { total: number; clear: number } {
  return { total: queue.length, clear: queue.filter((q) => q.blocked === null).length };
}

/** Whether `err` is the queue refusing to answer *as the runner that was
    asked for* - gone, aged out, or any other reason that row cannot answer
    for itself (see WorkController.GetQueue's asRunner branch) - as opposed to
    a 500 or a network failure, which says nothing about whether that runner
    is still there and must not be read as "pick someone else". */
export function isRefusedRunner(err: unknown, askedAsRunner: boolean): boolean {
  return askedAsRunner && err instanceof HttpError && err.status === 400;
}

/** The board's own card for a queue row, found by key rather than cast - a
    `QueueEntry.issue` is a full `Issue`, not the `IssueCard` the board's
    `onTake` wants, and the two reads (the queue's, the board's) are a moment
    apart, so a row's issue may not be among `cards` at all. */
export function queueCard(entry: QueueEntry, cards: readonly IssueCard[]): IssueCard | undefined {
  return cards.find((c) => c.key === entry.issue.key);
}

/** One project's merge train: the rows carrying `mergeWork`, in the order the
    queue already carries them (the dispatcher's own priority order, which
    this must not re-sort), the key of the row that is this train's head, and
    who drives it. Mirrors `Dispatch.Train`'s own grouping and head rule,
    since `IssueProjection.ToDtosAsync` never sets `mergeWork.isHead` - see
    the ticket this patterns, HA-508. */
export interface MergeTrain {
  projectKey: string;
  rows: readonly QueueEntry[];
  /** The key of this train's head row, or null if every row is hold/pushback. */
  headKey: string | null;
  /** The elected driver - the board's answer to who should drive. Never the runner that last acted. */
  driver: string | null;
  /** The stored last act on this train, as the project carries it, or null where nobody has acted
      (or the projects read failed). Read, never worked out here. */
  act: ProjectTrainAct | null;
}

/** Groups every queue row carrying `mergeWork` into its project's train, in
    first-appearance order, and names each train's head, driver and last act.
    `acts` is each project's stored last act by key; a project missing from it
    has none to show. */
export function mergeTrains(
  queue: readonly QueueEntry[],
  runners: readonly Runner[],
  acts: ReadonlyMap<string, ProjectTrainAct> = new Map(),
): MergeTrain[] {
  const order: string[] = [];
  const rows = new Map<string, QueueEntry[]>();
  for (const row of queue) {
    if (row.issue.mergeWork == null) continue;
    const key = row.issue.projectKey;
    if (!rows.has(key)) {
      rows.set(key, []);
      order.push(key);
    }
    rows.get(key)!.push(row);
  }

  return order.map((projectKey) => {
    const projectRows = rows.get(projectKey)!;
    const head = projectRows.find((r) => r.issue.mergeWork!.kind !== 'hold' && r.issue.mergeWork!.kind !== 'pushback');
    return {
      projectKey,
      rows: projectRows,
      headKey: head?.issue.key ?? null,
      driver: runners.find((r) => r.drives.includes(projectKey))?.name ?? null,
      act: acts.get(projectKey) ?? null,
    };
  });
}

/** What a runner did to a train's ticket, as a phrase that follows "having" or "which last":
    `merged HA-12`, `brought HA-12 current`. A ticket that no longer resolves reads as `a ticket`;
    an act word this build does not know reads as `acted on` so the line still says something true. */
export function actPhrase(act: string, issueKey: string | null): string {
  const ticket = issueKey ?? 'a ticket';
  switch (act) {
    case 'merged':
      return `merged ${ticket}`;
    case 'brought-current':
      return `brought ${ticket} current`;
    case 'pushed-back':
      return `pushed ${ticket} back`;
    case 'opened-pull-request':
      return `opened ${ticket}'s pull request`;
    case 'landed':
      return `landed ${ticket}`;
    default:
      return `acted on ${ticket}`;
  }
}

/** The driver clause a train's row reads, with the last act beside it. The elected driver stays
    the answer to who should drive; the runner that last acted is named beside it, never instead.
    - No act recorded: exactly `trainDriverWords`.
    - The act was the elected driver's: it is named once.
    - Otherwise one sentence names both, or - with nobody elected - the runner that acted. The
      comparison is by name against the election now, not the `elected` flag the act was stored
      with, which may have gone stale. */
export function trainActWords(driver: string | null, act: ProjectTrainAct | null, now: Date): string {
  if (act === null) return trainDriverWords(driver);
  const did = `${actPhrase(act.act, act.issueKey)} ${agoPhrase(act.at, now)}`;
  if (driver === act.runner) return `driven by ${driver}, which last ${did}`;
  if (driver === null) return `no runner is driving it, but ${act.runner} last acted on it, having ${did}`;
  return `elected driver ${driver}, but ${act.runner} last acted on it, having ${did}`;
}

/** The driver clause a train's row reads, matching the tone `runners.ts`'s
    `drivesLabel` already set. */
export function trainDriverWords(driver: string | null): string {
  return driver === null ? 'no runner is driving it' : `driven by ${driver}`;
}
