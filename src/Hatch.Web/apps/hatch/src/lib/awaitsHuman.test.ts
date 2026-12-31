import { describe, expect, it } from 'vitest';
import { aboveHumanWork, awaitingHuman, humanWorkBeneath } from './awaitsHuman';
import type { HumanWork, IssueCard, Status } from '../types';

const TODO = 1;
const DOING = 2;
const DONE = 3;
const DROPPED = 4;
const SHELVED = 5;

const statuses: Status[] = [
  { id: TODO, name: 'To Do', sortOrder: 1, isTerminal: false, isDeferred: false, isWip: false, expressSkips: false, parentPulls: false, agentFiles: false, isImplementation: false, isProtected: false, mergesPullRequest: false, runnerTags: [], color: '#888888' },
  { id: DOING, name: 'In Progress', sortOrder: 2, isTerminal: false, isDeferred: false, isWip: false, expressSkips: false, parentPulls: false, agentFiles: false, isImplementation: false, isProtected: false, mergesPullRequest: false, runnerTags: [], color: '#888888' },
  { id: DONE, name: 'Done', sortOrder: 3, isTerminal: true, isDeferred: false, isWip: false, expressSkips: false, parentPulls: false, agentFiles: false, isImplementation: false, isProtected: false, mergesPullRequest: false, runnerTags: [], color: '#888888' },
  { id: DROPPED, name: "Won't Do", sortOrder: 4, isTerminal: true, isDeferred: false, isWip: false, expressSkips: false, parentPulls: false, agentFiles: false, isImplementation: false, isProtected: false, mergesPullRequest: false, runnerTags: [], color: '#888888' },
  { id: SHELVED, name: 'Deferred', sortOrder: 5, isTerminal: false, isDeferred: true, isWip: false, expressSkips: false, parentPulls: false, agentFiles: false, isImplementation: false, isProtected: false, mergesPullRequest: false, runnerTags: [], color: '#888888' },
];

const card = (key: string, statusId: number, parentKey: string | null, humanWork: HumanWork = 'agent'): IssueCard => ({
  key,
  projectKey: 'AER',
  type: 'task',
  title: `${key} title`,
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
  humanWork,
  humanWorkOwn: 'inherit',
  humanWorkFrom: null,
  // Open human work is ready unless a case says otherwise; anything else carries no state.
  humanWorkState:
    humanWork === 'human' && statusId !== DONE && statusId !== DROPPED && statusId !== SHELVED
      ? { ready: true, startsAt: null, waitsOn: [], waitsOnFrom: null, waitsOnBeyondScope: false }
      : null,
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

/** An open human-work card as the server sends it: ready, or waiting on a ticket. */
const ready = (key: string, statusId: number, parentKey: string | null): IssueCard => ({
  ...card(key, statusId, parentKey, 'human'),
  humanWorkState: { ready: true, startsAt: null, waitsOn: [], waitsOnFrom: null, waitsOnBeyondScope: false },
});
const blocked = (key: string, statusId: number, parentKey: string | null): IssueCard => ({
  ...card(key, statusId, parentKey, 'human'),
  humanWorkState: { ready: false, startsAt: null, waitsOn: ['AER-9'], waitsOnFrom: null, waitsOnBeyondScope: false },
});

const awaiting = (cards: IssueCard[]) => [...awaitingHuman(cards, statuses)].sort();

describe('awaitingHuman', () => {
  it('marks the epic and the story between it and a human grandchild', () => {
    const cards = [card('E', TODO, null), card('S', TODO, 'E'), card('T', TODO, 'S', 'human')];
    expect(awaiting(cards)).toEqual(['E', 'S']);
  });

  it('marks nothing when the human card is done', () => {
    const cards = [card('E', TODO, null), card('T', DONE, 'E', 'human')];
    expect(awaiting(cards)).toEqual([]);
  });

  it('marks nothing when the human card is won\'t-do or deferred', () => {
    const cards = [card('E', TODO, null), card('A', DROPPED, 'E', 'human'), card('B', SHELVED, 'E', 'human')];
    expect(awaiting(cards)).toEqual([]);
  });

  it('never marks a human card, even above another human card', () => {
    const cards = [card('E', TODO, null), card('S', TODO, 'E', 'human'), card('T', TODO, 'S', 'human')];
    expect(awaiting(cards)).toEqual(['E']);
  });

  it('marks an agent card under human work only by its own human child', () => {
    const cards = [card('E', TODO, null, 'human'), card('S', TODO, 'E'), card('T', TODO, 'S')];
    expect(awaiting(cards)).toEqual([]);
    expect(awaiting([...cards, card('U', TODO, 'S', 'human')])).toEqual(['S']);
  });

  it('does not count a local descendant', () => {
    const cards = [card('E', TODO, null), card('T', TODO, 'E', 'local')];
    expect(awaiting(cards)).toEqual([]);
  });

  it('marks a local ancestor and an agent ancestor', () => {
    const cards = [card('E', TODO, null, 'local'), card('S', DOING, 'E'), card('T', TODO, 'S', 'human')];
    expect(awaiting(cards)).toEqual(['E', 'S']);
  });

  it('does not mark a done ancestor, but climbs through it to the epic above', () => {
    const cards = [card('E', TODO, null), card('S', DONE, 'E'), card('T', TODO, 'S', 'human')];
    expect(awaiting(cards)).toEqual(['E']);
  });

  it('ends the climb at a parent the board does not hold', () => {
    const cards = [card('S', TODO, 'GONE'), card('T', TODO, 'S', 'human')];
    expect(awaiting(cards)).toEqual(['S']);
  });

  it('terminates on a parent cycle', () => {
    const cards = [card('A', TODO, 'B'), card('B', TODO, 'A'), card('T', TODO, 'A', 'human')];
    expect(awaiting(cards)).toEqual(['A', 'B']);
  });

  it('rings nothing while all the human work beneath is blocked, and rings once one is ready', () => {
    const blocked = (key: string) => {
      const human = card(key, TODO, 'S', 'human');
      return { ...human, humanWorkState: { ...human.humanWorkState!, ready: false, waitsOn: ['AER-9'] } };
    };
    const above = [card('E', TODO, null), card('S', TODO, 'E')];
    expect(awaiting([...above, blocked('T'), blocked('U')])).toEqual([]);
    expect(awaiting([...above, blocked('T'), card('U', TODO, 'S', 'human')])).toEqual(['E', 'S']);
  });

  it('is empty for no cards', () => {
    expect(awaiting([])).toEqual([]);
  });
});

const beneath = (cards: IssueCard[], key: string) => humanWorkBeneath(cards, statuses, key).map((c) => c.key);

describe('humanWorkBeneath', () => {
  it('finds a human task under an agent story under an agent epic', () => {
    const cards = [card('E', TODO, null), card('S', TODO, 'E'), ready('T', TODO, 'S')];
    expect(beneath(cards, 'E')).toEqual(['T']);
  });

  it('stops at the first ready ticket on each path, and finds a story\'s tasks when asked by the story', () => {
    const cards = [
      card('E', TODO, null),
      ready('S', TODO, 'E'),
      ready('T1', TODO, 'S'),
      ready('T2', TODO, 'S'),
    ];
    expect(beneath(cards, 'E')).toEqual(['S']);
    expect(beneath(cards, 'S')).toEqual(['T1', 'T2']);
  });

  it('skips a done, won\'t-do or deferred human card', () => {
    const cards = [
      card('E', TODO, null),
      card('A', DONE, 'E', 'human'),
      card('B', DROPPED, 'E', 'human'),
      card('C', SHELVED, 'E', 'human'),
    ];
    expect(beneath(cards, 'E')).toEqual([]);
  });

  it('walks through a settled card to the open human work under it', () => {
    expect(beneath([card('E', TODO, null), card('S', DONE, 'E'), ready('T', TODO, 'S')], 'E')).toEqual(['T']);
    expect(beneath([card('E', TODO, null), card('S', DONE, 'E', 'human'), ready('T', TODO, 'S')], 'E')).toEqual(['T']);
  });

  it('finds a ready task under a blocked story', () => {
    expect(beneath([card('E', TODO, null), blocked('S', TODO, 'E'), ready('T', TODO, 'S')], 'E')).toEqual(['T']);
  });

  it('is empty where all the human work is blocked', () => {
    const cards = [card('E', TODO, null), blocked('S', TODO, 'E'), blocked('T', TODO, 'S'), blocked('U', TODO, 'E')];
    expect(beneath(cards, 'E')).toEqual([]);
  });

  it('does not return local work', () => {
    expect(beneath([card('E', TODO, null), card('T', TODO, 'E', 'local')], 'E')).toEqual([]);
  });

  it('returns cards in the order given, not the order the walk met them', () => {
    const cards = [
      card('E', TODO, null),
      card('S2', TODO, 'E'),
      ready('T2', TODO, 'S2'),
      ready('T1', TODO, 'E'),
    ];
    expect(beneath(cards, 'E')).toEqual(['T2', 'T1']);
  });

  it('is empty for an unknown key and for a parent cycle of agent cards', () => {
    expect(beneath([card('E', TODO, null), ready('T', TODO, 'E')], 'GONE')).toEqual([]);
    expect(beneath([card('A', TODO, 'B'), card('B', TODO, 'A')], 'A')).toEqual([]);
  });
});

const above = (cards: IssueCard[]) => [...aboveHumanWork(cards, statuses)].sort();

describe('aboveHumanWork', () => {
  it('marks every ancestor of an open human task', () => {
    const cards = [card('E', TODO, null), card('S', TODO, 'E'), ready('T', TODO, 'S')];
    expect(above(cards)).toEqual(['E', 'S']);
  });

  it('marks a done story above an open human task', () => {
    const cards = [card('E', TODO, null), card('S', DONE, 'E'), ready('T', TODO, 'S')];
    expect(above(cards)).toEqual(['E', 'S']);
  });

  it('marks a human story above a human task', () => {
    const cards = [card('E', TODO, null), ready('S', TODO, 'E'), ready('T', TODO, 'S')];
    expect(above(cards)).toEqual(['E', 'S']);
  });

  it('marks nothing above blocked work alone', () => {
    expect(above([card('E', TODO, null), blocked('S', TODO, 'E'), blocked('T', TODO, 'S')])).toEqual([]);
  });

  it('marks a blocked story above a ready task', () => {
    expect(above([card('E', TODO, null), blocked('S', TODO, 'E'), ready('T', TODO, 'S')])).toEqual(['E', 'S']);
  });

  it('marks nothing for done, won\'t-do, deferred or local human cards', () => {
    const cards = [
      card('E', TODO, null),
      card('A', DONE, 'E', 'human'),
      card('B', DROPPED, 'E', 'human'),
      card('C', SHELVED, 'E', 'human'),
      card('D', TODO, 'E', 'local'),
    ];
    expect(above(cards)).toEqual([]);
  });

  it('does not mark the human card itself, or a sibling', () => {
    const cards = [card('E', TODO, null), ready('T', TODO, 'E'), card('U', TODO, 'E')];
    expect(above(cards)).toEqual(['E']);
  });

  it('ends the climb at a parent the board does not hold', () => {
    const cards = [card('S', TODO, 'GONE'), ready('T', TODO, 'S')];
    expect(above(cards)).toEqual(['S']);
  });

  it('terminates on a parent cycle', () => {
    const cards = [card('A', TODO, 'B'), card('B', TODO, 'A'), ready('T', TODO, 'A')];
    expect(above(cards)).toEqual(['A', 'B']);
  });

  it('is empty for no cards', () => {
    expect(above([])).toEqual([]);
  });

  it('agrees with humanWorkBeneath for every card in a spread of trees', () => {
    const cards = [
      card('E', TODO, null),
      card('S1', DONE, 'E'),
      ready('T1', TODO, 'S1'),
      ready('S2', TODO, 'E'),
      ready('T2', TODO, 'S2'),
      card('S3', TODO, 'E'),
      card('T3', DONE, 'S3', 'human'),
      card('T4', SHELVED, 'S3', 'human'),
      card('T5', TODO, 'S3', 'local'),
      card('S4', DOING, 'E', 'local'),
      card('T6', TODO, 'S4'),
      card('S5', TODO, 'E'),
      blocked('T7', TODO, 'S5'),
      blocked('S6', TODO, 'E'),
      ready('T8', TODO, 'S6'),
      card('O', TODO, null),
      ready('P', TODO, 'O'),
      ready('Q', TODO, 'GONE'),
    ];
    const marked = aboveHumanWork(cards, statuses);
    for (const c of cards) {
      expect(marked.has(c.key), c.key).toBe(humanWorkBeneath(cards, statuses, c.key).length > 0);
    }
  });
});

describe('parked human work', () => {
  const parked = { pause: 'own', from: null, since: '2026-01-01T00:00:00Z', by: null } as const;
  const epic = card('AER-1', DOING, null);
  // The server reads parked work as not ready.
  const story = { ...blocked('AER-2', TODO, 'AER-1'), parked };
  const task = ready('AER-3', TODO, 'AER-2');

  it('marks nothing and is never named below', () => {
    expect([...awaitingHuman([epic, story], statuses)]).toEqual([]);
    expect(humanWorkBeneath([epic, story], statuses, 'AER-1')).toEqual([]);
    expect([...aboveHumanWork([epic, story], statuses)]).toEqual([]);
  });

  it('is still walked through to work that is not parked', () => {
    expect([...awaitingHuman([epic, story, task], statuses)]).toEqual(['AER-1']);
    expect(humanWorkBeneath([epic, story, task], statuses, 'AER-1')).toEqual([task]);
  });
});
