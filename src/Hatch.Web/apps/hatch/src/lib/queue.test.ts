import { describe, expect, it } from 'vitest';
import {
  anyAboveNormal,
  anyClaimed,
  flowBand,
  flowSentence,
  isBlocked,
  needsPerson,
  isRefusedRunner,
  mergeTrains,
  queueCard,
  queueMarker,
  queueTally,
  queueWords,
  actPhrase,
  takersWords,
  trainActWords,
  trainDriverWords,
} from './queue';
import { HttpError } from './errors';
import type {
  BuildCheck,
  Issue,
  IssueCard,
  IssueClaim,
  MergeCheck,
  ProjectTrainAct,
  QueueEntry,
  Runner,
  Status,
} from '../types';

const status = (over: Partial<Status> = {}): Status => ({
  id: 1,
  name: 'To Do',
  sortOrder: 0,
  isTerminal: false,
  isDeferred: false,
  isWip: true,
  expressSkips: false,
  parentPulls: false,
  agentFiles: false,
  isImplementation: false,
  isProtected: false,
  mergesPullRequest: false,
  runnerTags: [],
  color: '#888888',
  ...over,
});

const issue = (over: Partial<Issue> = {}): Issue => ({
  key: 'AER-1',
  projectId: 1,
  projectKey: 'AER',
  type: 'task',
  title: 'A task',
  description: '',
  specification: '',
  statusId: 1,
  rank: 0,
  parentKey: null,
  childKeys: [],
  dependsOnKeys: [],
  dependentKeys: [],
  readyAt: null,
  dueAt: null,
  pullRequestUrl: null,
  onePr: false,
  onePrOwn: null,
  onePrFrom: null,
  onePrEnforced: false,
  releaseNote: null,
  modelOverride: null,
  effortOverride: null,
  planningModel: null,
  planningEffort: null,
  planningPickBy: null,
  codingModel: null,
  codingEffort: null,
  codingPickBy: null,
  assignee: null,
  createdBy: 'Britta Perry',
  createdAt: '2026-09-09T12:00:00Z',
  updatedAt: '2026-09-09T12:00:00Z',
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
  stallResumeSeconds: 0,
  mergeChecks: [],
  buildChecks: [],
  wipLimit: null,
  descriptionWrittenBy: null,
  specificationWrittenBy: null,
  descriptionWrittenByKind: null,
  specificationWrittenByKind: null,
  ...over,
});

const claim = (over: Partial<IssueClaim> = {}): IssueClaim => ({
  claimedBy: 'hatch',
  runner: 'Jeff Winger',
  claimedAt: new Date().toISOString(),
  heartbeatAt: new Date().toISOString(),
  chatter: null,
  chatterAt: null,
  ttlSeconds: 300,
  stallLapseSeconds: 600,
  ...over,
});

const mergeCheck = (over: Partial<MergeCheck> = {}): MergeCheck => ({
  remote: 'git@forge.example:owner/repo.git',
  canonical: 'forge.example/owner/repo',
  trunk: 'main',
  trunkSha: '1'.repeat(40),
  verdict: 'conflicted',
  branch: 'aer-1-thing',
  branchSha: '2'.repeat(40),
  files: ['a.cs'],
  holdsTrunk: false,
  checkedAt: '2026-09-09T12:00:00Z',
  runner: 'box:/work/repo',
  checkedBy: 'runner',
  playbookFilePath: null,
  dependencyFilePath: null,
  ...over,
});

const buildCheck = (over: Partial<BuildCheck> = {}): BuildCheck => ({
  remote: 'git@forge.example:owner/repo.git',
  canonical: 'forge.example/owner/repo',
  branch: 'aer-1-thing',
  sha: '2'.repeat(40),
  shaSince: '2026-09-09T12:00:00Z',
  verdict: 'failed',
  failing: [{ name: 'api', url: null }],
  pushedByIncrement: false,
  checkedAt: '2026-09-09T12:00:00Z',
  runner: 'box:/work/repo',
  checkedBy: 'runner',
  ...over,
});

const entry = (over: Partial<QueueEntry> = {}): QueueEntry => ({
  issue: issue(),
  fromStatus: status(),
  toStatus: status({ id: 2, name: 'In Progress' }),
  blocked: null,
  kind: 'advance',
  hop: false,
  hopKind: null,
  hopUnder: null,
  clearNote: null,
  model: null,
  deniedTools: null,
  blockedKind: null,
  deadlocked: false,
  ...over,
});

const card = (over: Partial<IssueCard> = {}): IssueCard => ({
  key: 'AER-1',
  projectKey: 'AER',
  type: 'task',
  title: 'A task',
  statusId: 1,
  rank: 0,
  parentKey: null,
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
  ...over,
});

describe('queueWords', () => {
  it('says the block, verbatim, before anything else', () => {
    const row = entry({
      blocked: 'waiting on a dependency',
      clearNote: 'should never be read',
      kind: 'conflicts',
    });

    expect(queueWords(row)).toBe('waiting on a dependency');
  });

  it('says a clear note with a plain hyphen, not an em dash', () => {
    const row = entry({ clearNote: 'something cleared' });

    expect(queueWords(row)).toBe('clear for To Do -> In Progress - something cleared');
  });

  it('pins the real lapsed-stall wording the server sends', () => {
    const row = entry({ clearNote: 'its stall question lapsed after 5 minutes untouched' });

    expect(queueWords(row)).toBe(
      'clear for To Do -> In Progress - its stall question lapsed after 5 minutes untouched',
    );
  });

  it('names the trunk of a conflict dispatch', () => {
    const row = entry({
      kind: 'conflicts',
      issue: issue({ mergeChecks: [mergeCheck({ trunk: 'release/2026.09' })] }),
    });

    expect(queueWords(row)).toBe('resolving conflicts with release/2026.09');
  });

  it('says "the trunk" for a conflict dispatch with no conflicted check named', () => {
    const row = entry({ kind: 'conflicts', issue: issue({ mergeChecks: [] }) });

    expect(queueWords(row)).toBe('resolving conflicts with the trunk');
  });

  it('names the failing checks of a build dispatch', () => {
    const row = entry({
      kind: 'build',
      issue: issue({
        buildChecks: [buildCheck({ failing: [{ name: 'api', url: null }, { name: 'CI', url: null }] })],
      }),
    });

    expect(queueWords(row)).toBe('fixing its failing build (api, CI)');
  });

  it('says the bare sentence for a build dispatch with nothing named', () => {
    const row = entry({
      kind: 'build',
      issue: issue({ buildChecks: [buildCheck({ failing: [] })] }),
    });

    expect(queueWords(row)).toBe('fixing its failing build');
  });

  it('says express for a hop with no hopKind named', () => {
    const row = entry({ hop: true, hopKind: null });

    expect(queueWords(row)).toBe('-> In Progress  (express, no session)');
  });

  it('says parent pulled for a parent hop', () => {
    const row = entry({ hop: true, hopKind: 'parent' });

    expect(queueWords(row)).toBe('-> In Progress  (parent pulled, no session)');
  });

  it('says epic for an epic hop', () => {
    const row = entry({ hop: true, hopKind: 'epic' });

    expect(queueWords(row)).toBe('-> In Progress  (epic, no session)');
  });

  it('says under the epic for an under hop', () => {
    const row = entry({ hop: true, hopKind: 'under', hopUnder: 'HA-86' });

    expect(queueWords(row)).toBe('-> In Progress  (under HA-86, no session)');
  });

  it('says approved in advance for an approve hop', () => {
    const row = entry({ hop: true, hopKind: 'approve' });

    expect(queueWords(row)).toBe('-> In Progress  (approved in advance, no session)');
  });

  it('says closed in advance for a close hop', () => {
    const row = entry({ hop: true, hopKind: 'close' });

    expect(queueWords(row)).toBe('-> In Progress  (closed in advance, no session)');
  });

  it('says a plain arrow for an ordinary advance', () => {
    const row = entry();

    expect(queueWords(row)).toBe('-> In Progress');
  });

  it('says "?" where there is nowhere to go', () => {
    const row = entry({ toStatus: null });

    expect(queueWords(row)).toBe('-> ?');
  });

  it('adds the lone taker after the arrow, in a second parenthesis', () => {
    const row = entry({ takers: ['host:/a'] });

    expect(queueWords(row)).toBe('-> In Progress  (only host:/a can take this)');
  });

  it('adds why no live runner can take a clear row', () => {
    const row = entry({
      takers: [],
      untaken: [
        { runner: 'host:/a', reason: 'busy' },
        { runner: 'host:/b', reason: 'omitted' },
      ],
    });

    expect(queueWords(row)).toBe('-> In Progress  (no live runner can take this: host:/a: busy; host:/b: omitted)');
  });

  it('adds nothing for two takers or a row not judged', () => {
    expect(queueWords(entry({ takers: ['host:/a', 'host:/b'] }))).toBe('-> In Progress');
    expect(queueWords(entry({ takers: null }))).toBe('-> In Progress');
  });

  it('leaves a blocked row with no takers judged as it was', () => {
    const row = entry({ blocked: 'waiting on a dependency', takers: null });

    expect(queueWords(row)).toBe('waiting on a dependency');
  });

  it('keeps a hop\'s own parenthesis and puts the takers after it', () => {
    const row = entry({ hop: true, takers: ['host:/a'] });

    expect(queueWords(row)).toBe('-> In Progress  (express, no session)  (only host:/a can take this)');
  });
});

describe('takersWords', () => {
  it('names the one runner that can take it', () => {
    expect(takersWords(entry({ takers: ['host:/a'] }))).toBe('only host:/a can take this');
  });

  it('names every live runner that cannot, with its reason, when none can', () => {
    const row = entry({
      takers: [],
      untaken: [
        { runner: 'host:/a', reason: 'busy' },
        { runner: 'host:/b', reason: 'omitted' },
      ],
    });

    expect(takersWords(row)).toBe('no live runner can take this: host:/a: busy; host:/b: omitted');
  });

  it('leaves no trailing colon when none can and no reason came with it', () => {
    expect(takersWords(entry({ takers: [], untaken: [] }))).toBe('no live runner can take this');
    expect(takersWords(entry({ takers: [], untaken: null }))).toBe('no live runner can take this');
  });

  it('says nothing for two or more takers', () => {
    expect(takersWords(entry({ takers: ['host:/a', 'host:/b'] }))).toBe('');
  });

  it('says nothing where the server did not judge', () => {
    expect(takersWords(entry({ takers: null }))).toBe('');
    expect(takersWords(entry())).toBe('');
  });
});

describe('queueMarker', () => {
  it('marks an emergency row', () => {
    expect(queueMarker(entry({ issue: issue({ priority: 'emergency' }) }))).toBe('!!');
  });

  it('marks an expedited row', () => {
    expect(queueMarker(entry({ issue: issue({ priority: 'expedited' }) }))).toBe('!');
  });

  it('marks a low row', () => {
    expect(queueMarker(entry({ issue: issue({ priority: 'low' }) }))).toBe('-');
  });

  it('marks an economy row', () => {
    expect(queueMarker(entry({ issue: issue({ priority: 'economy' }) }))).toBe('~');
  });

  it('marks a normal row with nothing', () => {
    expect(queueMarker(entry({ issue: issue({ priority: 'normal' }) }))).toBeNull();
  });
});

describe('anyAboveNormal', () => {
  it('is false when every row is normal', () => {
    expect(anyAboveNormal([entry(), entry()])).toBe(false);
  });

  it('is true when any row carries a marker', () => {
    expect(anyAboveNormal([entry(), entry({ issue: issue({ priority: 'expedited' }) })])).toBe(true);
  });
});

describe('anyClaimed', () => {
  it('is false when no row\'s issue is claimed', () => {
    expect(anyClaimed([entry(), entry()])).toBe(false);
  });

  it('is true when any row\'s own issue is claimed', () => {
    expect(anyClaimed([entry(), entry({ issue: issue({ claim: claim() }) })])).toBe(true);
  });

  it('is false for a row folded by a relative\'s claim, since the issue\'s own claim is still null', () => {
    expect(anyClaimed([entry({ blocked: 'HA-12, above this, is working this' })])).toBe(false);
  });
});

describe('queueTally', () => {
  it('counts the whole pass and the rows clear of a block', () => {
    const tally = queueTally([entry(), entry({ blocked: 'waiting' }), entry(), entry({ blocked: 'waiting' })]);

    expect(tally).toEqual({ total: 4, clear: 2 });
  });
});

describe('isRefusedRunner', () => {
  it('is true for a 400 refusing the runner that was asked for', () => {
    expect(isRefusedRunner(new HttpError('there is no runner named Jeff', 400), true)).toBe(true);
  });

  it('is false for the same 400 when no runner was asked for', () => {
    expect(isRefusedRunner(new HttpError('there is no runner named Jeff', 400), false)).toBe(false);
  });

  it('is false for a 500, which says nothing about whether the runner is still there', () => {
    expect(isRefusedRunner(new HttpError('internal error', 500), true)).toBe(false);
  });

  it('is false for a plain Error, which never reaches a status at all', () => {
    expect(isRefusedRunner(new Error('network failure'), true)).toBe(false);
  });
});

describe('queueCard', () => {
  it('finds the board card sharing the row\'s key', () => {
    const row = entry({ issue: issue({ key: 'AER-2' }) });
    const found = card({ key: 'AER-2' });

    expect(queueCard(row, [card({ key: 'AER-1' }), found])).toBe(found);
  });

  it('is undefined for a row the board is not holding', () => {
    const row = entry({ issue: issue({ key: 'AER-9' }) });

    expect(queueCard(row, [card({ key: 'AER-1' })])).toBeUndefined();
  });
});

const runner = (over: Partial<Runner> = {}): Runner => ({
  name: 'Jeff Winger',
  kind: 'loop',
  firstSeenAt: '2026-09-09T12:00:00Z',
  lastSeenAt: '2026-09-09T12:00:00Z',
  claimKey: null,
  claimStatus: null,
  line: null,
  lineAt: null,
  state: 'running',
  under: null,
  repositories: [],
  tags: [],
  projects: [],
  refusesDangerous: false,
  models: [],
  refusedModels: [],
  hold: [],
  has: [],
  drives: [],
  clones: null,
  mine: null,
  where: null,
  agent: null,
  maxRuns: null,
  maxSpend: null,
  maxTokens: null,
  maxTokensPerHour: null,
  maxTokensSource: 'none',
  maxTokensPerHourSource: 'none',
  tokensUsed: null,
  tokensLastHour: null,
  throttledUntil: null,
  untilAt: null,
  goneAfterSeconds: 300,
  exhaustedUntil: null,
  for: null,
  canControl: true,
  yours: true,
  runs: null,
  spent: null,
  host: null,
  order: null,
  revision: null,
  sequence: null,
  builtAt: null,
  boardDrift: 'Unknown',
  sourceDrift: 'Unknown',
  launcherBehind: false,
  ...over,
});

describe('mergeTrains', () => {
  it('groups one project\'s rows in order and marks the first as head', () => {
    const head = entry({ issue: issue({ key: 'AER-1', mergeWork: { kind: 'merge', sentence: 'merging' } }) });
    const behind = entry({ issue: issue({ key: 'AER-2', mergeWork: { kind: 'update', sentence: 'updating' } }) });

    const trains = mergeTrains([head, behind], []);

    expect(trains).toHaveLength(1);
    expect(trains[0].rows).toEqual([head, behind]);
    expect(trains[0].headKey).toBe('AER-1');
  });

  it('skips a held row ranked first in favor of the clean row behind it', () => {
    const held = entry({ issue: issue({ key: 'AER-1', mergeWork: { kind: 'hold', sentence: 'held' } }) });
    const clean = entry({ issue: issue({ key: 'AER-2', mergeWork: { kind: 'merge', sentence: 'merging' } }) });

    const trains = mergeTrains([held, clean], []);

    expect(trains[0].headKey).toBe('AER-2');
  });

  it('has no head when every row in the project is hold or pushback', () => {
    const held = entry({ issue: issue({ key: 'AER-1', mergeWork: { kind: 'hold', sentence: 'held' } }) });
    const pushedBack = entry({ issue: issue({ key: 'AER-2', mergeWork: { kind: 'pushback', sentence: 'pushed back' } }) });

    const trains = mergeTrains([held, pushedBack], []);

    expect(trains[0].headKey).toBeNull();
  });

  it('keeps two projects\' rows separate, each in input order, trains in first-appearance order', () => {
    const a1 = entry({ issue: issue({ key: 'AER-1', projectKey: 'AER', mergeWork: { kind: 'merge', sentence: '' } }) });
    const b1 = entry({ issue: issue({ key: 'BER-1', projectKey: 'BER', mergeWork: { kind: 'merge', sentence: '' } }) });
    const a2 = entry({ issue: issue({ key: 'AER-2', projectKey: 'AER', mergeWork: { kind: 'update', sentence: '' } }) });

    const trains = mergeTrains([a1, b1, a2], []);

    expect(trains).toHaveLength(2);
    expect(trains[0].projectKey).toBe('AER');
    expect(trains[0].rows).toEqual([a1, a2]);
    expect(trains[1].projectKey).toBe('BER');
    expect(trains[1].rows).toEqual([b1]);
  });

  it('returns no trains when no row carries mergeWork', () => {
    expect(mergeTrains([entry(), entry()], [])).toEqual([]);
  });

  it('names the runner whose drives lists the project, and null with no match', () => {
    const a = entry({ issue: issue({ key: 'AER-1', projectKey: 'AER', mergeWork: { kind: 'merge', sentence: '' } }) });
    const b = entry({ issue: issue({ key: 'BER-1', projectKey: 'BER', mergeWork: { kind: 'merge', sentence: '' } }) });

    const trains = mergeTrains([a, b], [runner({ drives: ['AER'] })]);

    expect(trains.find((t) => t.projectKey === 'AER')?.driver).toBe('Jeff Winger');
    expect(trains.find((t) => t.projectKey === 'BER')?.driver).toBeNull();
  });
});

const trainAct = (over: Partial<ProjectTrainAct> = {}): ProjectTrainAct => ({
  runner: 'Jeff Winger',
  act: 'merged',
  issueKey: 'AER-7',
  at: '2026-01-01T11:57:00Z',
  elected: true,
  offElectionSince: null,
  ...over,
});

describe('mergeTrains last act', () => {
  const row = entry({ issue: issue({ key: 'AER-1', projectKey: 'AER', mergeWork: { kind: 'merge', sentence: '' } }) });

  it('carries the stored act beside the elected driver, never in its place', () => {
    const act = trainAct({ runner: 'Annie Edison', elected: false });

    const [train] = mergeTrains([row], [runner({ drives: ['AER'] })], new Map([['AER', act]]));

    expect(train.driver).toBe('Jeff Winger');
    expect(train.act).toBe(act);
  });

  it('has no act for a project the map lacks, or with no map', () => {
    expect(mergeTrains([row], [])[0].act).toBeNull();
    expect(mergeTrains([row], [], new Map([['BER', trainAct()]]))[0].act).toBeNull();
  });
});

describe('actPhrase', () => {
  it('says each act in words, with the ticket', () => {
    expect(actPhrase('merged', 'AER-7')).toBe('merged AER-7');
    expect(actPhrase('brought-current', 'AER-7')).toBe('brought AER-7 current');
    expect(actPhrase('pushed-back', 'AER-7')).toBe('pushed AER-7 back');
    expect(actPhrase('opened-pull-request', 'AER-7')).toBe("opened AER-7's pull request");
    expect(actPhrase('landed', 'AER-7')).toBe('landed AER-7');
  });

  it('reads a ticket that no longer resolves, and an act word it does not know, without failing', () => {
    expect(actPhrase('merged', null)).toBe('merged a ticket');
    expect(actPhrase('rebased', 'AER-7')).toBe('acted on AER-7');
  });
});

describe('trainActWords', () => {
  const now = new Date('2026-01-01T12:00:00Z');

  it('reads exactly as trainDriverWords where nobody has acted', () => {
    expect(trainActWords('Jeff Winger', null, now)).toBe(trainDriverWords('Jeff Winger'));
    expect(trainActWords(null, null, now)).toBe('no runner is driving it');
  });

  it('names the runner once, with the act, when the elected driver acted last', () => {
    const words = trainActWords('Jeff Winger', trainAct(), now);

    expect(words).toBe('driven by Jeff Winger, which last merged AER-7 3 minutes ago');
    expect(words.match(/Jeff Winger/g)).toHaveLength(1);
    expect(words).not.toContain('but');
  });

  it('names both in one sentence when another runner acted last', () => {
    const words = trainActWords('Jeff Winger', trainAct({ runner: 'Annie Edison', elected: false }), now);

    expect(words).toBe('elected driver Jeff Winger, but Annie Edison last acted on it, having merged AER-7 3 minutes ago');
  });

  it('compares by name against the election now, not the stored elected flag', () => {
    // Stored elected: true when it acted, but another runner is elected now.
    const words = trainActWords('Annie Edison', trainAct({ elected: true }), now);

    expect(words).toContain('elected driver Annie Edison, but Jeff Winger last acted');
  });

  it('names the runner that acted where nobody is elected', () => {
    expect(trainActWords(null, trainAct({ runner: 'Annie Edison', elected: false }), now)).toBe(
      'no runner is driving it, but Annie Edison last acted on it, having merged AER-7 3 minutes ago',
    );
  });
});

describe('flowBand', () => {
  it('draws nothing with no row at all', () => {
    expect(flowBand(undefined, card())).toBeNull();
  });

  it('draws nothing when the row describes a column the card has already left', () => {
    const row = entry({ fromStatus: status({ id: 1 }) });

    expect(flowBand(row, card({ statusId: 2 }))).toBeNull();
  });

  it('says Clear for an unblocked row', () => {
    const row = entry({ fromStatus: status({ id: 1 }), blocked: null });

    expect(flowBand(row, card({ statusId: 1 }))).toEqual({ kind: 'clear', words: 'Clear' });
  });

  it('says Working for a working block', () => {
    const row = entry({ fromStatus: status({ id: 1 }), blocked: 'HA-1 is working this', blockedKind: 'working' });

    expect(flowBand(row, card({ statusId: 1 }))).toEqual({ kind: 'working', words: 'Working' });
  });

  it('says Building for a working block on a merge train row', () => {
    const row = entry({
      fromStatus: status({ id: 1 }),
      issue: issue({ key: 'AER-1', mergeWork: { kind: 'merge', sentence: 'merging' } }),
      blocked: 'a live runner drives this train',
      blockedKind: 'working',
    });

    expect(flowBand(row, card({ statusId: 1 }))).toEqual({ kind: 'working', words: 'Building' });
  });

  it('says WIP full for a wip block', () => {
    const row = entry({ fromStatus: status({ id: 1 }), blocked: 'In Progress is full', blockedKind: 'wip' });

    expect(flowBand(row, card({ statusId: 1 }))).toEqual({ kind: 'wip', words: 'WIP full' });
  });

  it('says Saving usage for a usage block, and does not count it as stuck', () => {
    const row = entry({
      fromStatus: status({ id: 1 }),
      blocked: 'saving usage: 84% of the session window used, past the 80% heavy rows wait under',
      blockedKind: 'usage',
    });

    expect(flowBand(row, card({ statusId: 1 }))).toEqual({ kind: 'wip', words: 'Saving usage' });
    expect(isBlocked(row, card({ statusId: 1 }))).toBe(false);
  });

  it('says Dependency for a dependency block', () => {
    const row = entry({ fromStatus: status({ id: 1 }), blocked: 'waiting on HA-2', blockedKind: 'dependency' });

    expect(flowBand(row, card({ statusId: 1 }))).toEqual({ kind: 'dependency', words: 'Dependency' });
  });

  it('says In line for a turn block', () => {
    const row = entry({ fromStatus: status({ id: 1 }), blocked: 'not its turn', blockedKind: 'turn' });

    expect(flowBand(row, card({ statusId: 1 }))).toEqual({ kind: 'turn', words: 'In line' });
  });

  it('says Family for a family block', () => {
    const row = entry({ fromStatus: status({ id: 1 }), blocked: 'a relative is claimed', blockedKind: 'family' });

    expect(flowBand(row, card({ statusId: 1 }))).toEqual({ kind: 'family', words: 'Family' });
  });

  it('says Needs you for a person block', () => {
    const row = entry({ fromStatus: status({ id: 1 }), blocked: 'owed an answer', blockedKind: 'person' });

    expect(flowBand(row, card({ statusId: 1 }))).toEqual({ kind: 'person', words: 'Needs you' });
  });

  it('says Dependency, and not Needs you, for human work waiting on a ticket', () => {
    const row = entry({
      fromStatus: status({ id: 1 }),
      blocked: 'human work, AER-12 is not done, and this cannot be implemented until it is',
      blockedKind: 'dependency',
    });
    const here = card({ statusId: 1 });

    expect(flowBand(row, here)).toEqual({ kind: 'dependency', words: 'Dependency' });
    expect(isBlocked(row, here)).toBe(false);
    expect(needsPerson(row, here)).toBe(false);
  });

  it('says Needs you for human work that is ready', () => {
    const row = entry({
      fromStatus: status({ id: 1 }),
      blocked: 'human work - a person does this one, and no runner picks it up',
      blockedKind: 'person',
    });
    const here = card({ statusId: 1 });

    expect(flowBand(row, here)).toEqual({ kind: 'person', words: 'Needs you' });
    expect(needsPerson(row, here)).toBe(true);
  });

  it('says Blocked for an other block', () => {
    const row = entry({ fromStatus: status({ id: 1 }), blocked: 'something else', blockedKind: 'other' });

    expect(flowBand(row, card({ statusId: 1 }))).toEqual({ kind: 'other', words: 'Blocked' });
  });

  it('says Blocked for a block with no blockedKind, from a server older than HA-937', () => {
    const row = entry({ fromStatus: status({ id: 1 }), blocked: 'something else', blockedKind: null });

    expect(flowBand(row, card({ statusId: 1 }))).toEqual({ kind: 'other', words: 'Blocked' });
  });

  it('says Blocked for a clear row the server judged no live runner can take', () => {
    const row = entry({ fromStatus: status({ id: 1 }), blocked: null, takers: [] });

    expect(flowBand(row, card({ statusId: 1 }))).toEqual({ kind: 'other', words: 'Blocked' });
  });

  it('says Blocked for a turn row the server judged no live runner can take', () => {
    const row = entry({ fromStatus: status({ id: 1 }), blocked: 'not its turn', blockedKind: 'turn', takers: [] });

    expect(flowBand(row, card({ statusId: 1 }))).toEqual({ kind: 'other', words: 'Blocked' });
  });

  it('keeps Clear for a clear row with a taker', () => {
    const row = entry({ fromStatus: status({ id: 1 }), blocked: null, takers: ['host:/a'] });

    expect(flowBand(row, card({ statusId: 1 }))).toEqual({ kind: 'clear', words: 'Clear' });
  });

  it('keeps In line for a turn row with a taker', () => {
    const row = entry({
      fromStatus: status({ id: 1 }),
      blocked: 'not its turn',
      blockedKind: 'turn',
      takers: ['host:/a'],
    });

    expect(flowBand(row, card({ statusId: 1 }))).toEqual({ kind: 'turn', words: 'In line' });
  });

  it('keeps Clear for a clear row the server did not judge takers for, takers null', () => {
    const row = entry({ fromStatus: status({ id: 1 }), blocked: null, takers: null });

    expect(flowBand(row, card({ statusId: 1 }))).toEqual({ kind: 'clear', words: 'Clear' });
  });

  it('keeps Clear for a clear row the server did not judge takers for, takers absent', () => {
    const row = entry({ fromStatus: status({ id: 1 }), blocked: null });

    expect(flowBand(row, card({ statusId: 1 }))).toEqual({ kind: 'clear', words: 'Clear' });
  });

  it('keeps Dependency for a dependency row with no takers, guarding against over-reach', () => {
    const row = entry({
      fromStatus: status({ id: 1 }),
      blocked: 'waiting on HA-2',
      blockedKind: 'dependency',
      takers: [],
    });

    expect(flowBand(row, card({ statusId: 1 }))).toEqual({ kind: 'dependency', words: 'Dependency' });
  });
});

describe('flowSentence', () => {
  it('opens nothing with no row at all', () => {
    expect(flowSentence(undefined, card())).toBeNull();
  });

  it('opens nothing when the row describes a column the card has already left', () => {
    const row = entry({ fromStatus: status({ id: 1 }), blocked: 'waiting on HA-2', blockedKind: 'dependency' });

    expect(flowSentence(row, card({ statusId: 2 }))).toBeNull();
  });

  it('says exactly what the queue row says for a dependency row', () => {
    const row = entry({ fromStatus: status({ id: 1 }), blocked: 'waiting on HA-2', blockedKind: 'dependency' });

    expect(flowSentence(row, card({ statusId: 1 }))).toBe(queueWords(row));
  });

  it('says the clear note for a clear row that carries one', () => {
    const row = entry({
      fromStatus: status({ id: 1, name: 'To Do' }),
      toStatus: status({ id: 2, name: 'In Progress' }),
      blocked: null,
      clearNote: 'nothing in its way',
    });

    expect(flowSentence(row, card({ statusId: 1 }))).toBe('clear for To Do -> In Progress - nothing in its way');
  });

  it('carries the takers clause the queue row carries', () => {
    const row = entry({ fromStatus: status({ id: 1 }), takers: ['host:/a'] });

    expect(flowSentence(row, card({ statusId: 1 }))).toBe(queueWords(row));
    expect(flowSentence(row, card({ statusId: 1 }))).toContain('(only host:/a can take this)');
  });

  it('names the runner and the reason for a clear row no live runner can take', () => {
    const row = entry({
      fromStatus: status({ id: 1 }),
      blocked: null,
      takers: [],
      untaken: [{ runner: 'host:/a', reason: 'outside its scope: AER' }],
    });

    expect(flowSentence(row, card({ statusId: 1 }))).toBe(queueWords(row));
    expect(flowSentence(row, card({ statusId: 1 }))).toContain(
      '(no live runner can take this: host:/a: outside its scope: AER)',
    );
  });
});

describe('trainDriverWords', () => {
  it('names the driver', () => {
    expect(trainDriverWords('Jeff Winger')).toBe('driven by Jeff Winger');
  });

  it('says no runner is driving it when there is none', () => {
    expect(trainDriverWords(null)).toBe('no runner is driving it');
  });
});

describe('isBlocked', () => {
  const here = card({ statusId: 1 });
  const row = (over: Partial<QueueEntry> = {}) => entry({ fromStatus: status({ id: 1 }), ...over });

  it('is blocked for an other block, or one with no blockedKind from an older server', () => {
    expect(isBlocked(row({ blocked: 'something else', blockedKind: 'other' }), here)).toBe(true);
    expect(isBlocked(row({ blocked: 'something else', blockedKind: null }), here)).toBe(true);
  });

  it.each(['dependency', 'wip', 'family', 'working', 'person'] as const)('is not blocked for a %s block', (kind) => {
    expect(isBlocked(row({ blocked: 'held', blockedKind: kind }), here)).toBe(false);
  });

  it('is blocked for an in-line row only when no live runner can take it', () => {
    expect(isBlocked(row({ blocked: 'not its turn', blockedKind: 'turn', takers: ['box:/a'] }), here)).toBe(false);
    expect(isBlocked(row({ blocked: 'not its turn', blockedKind: 'turn', takers: [] }), here)).toBe(true);
  });

  it('is blocked for a clear row with no taker, and not with one, with null or with none judged', () => {
    expect(isBlocked(row({ blocked: null, takers: [] }), here)).toBe(true);
    expect(isBlocked(row({ blocked: null, takers: ['box:/a'] }), here)).toBe(false);
    expect(isBlocked(row({ blocked: null, takers: null }), here)).toBe(false);
    expect(isBlocked(row({ blocked: null }), here)).toBe(false);
  });

  it('is blocked for a deadlock whatever kind its fold kept', () => {
    expect(isBlocked(row({ blocked: 'waiting on HA-2', blockedKind: 'dependency', deadlocked: true }), here)).toBe(true);
  });

  it('is not blocked for a stale row, or no row', () => {
    const stale = row({ blocked: 'something else', blockedKind: 'other', deadlocked: true });

    expect(isBlocked(stale, card({ statusId: 2 }))).toBe(false);
    expect(isBlocked(undefined, here)).toBe(false);
  });
});

describe('needsPerson', () => {
  const here = card({ statusId: 1 });
  const row = (over: Partial<QueueEntry> = {}) => entry({ fromStatus: status({ id: 1 }), ...over });

  it('is true for a person row, an other row and a deadlocked row', () => {
    expect(needsPerson(row({ blocked: 'asks', blockedKind: 'person' }), here)).toBe(true);
    expect(needsPerson(row({ blocked: 'something else', blockedKind: 'other' }), here)).toBe(true);
    expect(needsPerson(row({ blocked: 'waiting on HA-2', blockedKind: 'dependency', deadlocked: true }), here)).toBe(true);
  });

  it('is true for a clear row no live runner can take', () => {
    expect(needsPerson(row({ blocked: null, takers: [] }), here)).toBe(true);
  });

  it.each(['dependency', 'wip', 'usage', 'turn', 'family', 'working'] as const)(
    'is false for a %s block a runner will clear',
    (kind) => {
      expect(needsPerson(row({ blocked: 'held', blockedKind: kind, takers: ['box:/a'] }), here)).toBe(false);
    },
  );

  it('is false for a clear row with a taker, or none judged', () => {
    expect(needsPerson(row({ blocked: null, takers: ['box:/a'] }), here)).toBe(false);
    expect(needsPerson(row({ blocked: null, takers: null }), here)).toBe(false);
  });

  it('is false for a row of another column, or no row', () => {
    const stale = row({ blocked: 'asks', blockedKind: 'person', deadlocked: true });

    expect(needsPerson(stale, card({ statusId: 2 }))).toBe(false);
    expect(needsPerson(undefined, here)).toBe(false);
  });
});
