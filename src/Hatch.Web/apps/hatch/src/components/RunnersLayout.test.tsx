import { beforeEach, describe, expect, it, vi } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { RunnersLayout, RunnersIndex } from './RunnersLayout';
import { RunnerDetail } from './RunnerDetail';
import type { Attention, Runner, RunnerSession, WaitingOnARunner } from '../types';

const NOW = new Date('2026-09-08T12:00:00Z');

const at = (msFromNow: number) => new Date(NOW.getTime() + msFromNow).toISOString();

const GONE_AFTER = 90;

// Copied from RunnerList.test.tsx's own factory, per the brief: a test never
// imports a factory out of another test file.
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

const live = (name: string, over: Partial<Runner> = {}) => runner({ name, sessions: [session()], ...over });

const QUILL = live('Quill');

const state = vi.hoisted(() => ({
  read: { runners: null as Runner[] | null, error: null as string | null },
  picked: null as Runner | null,
  readFor: [] as Array<string | undefined>,
  listArgs: [] as unknown[][],
  phone: false,
  isAdmin: true,
  kind: 'person' as 'person' | 'local',
  attention: null as Attention | null,
}));
vi.mock('../lib/useRunners', () => ({
  useRunners: (...args: unknown[]) => {
    state.listArgs.push(args);
    return state.read;
  },
  useRunner: (name: string | undefined) => {
    state.readFor.push(name);
    return { runner: state.picked, error: null, reload: async () => {} };
  },
}));
vi.mock('../lib/viewport', () => ({ usePhone: () => state.phone }));
vi.mock('../lib/useAttentionContext', () => ({
  useAttentionContext: () => ({ attention: state.attention, reload: () => Promise.resolve() }),
}));
vi.mock('../lib/useMe', () => ({
  useMe: () => ({
    me: { kind: state.kind, name: 'a', role: state.kind === 'local' ? null : state.isAdmin ? 'admin' : 'user' },
    isAdmin: state.isAdmin,
  }),
}));

// Copied from pages/DocsPage.test.tsx's own helper, nested the same way App.tsx nests the runners routes.
function renderAt(path: string, phone = false): string {
  state.phone = phone;
  return renderToStaticMarkup(
    <MemoryRouter initialEntries={[path]}>
      <Routes>
        <Route path="/runners" element={<RunnersLayout />}>
          <Route index element={<RunnersIndex />} />
          <Route path=":name" element={<RunnerDetail />} />
        </Route>
      </Routes>
    </MemoryRouter>,
  );
}

describe('RunnersLayout', () => {
  beforeEach(() => {
    state.picked = null;
    state.readFor = [];
    state.listArgs = [];
    state.isAdmin = true;
  });

  it('reads the whole list with no runner picked, and the picked runner on its own when one is', () => {
    state.read = { runners: [QUILL], error: null };

    renderAt('/runners');
    expect(state.readFor).toEqual([undefined]);

    state.readFor = [];
    renderAt('/runners/Quill');
    expect(state.readFor).toEqual(['Quill']);
    expect(state.listArgs[state.listArgs.length - 1]).toEqual([true, true]);
  });

  it('desk: /runners draws the list beside the empty detail', () => {
    state.read = { runners: [QUILL], error: null };
    const html = renderAt('/runners');
    expect(html).toContain('Quill');
    expect(html).toContain('Pick a runner to see its sessions and settings.');
  });

  it('desk: /runners/Quill draws the selected row and the detail header', () => {
    state.read = { runners: [QUILL], error: null };
    const html = renderAt('/runners/Quill');
    expect(html).toMatch(/aria-current="page"/);
    expect(html).toMatch(/<h2[^>]*>Quill<\/h2>/);
  });

  it('an unknown name draws the not-found state', () => {
    state.read = { runners: [QUILL], error: null };
    const html = renderAt('/runners/Nobody');
    expect(html).toContain('No runner called Nobody.');
  });

  it('a revoked runner resolves to its header, not the not-found state', () => {
    const revoked = live('Gone-One', { revokedAt: at(-1000) });
    state.read = { runners: [revoked], error: null };
    const html = renderAt('/runners/Gone-One');
    expect(html).toMatch(/<h2[^>]*>Gone-One<\/h2>/);
    expect(html).not.toContain('No runner called');
  });

  it('a name with a slash resolves, proving the param is decoded once', () => {
    const slashed = live('here:/checkouts/one');
    state.read = { runners: [slashed], error: null };
    const html = renderAt(`/runners/${encodeURIComponent('here:/checkouts/one')}`);
    expect(html).toMatch(/<h2[^>]*>here:\/checkouts\/one<\/h2>/);
    expect(html).not.toContain('No runner called');
  });

  it('phone: /runners draws the h1 and the list, not the empty-detail message', () => {
    state.read = { runners: [QUILL], error: null };
    const html = renderAt('/runners', true);
    expect(html).toMatch(/<h1[^>]*>Runners<\/h1>/);
    expect(html).toContain('Quill');
    expect(html).not.toContain('Pick a runner to see its sessions and settings.');
  });

  it('phone: /runners/Quill draws the h1, the back link, and not the list', () => {
    const other = live('Other');
    state.read = { runners: [QUILL, other], error: null };
    const html = renderAt('/runners/Quill', true);
    expect(html).toMatch(/<h1[^>]*>Quill<\/h1>/);
    expect(html).toContain('‹');
    expect(html).not.toContain('Other');
  });

  it('runners: null draws neither the list nor the not-found state', () => {
    state.read = { runners: null, error: null };
    const html = renderAt('/runners/Quill');
    expect(html).not.toContain('hatch-runner-list');
    expect(html).not.toContain('No runner called');
  });

  it('a read error draws above the list', () => {
    state.read = { runners: [QUILL], error: 'the runners could not be read' };
    const html = renderAt('/runners');
    expect(html).toMatch(/text-danger[^>]*>the runners could not be read/);
  });
});

describe('RunnersLayout: Create runner', () => {
  beforeEach(() => {
    state.isAdmin = true;
    state.kind = 'person';
  });

  it('an admin sees Create runner in the desk list header', () => {
    state.read = { runners: [QUILL], error: null };
    expect(renderAt('/runners')).toContain('>Create runner</button>');
  });

  it('an admin sees Create runner in the phone list header', () => {
    state.read = { runners: [QUILL], error: null };
    expect(renderAt('/runners', true)).toContain('>Create runner</button>');
  });

  it('an admin does not see Create runner at the phone detail route', () => {
    state.read = { runners: [QUILL], error: null };
    expect(renderAt('/runners/Quill', true)).not.toContain('Create runner');
  });

  it('a user sees Create runner in the desk list header', () => {
    state.isAdmin = false;
    state.read = { runners: [QUILL], error: null };
    expect(renderAt('/runners')).toContain('>Create runner</button>');
  });

  it('a user sees Create runner in the phone list header', () => {
    state.isAdmin = false;
    state.read = { runners: [QUILL], error: null };
    expect(renderAt('/runners', true)).toContain('>Create runner</button>');
  });

  it('the wall-off reader sees no Create runner button', () => {
    state.isAdmin = false;
    state.kind = 'local';
    state.read = { runners: [QUILL], error: null };
    expect(renderAt('/runners')).not.toContain('Create runner');
    expect(renderAt('/runners', true)).not.toContain('Create runner');
  });
});

const waitingRow = (key: string, missing: string): WaitingOnARunner => ({
  key,
  title: `${key}'s title`,
  type: 'task',
  move: 'In Progress',
  missing,
});

const attentionWith = (waitingOnARunner?: WaitingOnARunner[]): Attention => ({
  reviews: [],
  inReviewWithoutPullRequest: 0,
  questions: [],
  conflicts: [],
  reviewsHeldBack: 0,
  waitingOnARunner,
});

describe('RunnersLayout: waiting on a runner', () => {
  beforeEach(() => {
    state.isAdmin = true;
    state.read = { runners: [QUILL], error: null };
    state.attention = attentionWith([
      waitingRow('AER-1', 'no live runner has postgres 18 or newer'),
      waitingRow('AER-2', 'no live runner has postgres 18 or newer'),
    ]);
  });

  it('desk: the lines draw as an alert above the list', () => {
    const html = renderAt('/runners');
    expect(html).toMatch(/role="alert"[^>]*>.*2 issues wait for a runner that has postgres 18 or newer/);
    expect(html.indexOf('2 issues wait')).toBeLessThan(html.indexOf('hatch-runners-split'));
  });

  it('phone: the lines draw above the list', () => {
    const html = renderAt('/runners', true);
    expect(html).toContain('2 issues wait for a runner that has postgres 18 or newer');
    expect(html.indexOf('2 issues wait')).toBeLessThan(html.indexOf('Quill'));
  });

  it('phone: the detail route draws no banner', () => {
    expect(renderAt('/runners/Quill', true)).not.toContain('issues wait');
  });

  it.each([
    ['an empty list', attentionWith([])],
    ['a server too old to say', attentionWith(undefined)],
    ['no attention yet', null],
  ])('draws nothing for %s', (_, attention) => {
    state.attention = attention;
    expect(renderAt('/runners')).not.toContain('role="alert"');
  });
});
