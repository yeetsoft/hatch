/* The issue page's three pickers - parent, filed from, depends on - offer the
   same candidates they did before HA-3806 took the board's cards away from
   them, once something is typed.

   Before: `pickerRows` over `parentCandidates`, `filedFromCandidates` or
   `dependencyCandidates`, each fed by the whole board. Now: the picker holds
   no candidates, and what it offers is `mergePickerRows` over the go-to
   lookup's answer, through the `accept` filter the page gives it
   (components/IssuePicker.tsx). The old functions are still exported, so the
   comparison runs them against the new path over one seeded board.

   Vitest rather than the browser harness: apps/hatch has no DOM runner, and
   the offers are decided in lib/, which the component only wires.

   The stand-in server matches the way the picker's own rule does. The real
   one matches its own way (stemmed, key and number); this does not claim
   that, only that given the same matches the page keeps and drops the same
   keys. The order is lib/pickerOrder.test.ts's to claim, so only the sets are
   compared. */

import { afterEach, describe, expect, it, vi } from 'vitest';
import { getGoTo } from '../api/client';
import { dependencyCandidates, dependencyLookupFilter } from './dependencies';
import { filedFromCandidates, filedFromLookupFilter } from './filedFrom';
import { matchesPickerQuery } from './issuePicker';
import { parentCandidates, parentLookupFilter } from './parents';
import { lookupView, mergePickerRows } from './pickerLookup';
import { pickerRows } from './pickerOrder';
import type { PickedRow } from './pickerLookup';
import { LEGAL_PARENT_TYPES } from '../types';
import type { GoToAnswer, GoToRowDto, IssueCard, IssueType } from '../types';

const TODO = 1;
const DONE = 9;

const card = (
  key: string,
  type: IssueType,
  parentKey: string | null,
  title: string,
  statusId = TODO,
): IssueCard => ({
  key,
  projectKey: key.split('-')[0],
  type,
  title,
  statusId,
  rank: 1024,
  parentKey,
  readyAt: null,
  dueAt: null,
  openQuestions: 0,
  assignee: null,
  claim: null,
  expedited: false,
  priority: 'normal',
  priorityOwn: 'normal',
  priorityFrom: null,
  preApproval: 'none',
  preApprovalOwn: 'none',
  preApprovalFrom: null,
  localModel: 'none',
  localModelOwn: 'none',
  localModelFrom: null,
  humanWork: 'agent',
  humanWorkOwn: 'inherit',
  humanWorkFrom: null,
  runnerTags: [],
  runnerTagsOwn: [],
  runnerTagsFrom: [],
  dangerousOwn: null,
  dangerous: null,
  dangerousFrom: null,
  omittedRunnersOwn: [],
  omittedRunners: [],
  express: false,
  stalledAt: null,
  stalledWhy: null,
  held: false,
  pullRequestUrl: null,
  onePr: false,
  onePrOwn: null,
  onePrFrom: null,
  createdBy: 'Britta Perry',
  projectPriority: 'normal',
});

/* AER-2 is the issue under test: a story under epic AER-1, waiting on AER-8,
   with a task and a bug under it. AER-5 is its sibling, AER-6 a loose epic
   (closed), AER-7 a reflection, OPS-4 another project's task. */
const cards: IssueCard[] = [
  card('AER-1', 'epic', null, 'Picker epic'),
  card('AER-2', 'story', 'AER-1', 'Picker lookup story'),
  card('AER-3', 'task', 'AER-2', 'Lookup task for the picker'),
  card('AER-4', 'bug', 'AER-2', 'Picker bug', DONE),
  card('AER-5', 'story', 'AER-1', 'Sibling story with a lookup'),
  card('AER-6', 'epic', null, 'Loose picker epic', DONE),
  card('AER-7', 'reflection', null, 'Reflection on lookups'),
  card('AER-8', 'task', null, 'Wave 2 waited on first'),
  card('OPS-4', 'task', null, 'Other project picker task'),
];
const SELF = 'AER-2';
const DEPENDS_ON = ['AER-8'];
const self = cards.find((c) => c.key === SELF)!;

/* The page's own line: the issue, what is above it, what is under it. */
const ownLine = (): IssueCard[] => {
  const byKey = new Map(cards.map((c) => [c.key, c]));
  const line = [self];
  for (let at = self.parentKey; at; at = byKey.get(at)?.parentKey ?? null) line.push(byKey.get(at)!);
  const queue = [SELF];
  while (queue.length > 0) {
    const parent = queue.shift();
    const kids = cards.filter((c) => c.parentKey === parent);
    line.push(...kids);
    queue.push(...kids.map((c) => c.key));
  }
  return line;
};

const rowOf = (c: IssueCard): GoToRowDto => ({
  key: c.key,
  projectKey: c.projectKey,
  number: Number(c.key.split('-')[1]),
  type: c.type,
  title: c.title,
  outOfScope: false,
  statusId: c.statusId,
  statusName: c.statusId === DONE ? 'Done' : 'To Do',
  statusColor: '#888888',
  activityAt: '2026-01-01T00:00:00Z',
});

/* The stand-in server, reached through the real getGoTo. Closed cards are
   answered too: the old board held them. */
const answer = async (query: string): Promise<GoToRowDto[]> => {
  vi.stubGlobal(
    'fetch',
    vi.fn(async (url: string) => {
      const q = new URL(url, 'http://host').searchParams.get('q') ?? '';
      const body: GoToAnswer = { rows: cards.filter((c) => matchesPickerQuery(c, q)).map(rowOf), more: false };
      return new Response(JSON.stringify(body), { status: 200 });
    }),
  );
  return (await getGoTo(query, [])).rows;
};

/* What the picker offers now: the lookup's rows for exactly this text, merged
   with no candidates of the page's own. */
const offeredNow = async (query: string, accept: (row: PickedRow) => boolean): Promise<string[]> => {
  const finished = { query: query.trim(), rows: await answer(query.trim()), failed: false };
  return mergePickerRows([], lookupView(query, finished).rows, accept, query)
    .map((r) => r.key)
    .sort();
};

const sortedKeys = (list: IssueCard[]): string[] => list.map((c) => c.key).sort();

const pickers = {
  parent: {
    before: (q: string) =>
      sortedKeys(pickerRows(parentCandidates(cards, self.projectKey, self.type, SELF), q, self.projectKey)),
    accept: () => parentLookupFilter(self.type, SELF),
  },
  'filed from': {
    before: (q: string) => sortedKeys(pickerRows(filedFromCandidates(cards, SELF), q)),
    accept: () => filedFromLookupFilter(SELF),
  },
  'depends on': {
    before: (q: string) => sortedKeys(pickerRows(dependencyCandidates(cards, SELF, DEPENDS_ON), q)),
    accept: () => dependencyLookupFilter(ownLine(), SELF, DEPENDS_ON),
  },
};

const QUERIES = ['AER', '2', 'picker', 'picker lookup', 'zzz'];

afterEach(() => {
  vi.unstubAllGlobals();
});

describe("the issue page's pickers offer what the board-fed ones did", () => {
  for (const [name, picker] of Object.entries(pickers))
    describe(name, () => {
      for (const query of QUERIES)
        it(`offers the same keys for "${query}"`, async () => {
          expect(await offeredNow(query, picker.accept())).toEqual(picker.before(query));
        });
    });

  it('parent: leaves out itself and every card that is not a legal parent of a story', async () => {
    const legal = LEGAL_PARENT_TYPES[self.type];
    const offered = await offeredNow('AER', pickers.parent.accept());
    expect(offered).not.toContain(SELF);
    for (const c of cards.filter((c) => !legal.includes(c.type))) expect(offered).not.toContain(c.key);
    expect(offered).toEqual(['AER-1', 'AER-6', 'AER-7']);
  });

  it('filed from: leaves out only itself, and keeps descendants and other projects', async () => {
    const offered = await offeredNow('picker', pickers['filed from'].accept());
    expect(offered).not.toContain(SELF);
    expect(offered).toEqual(['AER-1', 'AER-3', 'AER-4', 'AER-6', 'OPS-4']);
  });

  it('depends on: leaves out itself, its ancestor, its descendants and what it waits on', async () => {
    const offered = await offeredNow('AER', pickers['depends on'].accept());
    for (const gone of ['AER-2', 'AER-1', 'AER-3', 'AER-4', 'AER-8']) expect(offered).not.toContain(gone);
    expect(offered).toEqual(['AER-5', 'AER-6', 'AER-7']);
    expect(await offeredNow('picker', pickers['depends on'].accept())).toContain('OPS-4');
  });

  it('offers nothing until something is typed', () => {
    expect(lookupView('', null).rows).toEqual([]);
    expect(lookupView('   ', null).rows).toEqual([]);
  });

  it('every query but "zzz" finds something in some picker, so no case compares two empty lists', async () => {
    for (const query of QUERIES.filter((q) => q !== 'zzz')) {
      const offers = await Promise.all(Object.values(pickers).map((p) => offeredNow(query, p.accept())));
      expect(offers.some((offered) => offered.length > 0)).toBe(true);
    }
    for (const p of Object.values(pickers)) expect(await offeredNow('zzz', p.accept())).toEqual([]);
  });
});
