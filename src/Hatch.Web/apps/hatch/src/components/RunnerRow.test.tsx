import { describe, expect, it } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { MemoryRouter } from 'react-router-dom';
import { RunnerRow } from './RunnerRow';
import type { Runner, RunnerSession, Status } from '../types';

const NOW = new Date('2026-09-08T12:00:00Z');

const at = (msFromNow: number) => new Date(NOW.getTime() + msFromNow).toISOString();

const GONE_AFTER = 90;

const runner = (over: Partial<Runner> = {}): Runner => ({
  name: 'here:/checkouts/one',
  kind: 'loop',
  firstSeenAt: at(-3_600_000),
  lastSeenAt: at(0),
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
  where: 'here:/checkouts/one',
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
  goneAfterSeconds: GONE_AFTER,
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
  apiKeyId: 'k1',
  ...over,
});

const session = (over: Partial<RunnerSession> = {}): RunnerSession => ({
  id: 1,
  where: 'here:/checkouts/one',
  kind: 'loop',
  host: null,
  state: 'running',
  startedAt: at(-3_600_000),
  lastSeenAt: at(0),
  endedAt: null,
  claimKey: null,
  agent: 'claude',
  os: 'Mac',
  exhaustedUntil: null,
  throttledUntil: null,
  ...over,
});

const status = (id: number, name: string, sortOrder: number, over: Partial<Status> = {}): Status => ({
  id,
  name,
  sortOrder,
  isTerminal: false,
  isDeferred: false,
  isWip: false,
  expressSkips: false,
  parentPulls: false,
  agentFiles: false,
  isImplementation: false,
  isProtected: false,
  mergesPullRequest: false,
  runnerTags: [],
  color: '#6b7280',
  ...over,
});

const board = (): Status[] => [status(2, 'Breakdown', 20), status(3, 'In Review', 30)];

const draw = (r: Runner, selected = false, statuses: Status[] | null = null) =>
  renderToStaticMarkup(
    <MemoryRouter>
      <RunnerRow runner={r} selected={selected} now={NOW} statuses={statuses} />
    </MemoryRouter>,
  );

describe('RunnerRow', () => {
  it('links to the runner by its encoded name', () => {
    const html = draw(runner({ name: 'mac:/a b/c', sessions: [session()] }));

    expect(html).toContain(`href="/runners/${encodeURIComponent('mac:/a b/c')}"`);
    expect(html).toContain('href="/runners/mac%3A%2Fa%20b%2Fc"');
  });

  it('is the current page only when selected', () => {
    expect(draw(runner({ sessions: [session()] }), true)).toContain('aria-current="page"');
    expect(draw(runner({ sessions: [session()] }), false)).not.toContain('aria-current');
  });

  it('badges the count of live sessions when there is more than one', () => {
    const two = draw(runner({ sessions: [session({ id: 1 }), session({ id: 2 })] }));
    const one = draw(runner({ sessions: [session({ id: 1 })] }));

    expect(two).toContain('>x2</span>');
    expect(one).not.toMatch(/>x\d+</);
  });

  it('badges a preferred runner, and only that one', () => {
    expect(draw(runner({ preferred: true, sessions: [session()] }))).toContain('>preferred</span>');
    expect(draw(runner({ sessions: [session()] }))).not.toContain('preferred');
    expect(draw(runner({ preferred: false, sessions: [session()] }))).not.toContain('preferred');
  });

  it('badges a revoked runner, and only that one', () => {
    expect(draw(runner({ revokedAt: at(-1000), sessions: [session()] }))).toContain('>revoked</span>');
    expect(draw(runner({ sessions: [session()] }))).not.toContain('revoked');
  });

  it('badges a runner with a current failure once, in the danger tone and with no reason inside the link, and no other', () => {
    const failing = draw(
      runner({
        failures: [{ kind: 'forge', where: null, why: 'token expired', beganAt: at(-1000), lastReportedAt: at(0), endedAt: null }],
        sessions: [session()],
      }),
    );
    expect(failing).toContain('>failing</span>');
    expect(failing).toContain('hatch-badge--danger');
    expect(failing).not.toContain('token expired');

    expect(draw(runner({ failures: [], sessions: [session()] }))).not.toContain('failing');
    expect(draw(runner({ sessions: [session()] }))).not.toContain('failing');
  });

  it('draws one failing badge, never two, for a runner failing on both signing and forge', () => {
    const row = (kind: string) => ({ kind, where: null, why: null, beganAt: at(-1000), lastReportedAt: at(0), endedAt: null });
    const html = draw(runner({ failures: [row('signing'), row('forge')], sessions: [session()] }));
    expect(html.match(/>failing<\/span>/g)).toHaveLength(1);
    expect(html).not.toContain('signing fails');
    expect(html).not.toContain('forge sign-in fails');
  });

  it('labels the glyph with what the speaking session is doing', () => {
    expect(draw(runner({ sessions: [session({ claimKey: 'AER-1' })] }))).toContain('aria-label="Working"');
    expect(draw(runner({ sessions: [session({ state: 'paused' })] }))).toContain('aria-label="Paused"');
  });

  it('reads a taken-over runner as held, and labels it with that line over what its session says', () => {
    const takenOver = { by: 'Ada', since: at(-3_600_000), state: 'held' as const, canGiveBack: true, conversationId: null, conversationTitle: null };
    const html = draw(runner({ takenOver, sessions: [session({ claimKey: 'AER-1', line: 'reading the brief' })] }));

    expect(html).toContain('hatch-runner-glyph--held');
    expect(html).toMatch(/aria-label="Taken over by Ada since [^"]+"/);
    expect(html).not.toContain('aria-label="Working"');
    expect(html).toMatch(/title="Taken over by Ada since [^"]+"/);
    expect(html).not.toContain('reading the brief');
  });

  it('words a runner being given back, and keeps a gone one gone', () => {
    const takenOver = { by: 'Ada', since: at(-3_600_000), state: 'returning' as const, canGiveBack: true, conversationId: null, conversationTitle: null };

    expect(draw(runner({ takenOver, sessions: [session()] }))).toMatch(/>Being given back - taken over by Ada since [^<]+<\/span>/);
    const gone = draw(runner({ takenOver, sessions: [session({ lastSeenAt: at(-GONE_AFTER * 1000 - 1000) })] }));
    expect(gone).toContain('aria-label="Gone"');
    expect(gone).not.toContain('Taken over');
  });

  it('labels a runner that went missing Gone, and one that never started Not started', () => {
    const quiet = session({ lastSeenAt: at(-GONE_AFTER * 1000 - 1000) });

    expect(draw(runner({ sessions: [quiet] }))).toContain('aria-label="Gone"');
    expect(draw(runner({ sessions: [], lastSeenAt: null }))).toContain('aria-label="Not started"');
    expect(draw(runner({ lastSeenAt: null }))).toContain('aria-label="Not started"');
  });

  it('labels a runner whose list read carries no sessions but was heard from Gone, not Not started', () => {
    const html = draw(runner({ sessions: [], lastSeenAt: at(-3_600_000) }));

    expect(html).toContain('aria-label="Gone"');
    expect(html).toContain('Gone - last seen');
  });

  it('says what the runner is doing on line two, with the same words in its title', () => {
    const html = draw(runner({ sessions: [session({ claimKey: 'AER-1', line: 'reading the brief' })] }));

    expect(html).toContain('title="AER-1 - reading the brief"');
    expect(html).toContain('>AER-1 - reading the brief</span>');
  });

  it('ends line three with what the runner refuses, and its title says it too', () => {
    const html = draw(
      runner({ for: 'sam', refusedModels: ['fable', 'haiku'], sessions: [session({ host: 'mac-mini' })] }),
    );
    expect(html).toContain('title="sam · mac-mini · refuses fable, haiku"');
    expect(html).toContain('>sam · mac-mini · refuses fable, haiku</span>');
  });

  it('says nothing of refusals for an empty list', () => {
    expect(draw(runner({ for: 'sam', sessions: [session({ host: 'mac-mini' })] }))).not.toContain('refuses');
  });

  it('says whose it is and where it runs on line three, with the same words in its title', () => {
    const html = draw(runner({ for: 'sam', sessions: [session({ host: 'mac-mini' })] }));

    expect(html).toContain('title="sam · mac-mini"');
    expect(html).toContain('>sam · mac-mini</span>');
  });

  it('names the image it was built from on line three', () => {
    const html = draw(runner({ for: 'sam', sessions: [session({ host: 'mac-mini', image: 'ghcr.io/o/r:1' })] }));

    expect(html).toContain('sam · mac-mini · ghcr.io/o/r:1');
  });

  it('ends line three with the column rule when statuses are passed, under only and except', () => {
    const only = draw(runner({ for: 'sam', statusMode: 'only', statusIds: [3, 2] }), false, board());
    expect(only).toContain('sam · only Breakdown, In Review');

    const except = draw(runner({ for: 'sam', statusMode: 'except', statusIds: [2] }), false, board());
    expect(except).toContain('sam · skips Breakdown');
  });

  it('says nothing of a column rule under all, or with no statuses passed', () => {
    const all = draw(runner({ for: 'sam', statusMode: 'all' }), false, board());
    expect(all).not.toContain('only');
    expect(all).not.toContain('skips');

    const noStatuses = draw(runner({ for: 'sam', statusMode: 'only', statusIds: [2] }));
    expect(noStatuses).not.toContain('only');
  });

  it('draws an agent-down session with its own glyph and words', () => {
    const html = draw(
      runner({ sessions: [session({ agentDownUntil: at(3_600_000), agentDownKind: 'not-starting', agentDownLine: 'npm not found' })] }),
    );

    expect(html).toContain('hatch-runner-glyph--agent-down');
    expect(html).toContain('Agent not starting until');
    expect(html).toContain('npm not found');
  });

  it('draws a board-paused session as paused by the board, not as an agent not starting', () => {
    const html = draw(
      runner({ sessions: [session({ agentDownUntil: at(3_600_000), agentDownKind: 'board-paused', agentDownLine: 'three sessions ended in error' })] }),
    );

    expect(html).toContain('hatch-runner-glyph--agent-down');
    expect(html).toContain('Paused by the board until');
    expect(html).toContain('three sessions ended in error');
    expect(html).not.toContain('Agent not starting');
  });
});
