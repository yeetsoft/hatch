import { describe, expect, it } from 'vitest';
import { awaitingHuman, humanWorkBeneath } from './awaitsHuman';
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

  it('is empty for no cards', () => {
    expect(awaiting([])).toEqual([]);
  });
});

const beneath = (cards: IssueCard[], key: string) => humanWorkBeneath(cards, statuses, key).map((c) => c.key);

describe('humanWorkBeneath', () => {
  it('finds a human task under an agent story under an agent epic', () => {
    const cards = [card('E', TODO, null), card('S', TODO, 'E'), card('T', TODO, 'S', 'human')];
    expect(beneath(cards, 'E')).toEqual(['T']);
  });

  it('returns a human story alone, and its tasks when asked by the story', () => {
    const cards = [
      card('E', TODO, null),
      card('S', TODO, 'E', 'human'),
      card('T1', TODO, 'S', 'human'),
      card('T2', TODO, 'S', 'human'),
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
    expect(beneath([card('E', TODO, null), card('S', DONE, 'E'), card('T', TODO, 'S', 'human')], 'E')).toEqual(['T']);
    expect(beneath([card('E', TODO, null), card('S', DONE, 'E', 'human'), card('T', TODO, 'S', 'human')], 'E')).toEqual(['T']);
  });

  it('does not return local work', () => {
    expect(beneath([card('E', TODO, null), card('T', TODO, 'E', 'local')], 'E')).toEqual([]);
  });

  it('returns cards in the order given, not the order the walk met them', () => {
    const cards = [
      card('E', TODO, null),
      card('S2', TODO, 'E'),
      card('T2', TODO, 'S2', 'human'),
      card('T1', TODO, 'E', 'human'),
    ];
    expect(beneath(cards, 'E')).toEqual(['T2', 'T1']);
  });

  it('is empty for an unknown key and for a parent cycle of agent cards', () => {
    expect(beneath([card('E', TODO, null), card('T', TODO, 'E', 'human')], 'GONE')).toEqual([]);
    expect(beneath([card('A', TODO, 'B'), card('B', TODO, 'A')], 'A')).toEqual([]);
  });
});
