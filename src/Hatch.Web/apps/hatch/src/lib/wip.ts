/* The WIP section, apart from the page that draws it - the way lib/runners.ts
   is apart from the Runners page. Two halves live here: the Statuses page's
   checkbox and limit field below, and the board's band and drop preview
   further down.

   Pure functions taking the section and the board's statuses rather than
   reading either off a hook, so a toggle or a limit edit is a computation the
   page can test without a server. */

import type { IssueCard, IssueType, Status, Wip, WipSection, WipSlice, WipSliceSetting } from '../types';

/** Why a column's box is disabled, or null when it may be ticked.

    Deferred and terminal are refused by the server the same way - see
    WipController - and the title here is why, not a repeat of the server's
    sentence: the box is disabled before a request is ever sent, so nobody
    reads the refusal at all. */
export function wipBlocked(status: Status): string | null {
  if (status.isDeferred) return 'Deferred columns are shelved work, never work in progress';
  if (status.isTerminal) return 'Done columns are shipped work, never work in progress';
  return null;
}

/** Why a column's Agent files box is disabled, or null when it may be
    ticked - the same two reasons wipBlocked gives, read against the
    question this flag asks instead: not "in progress" but "born here". */
export function agentFilesBlocked(status: Status): string | null {
  if (status.isDeferred) return 'Deferred columns are shelved work, never where new work is born';
  if (status.isTerminal) return 'Done columns are shipped work, never where new work is born';
  return null;
}

/** Why a column's Code written here box is disabled, or null when it may be
    ticked - the same two reasons wipBlocked gives, read against the
    question this flag asks instead: not "in progress" but "where code is
    written". */
export function implementationBlocked(status: Status): string | null {
  if (status.isDeferred) return 'Deferred columns are shelved work, never where code is written';
  if (status.isTerminal) return 'Done columns are shipped work, never where code is written';
  return null;
}

/** Why a column's Protected box is disabled, or null when it may be ticked -
    the same two reasons wipBlocked gives, read against this flag's own
    question: not "in progress" but "who may move work in". */
export function protectedBlocked(status: Status): string | null {
  if (status.isDeferred) return 'Deferred columns are shelved work, never protected';
  if (status.isTerminal) return 'Done columns are shipped work, never protected';
  return null;
}

/** Why a column's Merges PR box is disabled, or null when it may be ticked -
    the same two reasons above, plus the one this flag adds on top: it may
    not be ticked until Protected is. */
export function mergesPullRequestBlocked(status: Status): string | null {
  if (status.isDeferred) return 'Deferred columns are shelved work, never merged';
  if (status.isTerminal) return 'Done columns are shipped work, never merged';
  if (!status.isProtected) return 'Tick Protected first';
  return null;
}

/** The next `statusIds` after ticking or unticking one column - in board
    order, which is the order `statuses` already holds. */
export function toggled(section: WipSection, statuses: Status[], id: number, on: boolean): number[] {
  const wanted = new Set(section.statusIds);
  if (on) wanted.add(id);
  else wanted.delete(id);
  return statuses.filter((s) => wanted.has(s.id)).map((s) => s.id);
}

/** What a slice's limit field shows: blank for no limit, `3x` for a multiple
    of runners, the number otherwise. */
export function limitDraft(slice: WipSliceSetting): string {
  if (slice.perRunner !== null) return `${slice.perRunner}x`;
  return slice.limit === null ? '' : String(slice.limit);
}

/** How a multiple was reached, `3 × 10 runners` - the server's own wording
    (`Wip.Sentence`), so a band, the CLI and a refusal agree. Null for a plain
    number. */
export function multipleAside(slice: { perRunner: number | null; runners: number | null }): string | null {
  if (slice.perRunner === null || slice.runners === null) return null;
  return `${slice.perRunner} × ${slice.runners} ${slice.runners === 1 ? 'runner' : 'runners'}`;
}

/** The field, trimmed, as the wire's `limit`/`epicLimit` - blank clears it. */
export function limitRequest(draft: string): string {
  return draft.trim();
}

/** What an epic's "Stories at once" field shows: blank for unset, the number
    otherwise. Bare rather than WipSliceSetting-shaped, like `limitDraft`
    above: an epic's limit is not a slice of the board. */
export function wipLimitDraft(limit: number | null): string {
  return limit === null ? '' : String(limit);
}

/** The field, trimmed, as the wire's `limit` - blank clears it to no
    limit. */
export function wipLimitRequest(draft: string): string {
  return draft.trim();
}

/** What the WIP-limit field is called for a type: an ambition runs epics, a
    work ticket runs children, and the rest that have one (an epic, a
    reflection) run stories. */
export function wipLimitLabel(type: IssueType): string {
  if (type === 'ambition') return 'Epics at once';
  return type === 'work' ? 'Children at once' : 'Stories at once';
}

/** What a blank WIP-limit field means for a type: an unset ambition runs one
    epic at a time (the controller and PassFold both read it as `?? 1`); an
    epic or a reflection runs with no limit at all. */
export function wipLimitHint(type: IssueType): string {
  return type === 'ambition' ? 'Blank means one at a time.' : 'Blank means no limit.';
}

/** The placeholder a blank WIP-limit field shows: an ambition's unset value
    reads as 1, shown as a placeholder rather than drafted into the value -
    typing nothing must still clear the field on the wire. */
export function wipLimitPlaceholder(type: IssueType): string | undefined {
  return type === 'ambition' ? '1' : undefined;
}

/** How a set of issue types reads in a sentence - `stories and bugs`, `epics`.
    Mirrors Hatch.Contracts.TypeWords.Plural. */
export function plural(types: IssueType[]): string {
  return join(types.map(pluralOne));
}

/** How a WIP slice reads: its types' plurals, then `work tickets` where it
    counts stories and `work tickets with children` where it counts epics.
    Mirrors Hatch.Contracts.TypeWords.Slice. */
export function sliceWords(types: IssueType[]): string {
  const words = types.map(pluralOne);
  if (types.includes('story')) words.push('work tickets');
  if (types.includes('epic')) words.push('work tickets with children');
  return join(words);
}

function pluralOne(type: IssueType): string {
  return type.endsWith('y') ? `${type.slice(0, -1)}ies` : `${type}s`;
}

function join(words: string[]): string {
  if (words.length === 0) return 'issues';
  if (words.length === 1) return words[0];
  if (words.length === 2) return `${words[0]} and ${words[1]}`;
  return `${words.slice(0, -1).join(', ')}, and ${words[words.length - 1]}`;
}

/** How tight a slice reads: room for two or more, room for one, none left,
    or already past it. */
export type Tightness = 'room' | 'tight' | 'full' | 'over';

/** One band's worth of columns: a run of adjacent WIP columns among the
    board's drawn ones, `start` its index among them. */
export interface WipRun {
  start: number;
  statusIds: number[];
}

/**
 * Each contiguous run of WIP columns in `columns` - the board's own drawn
 * order, deferred columns already gone - so a section split by a column
 * outside it comes back as two runs sharing one meter, and a deferred column
 * between two WIP ones (never drawn) does not split anything. No runs at all
 * where there is no section, or where no slice has a limit: no limit, no
 * band.
 */
export function runs(columns: Status[], wip: Wip | null): WipRun[] {
  if (!wip || !wip.slices.some((s) => s.limit !== null)) return [];
  const counted = new Set(wip.statusIds);

  const found: WipRun[] = [];
  let current: WipRun | null = null;
  columns.forEach((status, at) => {
    if (!counted.has(status.id)) {
      current = null;
      return;
    }
    if (!current) {
      current = { start: at, statusIds: [] };
      found.push(current);
    }
    current.statusIds.push(status.id);
  });

  return found;
}

/** How tight a load against a limit reads: two or more left is room, one left
    is tight, none left is full, and past it is over. */
export function tightness(load: number, limit: number): Tightness {
  const left = limit - load;
  if (left >= 2) return 'room';
  if (left === 1) return 'tight';
  if (left === 0) return 'full';
  return 'over';
}

const TIGHTNESS_ORDER: Tightness[] = ['room', 'tight', 'full', 'over'];

/** The tightest reading among the slices that have a limit, or null where
    none does. */
export function tightest(wip: Wip, loads: number[]): Tightness | null {
  let worst: Tightness | null = null;
  wip.slices.forEach((slice, i) => {
    if (slice.limit === null) return;
    const t = tightness(loads[i], slice.limit);
    if (worst === null || TIGHTNESS_ORDER.indexOf(t) > TIGHTNESS_ORDER.indexOf(worst)) worst = t;
  });
  return worst;
}

/** The type the WIP section counts an issue as: `work` is an `epic` with
    children and a `story` with none. Mirrors
    Hatch.Contracts.IssueTypeKinds.RunsAs. */
export function runsAs(type: IssueType, hasChildren: boolean): IssueType {
  if (type !== 'work') return type;
  return hasChildren ? 'epic' : 'story';
}

/**
 * The load each slice's band draws, one entry per slice: one more than the
 * slice holds while a card it counts sits outside the section, mid-drag -
 * the slice's own load otherwise. `card` is the one being dragged or just
 * dropped; null leaves every slice at rest.
 */
export function preview(wip: Wip, card: IssueCard | null): number[] {
  const type = card && runsAs(card.type, card.hasChildren ?? false);
  return wip.slices.map((slice) =>
    card && type && slice.types.includes(type) && !wip.statusIds.includes(card.statusId) ? slice.load + 1 : slice.load,
  );
}

/** What a slice's parenthetical says about work outside the section: the
    claimed-inbound half, the parked half, or both, comma-joined - null where
    neither applies. */
export function parkedWords(slice: WipSlice): string | null {
  const words: string[] = [];
  if (slice.claimedInbound > 0) words.push(`${slice.claimedInbound} on the way`);
  if (slice.parked > 0) words.push(`${slice.parked} exempt`);
  return words.length > 0 ? words.join(', ') : null;
}

/** How many of a slice's `parked` issues the reader cannot see, past the
    ones named in `parkedIssues`. */
export function parkedHidden(slice: WipSlice): number {
  return Math.max(0, slice.parked - slice.parkedIssues.length);
}

/** One band part's worth of a limited slice: the prefix ("" for the first
    slice, its slice words otherwise), the load and limit, the
    parenthetical words (if any) and the tightness word. */
export interface MeterPart {
  slice: WipSlice;
  prefix: string;
  load: number;
  limit: number;
  words: string | null;
  state: string;
}

/** One entry per limited slice, in the band's own order. */
export function meterParts(wip: Wip, loads: number[]): MeterPart[] {
  return wip.slices
    .map((slice, i) => ({ slice, load: loads[i], prefix: i > 0 ? `${sliceWords(slice.types)} ` : '' }))
    .filter(({ slice }) => slice.limit !== null)
    .map(({ slice, load, prefix }) => {
      const limit = slice.limit!;
      const state = load > limit ? ' · over' : load === limit ? ' · full' : '';
      const words = [multipleAside(slice), parkedWords(slice)].filter((w): w is string => w !== null);
      return { slice, prefix, load, limit, words: words.length > 0 ? words.join(', ') : null, state };
    });
}

/** The band's text: `WIP 3 of 5 · epics and work tickets with children 1 of 2`,
    with how a multiple was reached (`3 × 10 runners`), the claimed-inbound and
    parked counts and the tightness word appended per slice where they apply.
    Every part after the first is prefixed with its own slice words, so a
    section with only the epic slice limited reads `WIP epics and work tickets
    with children 1 of 2`. `loads` may hold the preview rather than each
    slice's own load - the wording follows whichever it is given. */
export function meterText(wip: Wip, loads: number[]): string {
  const parts = meterParts(wip, loads).map(
    ({ prefix, load, limit, words, state }) => `${prefix}${load} of ${limit}${words ? ` (${words})` : ''}${state}`,
  );

  return `WIP ${parts.join(' · ')}`;
}
